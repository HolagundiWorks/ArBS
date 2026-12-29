# Builds the installer. Needs the .NET 10 SDK and NSIS.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$app = Join-Path $PSScriptRoot 'app'
if (Test-Path $app) { Remove-Item $app -Recurse -Force }
dotnet publish "$root\src\ArBS.App" -c Release -r win-x64 --self-contained true -o $app
if ($LASTEXITCODE) { throw 'publish failed' }

# The uninstaller removes exactly what was installed.
$files = Get-ChildItem $app -Recurse -File | ForEach-Object { '  Delete "$INSTDIR\' + $_.FullName.Substring($app.Length + 1) + '"' }
$folders = Get-ChildItem $app -Recurse -Directory | Sort-Object { $_.FullName.Length } -Descending |
    ForEach-Object { '  RMDir "$INSTDIR\' + $_.FullName.Substring($app.Length + 1) + '"' }
Set-Content (Join-Path $PSScriptRoot 'files-to-remove.nsh') (@($files) + @($folders))

& "${env:ProgramFiles(x86)}\NSIS\makensis.exe" -V2 (Join-Path $PSScriptRoot 'arbs.nsi')
if ($LASTEXITCODE) { throw 'makensis failed' }
