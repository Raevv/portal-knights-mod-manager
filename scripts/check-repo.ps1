# Looks for things that must never be published: personal names, folders and addresses, secrets, French text and
# unexpected files. Checks the files, every commit, and the built app.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
Set-Location $root
[Console]::OutputEncoding = [Text.Encoding]::UTF8 # for the output of git
$problems = New-Object Collections.Generic.List[string]
$rules = [ordered]@{
    'personal folder' = '(?i)[a-z]:[\\/]+(users|dev)[\\/]+\w'
    'user name'       = '(?i)\b' + [regex]::Escape($env:USERNAME) + '\b'
    'e-mail address'  = '(?i)\b[\w.+-]+@(?!users\.noreply\.github\.com|anthropic\.com)[\w-]+\.(com|net|org|fr|io)\b'
    'secret'          = '(ghp_|gho_|github_pat_|sk-ant-|AKIA)[A-Za-z0-9_-]{12,}|-----BEGIN [A-Z ]*PRIVATE KEY'
}
$french = '(?i)[\u00e0\u00e2\u00e7\u00e8\u00e9\u00ea\u00eb\u00ee\u00ef\u00f4\u00f9\u00fb\u0153]|\b(le|les|une|des|est|avec|pour|dans|fichier|dossier|jeu|erreur|sauvegarde)\b'

function Test-Text([string]$Where, [string]$Text, [switch]$Binary) {
    foreach ($rule in $rules.GetEnumerator()) {
        $match = [regex]::Match($Text, $rule.Value)
        if ($match.Success) { $problems.Add("$Where : $($rule.Key) '$($match.Value)'") }
    }
    if (-not $Binary) {
        $match = [regex]::Match($Text, $french)
        if ($match.Success) { $problems.Add("$Where : French text '$($match.Value)'") }
    }
}

$utf8 = [Text.Encoding]::UTF8
$files = @(git ls-files --cached --others --exclude-standard)
foreach ($file in $files) {
    if ($file -match '(?i)\.(exe|dll|zip|pdb|log|bak)$|NOTES\.md$') { $problems.Add("$file must not be published") }
    if ($file -notmatch '(?i)\.(png|ico)$' -and $file -ne 'scripts/check-repo.ps1') {
        Test-Text $file ([IO.File]::ReadAllText("$root\$file", $utf8))
    }
}
$commits = @(git rev-list --all)
foreach ($line in git rev-list --all --objects) {
    $sha, $path = $line -split ' ', 2
    if (-not $path -or $path -match '(?i)\.(png|ico)$|check-repo\.ps1$' -or (git cat-file -t $sha) -ne 'blob') { continue }
    Test-Text "history: $path" ((git cat-file -p $sha) -join "`n")
}
Test-Text 'commit messages' ((git log --all --format='%B') -join "`n")
foreach ($address in git log --all --format='%ae%n%ce' | Sort-Object -Unique) {
    if ($address -notmatch '@users\.noreply\.github\.com$|^noreply@github\.com$') { $problems.Add("commit address $address") }
}
$exe = "$root\dist\PortalKnightsModManager.exe"
if (Test-Path $exe) {
    $bytes = [IO.File]::ReadAllBytes($exe)
    Test-Text 'exe' ([Text.Encoding]::GetEncoding(28591).GetString($bytes)) -Binary
    # Text in the exe is UTF-16 and can start at an odd position.
    Test-Text 'exe' ([Text.Encoding]::Unicode.GetString($bytes)) -Binary
    Test-Text 'exe' ([Text.Encoding]::Unicode.GetString($bytes, 1, $bytes.Length - 1)) -Binary
}
if ($problems.Count) { $problems | Sort-Object -Unique; throw "$($problems.Count) problem(s) found." }
Write-Host "Nothing found: $($files.Count) files, $($commits.Count) commits, exe checked: $(Test-Path $exe)."
