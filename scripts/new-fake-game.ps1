# Creates a fake game folder to try the app without any risk for the real game, and shortcuts to open the app on it.
# Two mods look installed by hand, one looks like an older version, and one file belongs to "another mod".
param([string]$Path = "$PSScriptRoot\..\fake-game", [switch]$ForeignLoader)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root = (Resolve-Path "$PSScriptRoot\..").Path
$builtIn = "$root\src\ModManager\BuiltIn"
$Path = [IO.Path]::GetFullPath($Path)
$game = "$Path\Portal Knights"
if (Test-Path $game) {
    if ((Get-Item "$game\portal_knights_x64.exe").Length -gt 1000) { throw 'This looks like a real game folder.' }
    Remove-Item -Recurse -Force $game
}
New-Item -ItemType Directory -Force "$game\mods\plugins", "$game\mods\config", "$game\mods\manager" | Out-Null
[IO.File]::WriteAllText("$game\portal_knights_x64.exe", 'Not a real game. This file is only for tests.')
[IO.File]::WriteAllText("$game\core_game.kfc_data", 'Fake game data')
[IO.File]::WriteAllText("$game\mods\plugins\someone-elses-mod.dll", 'Fake mod by another person')

$zips = if ($ForeignLoader) { @() } else { 'loader.zip', 'pk-compass.zip', 'pk-stash.zip' }
foreach ($zip in $zips) {
    $archive = [IO.Compression.ZipFile]::OpenRead("$builtIn\$zip")
    foreach ($entry in $archive.Entries) {
        $file = Join-Path $game $entry.FullName
        New-Item -ItemType Directory -Force (Split-Path $file) | Out-Null
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $file)
    }
    $archive.Dispose()
}
if ($ForeignLoader) { [IO.File]::WriteAllText("$game\dinput8.dll", 'Fake loader of another mod') }
else {
    [IO.File]::WriteAllText("$game\mods\plugins\PK_Craft.dll", 'Fake old version')
    [IO.File]::WriteAllText("$game\mods\config\pk_craft.ini", "; my settings`r`nEnabled=1`r`n")
    $sha = (Get-FileHash "$game\mods\plugins\PK_Craft.dll").Hash.ToLower()
    [IO.File]::WriteAllText("$game\mods\manager\installed.json", '{"schemaVersion":1,"packages":[{"id":"pk-craft","name":"PK Craft",' +
        '"version":"0.6.0","catalogDate":"2026-01-01T00:00:00Z","files":[{"path":"mods/plugins/PK_Craft.dll","size":16,"sha256":"' + $sha + '"}],"configFiles":[]}]}')
}
$shell = New-Object -ComObject WScript.Shell
$link = $shell.CreateShortcut("$Path\Try on the fake game.lnk")
$link.TargetPath = "$root\dist\PortalKnightsModManager.exe"
$link.Arguments = "--game `"$game`" --data `"$Path\app-data`""
$link.Save()
Write-Host "Fake game: $game"
