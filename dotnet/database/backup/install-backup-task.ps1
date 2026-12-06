# Probeta Control: sets up the automatic backup on the office server. Run once, as administrator, after
# create-backup-account.sql (see docs/deployment.md, step 2.6):
#
#   powershell -ExecutionPolicy Bypass -File install-backup-task.ps1 [-BackupFolder D:\Backups\ProbetaControl]
#       [-CopyTo E:\CopiaProbeta] [-Port 3306] [-Time 17:30] [-Databases "probeta_control,cp_db"]
#
# - Copies backup-probeta.ps1 to C:\ProgramData\ProbetaControl\backup, a folder only administrators and SYSTEM can read,
#   with backup-settings.json and backup.cnf (the backup account's password, asked here; never stored anywhere else).
# - Checks the account can connect, registers "ProbetaControl Backup" in the Windows event log and creates the
#   scheduled task "Probeta Control - copia de seguridad": Monday to Friday at -Time, as SYSTEM, also when nobody is
#   signed in; if the PC was off at that time, it runs as soon as it is on again.
# - Runs a first backup at once and shows the result.
# Running it again updates everything (e.g. a new password or folder).
# -CopyTo: a second folder (another disk, a USB disk that stays connected, a synced cloud folder). The task runs as
# SYSTEM, which usually can't write to another PC's shared folder.

[CmdletBinding(PositionalBinding = $false)]
param(
    [string]$BackupFolder,
    [string]$CopyTo,
    [int]$Port = 3306,
    [string]$Time = '17:30',
    [string]$User = 'specimen_backup',
    [string[]]$Databases = @('probeta_control', 'cp_db'),
    [string]$MySqlBin,
    [string]$RestoreCheckDatabase = 'probeta_restore_check',
    [switch]$NoFirstRun
)

$ErrorActionPreference = 'Stop'
$utf8 = New-Object System.Text.UTF8Encoding $false

# From "powershell -File" a list arrives as one string: -Databases "probeta_control,cp_db".
$Databases = @($Databases | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
if ($Time -notmatch '^\d{1,2}:\d{2}$') { throw "-Time debe ser una hora como 17:30 (se recibió '$Time')." }

$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) { throw 'Ejecute este script como administrador (clic derecho en PowerShell → Ejecutar como administrador).' }

if (-not $MySqlBin) {
    $MySqlBin = Get-ChildItem "$env:ProgramFiles\MySQL\MySQL Server *\bin\mysqldump.exe" -ErrorAction SilentlyContinue |
        Sort-Object FullName -Descending | Select-Object -First 1 | ForEach-Object { $_.DirectoryName }
    if (-not $MySqlBin) { throw 'No se encontró mysqldump.exe. Indique la carpeta con -MySqlBin "C:\...\MySQL Server 8.x\bin".' }
}
if (-not $BackupFolder) {
    $BackupFolder = if (Test-Path 'D:\') { 'D:\Backups\ProbetaControl' } else { 'C:\Backups\ProbetaControl' }
}
if ($CopyTo -and $CopyTo.StartsWith('\\')) {
    Write-Warning "La tarea se ejecuta como SYSTEM: para copiar a $CopyTo el equipo ($env:COMPUTERNAME$) necesita permiso de escritura en esa carpeta compartida."
}

# 1. Private folder: only SYSTEM (S-1-5-18) and Administrators (S-1-5-32-544), whatever the Windows language.
$home_ = Join-Path $env:ProgramData 'ProbetaControl\backup'
New-Item -ItemType Directory -Force $home_ | Out-Null
& icacls $home_ /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' | Out-Null
if ($LASTEXITCODE -ne 0) { throw "No se pudieron poner los permisos de $home_." }
New-Item -ItemType Directory -Force $BackupFolder | Out-Null

# 2. The account's password, in a MySQL option file.
$password = $env:PROBETA_BACKUP_PASSWORD
if (-not $password) {
    $secure = Read-Host "Contraseña de la cuenta de MySQL $User" -AsSecureString
    $password = [Runtime.InteropServices.Marshal]::PtrToStringAuto([Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure))
}
$cnf = Join-Path $home_ 'backup.cnf'
$quoted = '"' + $password.Replace('\', '\\').Replace('"', '\"') + '"'
[IO.File]::WriteAllText($cnf, "[client]`r`nuser=$User`r`npassword=$quoted`r`nhost=127.0.0.1`r`nport=$Port`r`n", $utf8)

$check = & (Join-Path $MySqlBin 'mysql.exe') "--defaults-extra-file=$cnf" --batch --skip-column-names -e "SELECT CURRENT_USER()" 2>&1
if ($LASTEXITCODE -ne 0) { throw "La cuenta $User no puede conectarse: $check" }

# 3. The script and its settings.
Copy-Item (Join-Path $PSScriptRoot 'backup-probeta.ps1') $home_ -Force
$settings = [ordered]@{
    BackupFolder = $BackupFolder
    CopyTo = $CopyTo
    Databases = $Databases
    MySqlBin = $MySqlBin
    CredentialsFile = $cnf
    RestoreCheckDatabase = $RestoreCheckDatabase
    KeepLast = 30
    KeepMonths = 12
}
[IO.File]::WriteAllText((Join-Path $home_ 'backup-settings.json'), ($settings | ConvertTo-Json), $utf8)

# 4. Event log source (errors and warnings of the backup show in Visor de eventos → Aplicación).
if (-not [Diagnostics.EventLog]::SourceExists('ProbetaControl Backup')) {
    New-EventLog -LogName Application -Source 'ProbetaControl Backup'
}

# 5. Scheduled task.
$taskName = 'Probeta Control - copia de seguridad'
$action = New-ScheduledTaskAction -Execute 'powershell.exe' `
    -Argument "-NoProfile -ExecutionPolicy Bypass -File `"$(Join-Path $home_ 'backup-probeta.ps1')`""
$trigger = New-ScheduledTaskTrigger -Weekly -DaysOfWeek Monday, Tuesday, Wednesday, Thursday, Friday -At $Time
$principal = New-ScheduledTaskPrincipal -UserId 'S-1-5-18' -LogonType ServiceAccount -RunLevel Highest
$taskSettings = New-ScheduledTaskSettingsSet -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
    -ExecutionTimeLimit (New-TimeSpan -Hours 2) -MultipleInstances IgnoreNew
Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $principal -Settings $taskSettings `
    -Description 'Copia de seguridad de la base de datos de Probeta Control (install-backup-task.ps1).' -Force | Out-Null
Write-Host "Tarea '$taskName': lunes a viernes a las $Time. Copias en $BackupFolder$(if ($CopyTo) { " y $CopyTo" })."

if ($NoFirstRun) { return }

# 6. First backup now, through the task (same account as every night).
Write-Host 'Primera copia de seguridad…'
Start-ScheduledTask -TaskName $taskName
Start-Sleep -Seconds 3
while ((Get-ScheduledTask -TaskName $taskName).State -eq 'Running') { Start-Sleep -Seconds 2 }
$result = (Get-ScheduledTaskInfo -TaskName $taskName).LastTaskResult
Get-Content (Join-Path $BackupFolder 'backup.log') -Encoding UTF8 -ErrorAction SilentlyContinue | Select-Object -Last 8 | ForEach-Object { Write-Host "  $_" }
if ($result -eq 0) { Write-Host 'Listo: la copia funciona.' -ForegroundColor Green }
else { Write-Warning "La primera copia terminó con el código $result. Vea $(Join-Path $BackupFolder 'backup.log')." }
