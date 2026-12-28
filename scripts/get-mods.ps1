# Puts the offline copy of the mods in src\ModManager\BuiltIn, after checking the SHA-256 values.
# Without -From, the latest public release is downloaded.
param([string]$From)
$ErrorActionPreference = 'Stop'
$target = "$PSScriptRoot\..\src\ModManager\BuiltIn"
$latest = 'https://github.com/Raevv/portal-knights-mods/releases/latest/download/mods.json'
$temp = Join-Path ([IO.Path]::GetTempPath()) ([Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $temp | Out-Null
try {
    function Get-One($url, $name) {
        if ($From) { Copy-Item -LiteralPath (Join-Path $From $name) -Destination "$temp\$name" }
        else { Invoke-WebRequest $url -OutFile "$temp\$name" -UseBasicParsing }
    }
    Get-One $latest 'mods.json'
    $list = [IO.File]::ReadAllText("$temp\mods.json") | ConvertFrom-Json
    if ($list.schemaVersion -ne 1) { throw "Unknown schemaVersion: $($list.schemaVersion)" }
    foreach ($package in @($list.loader) + $list.mods) {
        $name = ($package.downloadUrl -split '/')[-1]
        Get-One $package.downloadUrl $name
        if ((Get-FileHash "$temp\$name").Hash -ne $package.sha256) { throw "Wrong SHA-256: $name" }
    }
    New-Item -ItemType Directory -Force $target | Out-Null
    Get-ChildItem $target -File | Remove-Item
    Copy-Item "$temp\*" $target
    Write-Host "Built-in mods: $($list.release)"
}
finally { Remove-Item -Recurse -Force $temp }
