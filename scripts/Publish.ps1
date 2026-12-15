# KeyMux publish script
# Builds KeyMux.Tray in Release and copies the output to artifacts/publish/KeyMux.Tray
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    dotnet publish src\KeyMux.Tray\KeyMux.Tray.csproj -c Release -o artifacts\publish\KeyMux.Tray
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    Write-Output "published to $root\artifacts\publish\KeyMux.Tray"
}
finally {
    Pop-Location
}
