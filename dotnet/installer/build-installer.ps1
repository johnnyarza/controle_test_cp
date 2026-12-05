# Builds the Probeta Control installer: dotnet/installer/output/ProbetaControl-Setup-<version>.exe
#
#   powershell -ExecutionPolicy Bypass -File dotnet\installer\build-installer.ps1
#
# 1. Compiles the program in Release (one exe, libraries packed inside).
# 2. Runs its self-test (--selftest): the packed libraries load and work.
# 3. Downloads the .NET Framework 4.8 offline installer from Microsoft once (to installer\redist, not in git)
#    and checks that it is signed by Microsoft.
# 4. Compiles ProbetaControl.iss with Inno Setup 7 (ISCC.exe).
# Before a release, raise <Version> in src/ProbetaControl/ProbetaControl.csproj: the installer takes it from the exe.

$ErrorActionPreference = 'Stop'
$dotnetRoot = Split-Path $PSScriptRoot -Parent
$project = Join-Path $dotnetRoot 'src\ProbetaControl\ProbetaControl.csproj'
$exe = Join-Path $dotnetRoot 'src\ProbetaControl\bin\Release\net48\ProbetaControl.exe'

Write-Host '1/4 Compilando en Release...'
& dotnet build $project -c Release -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'La compilación falló.' }

Write-Host '2/4 Autoprueba del programa...'
$selfTest = Start-Process -FilePath $exe -ArgumentList '--selftest' -Wait -PassThru
if ($selfTest.ExitCode -ne 0) { throw "La autoprueba falló (código $($selfTest.ExitCode)); ver el registro del programa en %LOCALAPPDATA%\ProbetaControl\logs." }

Write-Host '3/4 Instalador sin conexión de .NET Framework 4.8...'
$redist = Join-Path $PSScriptRoot 'redist'
$dotNet = Join-Path $redist 'ndp48-x86-x64-allos-enu.exe'
if (-not (Test-Path $dotNet)) {
    New-Item -ItemType Directory -Force $redist | Out-Null
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    # Microsoft's link to the .NET Framework 4.8 offline installer.
    Invoke-WebRequest -Uri 'https://go.microsoft.com/fwlink/?linkid=2088631' -OutFile "$dotNet.part" -UseBasicParsing
    Move-Item "$dotNet.part" $dotNet -Force
}
$signature = Get-AuthenticodeSignature $dotNet
if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation') {
    throw "$dotNet no tiene una firma válida de Microsoft ($($signature.Status)). Bórrelo y vuelva a ejecutar el script."
}

Write-Host '4/4 Compilando el instalador...'
$iscc = @(
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 7\ISCC.exe'),
    (Join-Path $env:ProgramFiles 'Inno Setup 7\ISCC.exe'),
    (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 7\ISCC.exe')
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'No se encontró Inno Setup 7 (winget install JRSoftware.InnoSetup.7).' }
& $iscc /Q "/DSourceExe=$exe" "/DDotNetInstaller=$dotNet" (Join-Path $PSScriptRoot 'ProbetaControl.iss')
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup no pudo compilar el instalador.' }

Get-ChildItem (Join-Path $PSScriptRoot 'output') -Filter 'ProbetaControl-Setup-*.exe' |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1 |
    ForEach-Object { Write-Host ("Listo: {0} ({1:N1} MB)" -f $_.FullName, ($_.Length / 1MB)) }
