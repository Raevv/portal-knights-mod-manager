# Runs all tests on fake game folders. The real game is never used.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$env:PKMM_DIST = "$root\src\ModManager\BuiltIn"
dotnet test "$root\tests\ModManager.Tests" -c Release
if ($LASTEXITCODE) { throw 'Some tests failed.' }
