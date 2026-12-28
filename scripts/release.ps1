# Prepares the files of a release in dist. It publishes nothing.
# -ModsFrom uses a local copy of the mods release: only to rehearse, not for a real release.
param([string]$ModsFrom)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$dist = "$root\dist"
$version = ([xml](Get-Content "$root\Directory.Build.props")).Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'No valid version in Directory.Build.props.' }
$changes = [regex]::Match([IO.File]::ReadAllText("$root\CHANGELOG.md"), "(?ms)^## $([regex]::Escape($version))\s*\r?\n(.*?)(?=^## |\z)").Groups[1].Value.Trim()
if (-not $changes) { throw "CHANGELOG.md has no section for $version." }
if (git -C $root status --porcelain) { throw 'Commit your changes first.' }

if (Test-Path $dist) { Get-ChildItem $dist | Remove-Item -Recurse -Force }
& "$PSScriptRoot\get-mods.ps1" -From $ModsFrom
& "$PSScriptRoot\test.ps1"
foreach ($folder in 'bin', 'obj') { if (Test-Path "$root\src\ModManager\$folder") { Remove-Item -Recurse -Force "$root\src\ModManager\$folder" } }
& "$PSScriptRoot\build.ps1" | Out-Host
& "$PSScriptRoot\check-repo.ps1"

$exe = "$dist\PortalKnightsModManager.exe"
$built = (Get-Item $exe).VersionInfo.FileVersion
if ($built -ne "$version.0") { throw "The exe has version $built instead of $version." }
$sha = (Get-FileHash $exe).Hash.ToLower()
$noBom = New-Object Text.UTF8Encoding $false
[IO.File]::WriteAllText("$dist\app.json", "{`n  `"version`": `"$version`",`n  `"sha256`": `"$sha`"`n}`n", $noBom)
[IO.File]::WriteAllText("$dist\SHA256SUMS.txt", "$sha  PortalKnightsModManager.exe`n", $noBom)
Copy-Item "$root\LICENSE" "$dist\LICENSE.txt"
Copy-Item "$root\THIRD_PARTY_NOTICES.md" $dist
New-Item -ItemType Directory -Force "$dist\notes" | Out-Null
$notes = @"
$changes

## Download

Download ``PortalKnightsModManager.exe`` and open it. There is nothing to install.

Windows may show "Windows protected your PC", because the app is new and has no paid signature. Click **More info**, then
**Run anyway**. The [README](https://github.com/Raevv/portal-knights-mod-manager#windows-protected-your-pc) explains why.

SHA-256 of the exe: ``$sha``

Back up your saves before using any mod. Unofficial project, not affiliated with Keen Games or 505 Games.
"@
[IO.File]::WriteAllText("$dist\notes\v$version.md", $notes, $noBom)

Write-Host "`nReady: version $version, SHA-256 $sha"
if ($ModsFrom) { Write-Host 'REHEARSAL: the mods come from a local folder. Do not publish these files.' -ForegroundColor Yellow }
else {
    Write-Host 'To publish, after a last check:'
    Write-Host "gh release create v$version (Get-ChildItem dist -File).FullName --title v$version --notes-file dist\notes\v$version.md --target main"
}
