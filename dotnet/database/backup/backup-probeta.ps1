# Probeta Control: one backup run on the office server (the scheduled task runs it; install-backup-task.ps1 sets it up).
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File backup-probeta.ps1 [-Settings backup-settings.json]
#
# 1. mysqldump of each database in the settings (probeta_control first; cp_db during the trial phase): one consistent
#    snapshot without locking (--single-transaction), photos as hex (--hex-blob), the stored procedure (--routines).
#    Each dump is checked (exit code, size, the "Dump completed" line) and zipped: <db>-<yyyy-MM-dd_HHmm>.sql.zip.
# 2. Once a month: restore check. The new probeta_control dump is loaded into a scratch database and its tables and
#    row counts compared with production; then the scratch database is dropped.
# 3. Copies the zips to the second folder, if set.
# 4. Only after a good backup: deletes old zips, keeping the last 30 and the first of each month for 12 months.
# 5. Writes the result to probeta_control.BackupLog (the program shows it and warns administrators), to backup.log in
#    the backup folder, and to the Windows event log when something went wrong.
# The MySQL account and its password are in an option file only administrators and SYSTEM can read (never here).

param([string]$Settings = (Join-Path $PSScriptRoot 'backup-settings.json'))

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$config = Get-Content $Settings -Raw -Encoding UTF8 | ConvertFrom-Json
$folder = $config.BackupFolder
$mainDatabase = $config.Databases[0]
$keepLast = if ($config.KeepLast) { [int]$config.KeepLast } else { 30 }
$keepMonths = if ($config.KeepMonths) { [int]$config.KeepMonths } else { 12 }
$restoreDatabase = if ($config.RestoreCheckDatabase) { $config.RestoreCheckDatabase } else { 'probeta_restore_check' }
$mysqldump = Join-Path $config.MySqlBin 'mysqldump.exe'
$mysql = Join-Path $config.MySqlBin 'mysql.exe'
$logFile = Join-Path $folder 'backup.log'
$utf8 = New-Object System.Text.UTF8Encoding $false
$stamp = Get-Date -Format 'yyyy-MM-dd_HHmm'
$lines = New-Object System.Collections.Generic.List[string]

function Write-Line([string]$text) {
    $line = (Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + ' ' + $text
    $lines.Add($line)
    Write-Host $line
}

# Runs a MySQL tool with the option file; stdin from a file if given. Returns @{ Code; Out; Err }.
function Invoke-MySqlTool([string]$exe, [string[]]$arguments, [string]$inputFile) {
    $out = [IO.Path]::GetTempFileName(); $err = [IO.Path]::GetTempFileName()
    try {
        $all = @("--defaults-extra-file=`"$($config.CredentialsFile)`"") + $arguments
        $start = @{ FilePath = $exe; ArgumentList = $all; NoNewWindow = $true; Wait = $true; PassThru = $true
                    RedirectStandardOutput = $out; RedirectStandardError = $err }
        if ($inputFile) { $start.RedirectStandardInput = $inputFile }
        $p = Start-Process @start
        return @{ Code = $p.ExitCode; Out = [IO.File]::ReadAllText($out, $utf8); Err = [IO.File]::ReadAllText($err, $utf8).Trim() }
    }
    finally { Remove-Item $out, $err -ErrorAction SilentlyContinue }
}

# Runs SQL text through mysql (from a file, so quotes and accents need no command-line escaping).
function Invoke-Sql([string]$sql, [string]$database, [switch]$Tabular) {
    $file = [IO.Path]::GetTempFileName()
    try {
        [IO.File]::WriteAllText($file, $sql, $utf8)
        $arguments = @('--default-character-set=utf8mb4')
        if ($Tabular) { $arguments += @('--batch', '--skip-column-names') }
        if ($database) { $arguments += $database }
        $r = Invoke-MySqlTool $mysql $arguments $file
        if ($r.Code -ne 0) { throw "MySQL: $($r.Err)" }
        return $r.Out
    }
    finally { Remove-Item $file -ErrorAction SilentlyContinue }
}

function Quote([string]$text) {
    if ($null -eq $text) { return 'NULL' }
    return "'" + $text.Replace('\', '\\').Replace("'", "''") + "'"
}

function Format-Size([long]$bytes) {
    if ($bytes -ge 1GB) { return '{0:N1} GB' -f ($bytes / 1GB) }
    if ($bytes -ge 1MB) { return '{0:N1} MB' -f ($bytes / 1MB) }
    return '{0:N0} KB' -f [Math]::Max(1, $bytes / 1KB)
}

# True when the dump finished: mysqldump writes "-- Dump completed" as its last line.
function Test-DumpComplete([string]$path) {
    $stream = [IO.File]::OpenRead($path)
    try {
        $length = [Math]::Min(512, $stream.Length)
        $stream.Seek(-$length, 'End') | Out-Null
        $buffer = New-Object byte[] $length
        $stream.Read($buffer, 0, $length) | Out-Null
        return $utf8.GetString($buffer).Contains('-- Dump completed')
    }
    finally { $stream.Dispose() }
}

function New-Dump([string]$database) {
    $sqlPath = Join-Path $folder "$database-$stamp.sql"
    $r = Invoke-MySqlTool $mysqldump @('--single-transaction', '--routines', '--triggers', '--hex-blob', '--no-tablespaces',
        '--set-gtid-purged=OFF', '--default-character-set=utf8mb4', "--result-file=`"$sqlPath`"", $database)
    if ($r.Code -ne 0) { throw "mysqldump de $database terminó con el código $($r.Code): $($r.Err)" }
    if (-not (Test-Path $sqlPath) -or (Get-Item $sqlPath).Length -eq 0) { throw "mysqldump de $database no escribió nada." }
    if (-not (Test-DumpComplete $sqlPath)) { throw "La copia de $database está incompleta (falta '-- Dump completed')." }
    return $sqlPath
}

function New-Zip([string]$sqlPath) {
    $zipPath = "$sqlPath.zip"
    if (Test-Path $zipPath) { Remove-Item $zipPath }
    $zip = [IO.Compression.ZipFile]::Open($zipPath, 'Create')
    try { [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $sqlPath, (Split-Path $sqlPath -Leaf), 'Optimal') | Out-Null }
    finally { $zip.Dispose() }
    return $zipPath
}

# Loads the dump into the scratch database and compares it with production. Returns the details text.
function Test-Restore([string]$sqlPath) {
    $q = '`' + $restoreDatabase + '`'
    Invoke-Sql "DROP DATABASE IF EXISTS $q; CREATE DATABASE $q CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci;" | Out-Null
    $filtered = [IO.Path]::GetTempFileName()
    try {
        # The procedure's DEFINER (specimen_admin) is left out: only the schema owner may create it as itself.
        $reader = New-Object IO.StreamReader($sqlPath, $utf8)
        $writer = New-Object IO.StreamWriter($filtered, $false, $utf8)
        try {
            while ($null -ne ($line = $reader.ReadLine())) {
                if ($line.Contains('DEFINER=')) { $line = $line -replace 'DEFINER=`[^`]*`@`[^`]*`\s*', '' }
                $writer.WriteLine($line)
            }
        }
        finally { $reader.Dispose(); $writer.Dispose() }
        $r = Invoke-MySqlTool $mysql @('--default-character-set=utf8mb4', $restoreDatabase) $filtered
        if ($r.Code -ne 0) { throw "La copia no se pudo cargar en $($restoreDatabase): $($r.Err)" }
    }
    finally { Remove-Item $filtered -ErrorAction SilentlyContinue }

    try {
        $tables = (Invoke-Sql "SELECT TABLE_NAME FROM information_schema.TABLES WHERE TABLE_SCHEMA = $(Quote $mainDatabase) AND TABLE_TYPE = 'BASE TABLE' ORDER BY TABLE_NAME;" -Tabular) -split "`r?`n" | Where-Object { $_ }
        $restored = (Invoke-Sql "SELECT TABLE_NAME FROM information_schema.TABLES WHERE TABLE_SCHEMA = $(Quote $restoreDatabase) AND TABLE_TYPE = 'BASE TABLE';" -Tabular) -split "`r?`n" | Where-Object { $_ }
        $missing = @($tables | Where-Object { $restored -notcontains $_ })
        if ($missing.Count -gt 0) { throw "Faltan tablas en la copia: $($missing -join ', ')." }

        $counts = @{}
        $sql = ($tables | ForEach-Object { "SELECT '$_', (SELECT COUNT(*) FROM ``$mainDatabase``.``$_``), (SELECT COUNT(*) FROM ``$restoreDatabase``.``$_``)" }) -join "`nUNION ALL "
        foreach ($row in ((Invoke-Sql "$sql;" -Tabular) -split "`r?`n" | Where-Object { $_ })) {
            $name, $now, $copy = $row -split "`t"
            $counts[$name] = @([long]$now, [long]$copy)
        }
        # Rows are only ever added (archived, never deleted), except photos: a copy can't have more than production.
        $odd = @($counts.Keys | Where-Object { $_ -ne 'SpecimenPhotos' -and $counts[$_][1] -gt $counts[$_][0] })
        if ($odd.Count -gt 0) { throw "La copia tiene más filas que la base de datos en: $($odd -join ', ')." }
        $versionNow = (Invoke-Sql "SELECT MAX(Version) FROM ``$mainDatabase``.SchemaVersion;" -Tabular).Trim()
        $versionCopy = (Invoke-Sql "SELECT MAX(Version) FROM ``$restoreDatabase``.SchemaVersion;" -Tabular).Trim()
        if ($versionNow -ne $versionCopy) { throw "Versión de la copia $versionCopy, de la base de datos $versionNow." }
        # Photos byte for byte: every photo in the copy must equal the one in production.
        if ($counts.ContainsKey('SpecimenPhotos')) {
            $different = (Invoke-Sql ("SELECT COUNT(*) FROM ``$restoreDatabase``.SpecimenPhotos r " +
                "JOIN ``$mainDatabase``.SpecimenPhotos p ON p.Id = r.Id WHERE p.Photo <> r.Photo;") -Tabular).Trim()
            if ($different -ne '0') { throw "$different fotos de la copia no coinciden con las de la base de datos." }
        }

        $shown = @(@('CompressionTests', 'ensayo', 'ensayos'), @('Specimens', 'probeta', 'probetas'), @('SpecimenPhotos', 'foto', 'fotos'), @('Clients', 'cliente', 'clientes')) |
            Where-Object { $counts.ContainsKey($_[0]) } | ForEach-Object { $n = $counts[$_[0]][1]; "$n $(if ("$n" -eq '1') { $_[1] } else { $_[2] })" }
        return "Restauración correcta en $($restoreDatabase): $($tables.Count) tablas, $($shown -join ', ')."
    }
    finally {
        Invoke-Sql "DROP DATABASE IF EXISTS $q;" | Out-Null
    }
}

# Keeps the newest $keepLast and the first zip of each of the last $keepMonths months; deletes the rest.
function Remove-OldBackups([string]$where, [string]$database) {
    $files = @(Get-ChildItem $where -Filter "$database-*.sql.zip" | ForEach-Object {
        if ($_.Name -match "^$([regex]::Escape($database))-(\d{4}-\d{2}-\d{2}_\d{4})\.sql\.zip$") {
            [pscustomobject]@{ File = $_; Date = [datetime]::ParseExact($Matches[1], 'yyyy-MM-dd_HHmm', $null) }
        }
    } | Sort-Object Date -Descending)
    $keep = @{}
    $files | Select-Object -First $keepLast | ForEach-Object { $keep[$_.File.FullName] = $true }
    $oldestMonth = (Get-Date -Day 1).Date.AddMonths(-($keepMonths - 1))
    $files | Where-Object { $_.Date -ge $oldestMonth } | Group-Object { $_.Date.ToString('yyyy-MM') } |
        ForEach-Object { $keep[($_.Group | Sort-Object Date | Select-Object -First 1).File.FullName] = $true }
    $deleted = 0
    foreach ($f in $files) {
        if (-not $keep.ContainsKey($f.File.FullName)) { Remove-Item $f.File.FullName; $deleted++ }
    }
    return $deleted
}

function Write-BackupLog([string]$kind, [string]$status, [string]$details, $size) {
    try {
        $sizeSql = if ($null -eq $size) { 'NULL' } else { [string][long]$size }
        Invoke-Sql ("INSERT INTO BackupLog (Kind, Status, MachineName, Details, SizeBytes) VALUES (" +
            "$(Quote $kind), $(Quote $status), $(Quote $env:COMPUTERNAME), $(Quote ($details.Substring(0, [Math]::Min(1000, $details.Length)))), $sizeSql);") $mainDatabase | Out-Null
        return $true
    }
    catch {
        Write-Line "No se pudo registrar el resultado en BackupLog: $($_.Exception.Message)"
        return $false
    }
}

function Write-WindowsEvent([string]$status, [string]$text) {
    try {
        $type = if ($status -eq 'failed') { 'Error' } else { 'Warning' }
        Write-EventLog -LogName Application -Source 'ProbetaControl Backup' -EventId $(if ($status -eq 'failed') { 2 } else { 1 }) -EntryType $type -Message $text
    }
    catch { }
}

# ---------------------------------------------------------------------------------------------------------------
$status = 'ok'
$notes = New-Object System.Collections.Generic.List[string]
$totalSize = 0L
$sqlFiles = @()
$restore = $null
try {
    if (-not (Test-Path $folder)) { New-Item -ItemType Directory -Force $folder | Out-Null }
    Write-Line "Copia de seguridad: $($config.Databases -join ', ') → $folder"

    $existing = (Invoke-Sql 'SHOW DATABASES;' -Tabular) -split "`r?`n"
    $zips = @()
    foreach ($database in $config.Databases) {
        if ($existing -notcontains $database) {
            if ($database -eq $mainDatabase) { throw "La base de datos $database no existe o la cuenta no la ve." }
            $notes.Add("$database no existe, se omitió")
            continue
        }
        $sqlPath = New-Dump $database
        $sqlFiles += $sqlPath
        $zip = New-Zip $sqlPath
        $zips += $zip
        $size = (Get-Item $zip).Length
        $totalSize += $size
        $notes.Add("$(Split-Path $zip -Leaf) ($(Format-Size $size))")
        Write-Line "  $(Split-Path $zip -Leaf): $(Format-Size $size)"
    }
    $notes.Add("en $folder")

    # Restore check: once a month (the first good backup of the month), on the probeta_control dump.
    $stateFile = Join-Path $folder 'last-restore-check.txt'
    $month = Get-Date -Format 'yyyy-MM'
    if (-not (Test-Path $stateFile) -or (Get-Content $stateFile -Raw).Trim() -ne $month) {
        Write-Line "Prueba de restauración en $restoreDatabase…"
        try {
            $restore = @{ Status = 'ok'; Details = (Test-Restore $sqlFiles[0]) }
            Set-Content $stateFile $month -Encoding ASCII
        }
        catch { $restore = @{ Status = 'failed'; Details = "Prueba de restauración fallida: $($_.Exception.Message)" } }
        Write-Line "  $($restore.Details)"
    }

    if ($config.CopyTo) {
        try {
            if (-not (Test-Path $config.CopyTo)) { New-Item -ItemType Directory -Force $config.CopyTo | Out-Null }
            foreach ($zip in $zips) { Copy-Item $zip $config.CopyTo -Force }
            $notes.Add("copiada a $($config.CopyTo)")
        }
        catch {
            $status = 'warning'
            $notes.Add("No se pudo copiar a $($config.CopyTo): $($_.Exception.Message)")
        }
    }

    $deleted = 0
    foreach ($database in $config.Databases) {
        $deleted += Remove-OldBackups $folder $database
        if ($config.CopyTo -and (Test-Path $config.CopyTo)) { $deleted += Remove-OldBackups $config.CopyTo $database }
    }
    if ($deleted -gt 0) { $notes.Add("se borraron $deleted copias antiguas") }

    # Room for the next few backups.
    $drive = [IO.DriveInfo]::new([IO.Path]::GetPathRoot((Resolve-Path $folder).Path))
    if ($drive.AvailableFreeSpace -lt [Math]::Max(2GB, 5 * $totalSize)) {
        $status = 'warning'
        $notes.Add("Poco espacio libre en $($drive.Name): $(Format-Size $drive.AvailableFreeSpace).")
    }
}
catch {
    $status = 'failed'
    $notes.Insert(0, $_.Exception.Message)
}
finally {
    foreach ($sql in $sqlFiles) { Remove-Item $sql -ErrorAction SilentlyContinue }
}

$details = ($notes -join '; ')
Write-Line "Resultado: $status. $details"
$logged = Write-BackupLog 'backup' $status $details $(if ($totalSize -gt 0) { $totalSize } else { $null })
if ($restore) { $logged = (Write-BackupLog 'restore-check' $restore.Status $restore.Details $null) -and $logged }
if ($status -ne 'ok') { Write-WindowsEvent $status "Copia de seguridad de Probeta Control: $details" }
if ($restore -and $restore.Status -ne 'ok') { Write-WindowsEvent $restore.Status $restore.Details }

try {
    if ((Test-Path $logFile) -and (Get-Item $logFile).Length -gt 1MB) {
        $keepLines = Get-Content $logFile -Encoding UTF8 | Select-Object -Last 2000
        [IO.File]::WriteAllLines($logFile, [string[]]$keepLines, $utf8)
    }
    [IO.File]::AppendAllLines($logFile, [string[]]$lines, $utf8)
}
catch { }

if ($status -eq 'failed' -or ($restore -and $restore.Status -eq 'failed') -or -not $logged) { exit 1 }
exit 0
