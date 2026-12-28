# Builds dist\PortalKnightsModManager.exe. Needs the .NET SDK. Run get-mods.ps1 once before.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
dotnet build "$root\src\ModManager\ModManager.csproj" -c Release
if ($LASTEXITCODE) { throw 'The build failed.' }
New-Item -ItemType Directory -Force "$root\dist" | Out-Null
Copy-Item "$root\src\ModManager\bin\Release\net48\PortalKnightsModManager.exe" "$root\dist" -Force
Get-Item "$root\dist\PortalKnightsModManager.exe"
