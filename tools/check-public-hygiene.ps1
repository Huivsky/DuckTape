#Requires -Version 5.1
<#
.SYNOPSIS
    Проверяет, что в публичном репозитории нет внутренних документов,
    старых дизайн-материалов, локальных путей и похожих на секреты строк.
#>
param(
    [string]$RepoRoot = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($RepoRoot)) {
    $RepoRoot = Split-Path -Parent $PSScriptRoot
}

$forbiddenPaths = @(
    '^docs/(GOALS|MONETIZATION|PRODUCT-CONCEPT|PROJECT_CONTEXT|REDESIGN-PLAN|WORK_RULES)\.md$',
    '^docs/NEXT-TASK-PROMPT',
    '^(GOALS|PROJECT_CONTEXT|WORK_RULES)\.md$',
    '^design/(proposals|shots|concepts)/',
    '\.old\.ico$'
)
$forbiddenContent = @(
    'C:\\Проектики',
    'C:/Проектики',
    'C:\\Users\\user(?:\\|/|$)',
    'C:/Users/user(?:/|$)',
    'AppData\\Roaming',
    'ghp_[A-Za-z0-9]{20,}',
    'github_pat_[A-Za-z0-9_]{20,}',
    '-----BEGIN [A-Z ]*PRIVATE KEY-----',
    'AKIA[0-9A-Z]{16}',
    'xox[baprs]-[A-Za-z0-9-]{10,}'
)
$textExtensions = @('.md', '.txt', '.cs', '.xaml', '.csproj', '.ps1', '.json', '.yml', '.yaml', '.slnx', '.html', '.py', '.svg', '.xml', '.config', '.manifest', '.gitignore', '.gitattributes')
$skipContentCheck = @('tools/check-public-hygiene.ps1')

$errors = New-Object System.Collections.Generic.List[string]
$rawFiles = & git -C $RepoRoot ls-files -z
if ($LASTEXITCODE -ne 0) {
    throw "git ls-files failed with exit code $LASTEXITCODE"
}
$files = @((($rawFiles -join "`0") -split "`0") | Where-Object { $_ -ne '' })

foreach ($relative in $files) {
    $normalized = $relative -replace '\\', '/'
    foreach ($pattern in $forbiddenPaths) {
        if ($normalized -match $pattern) {
            $errors.Add("forbidden path: $normalized")
            break
        }
    }

    if ($skipContentCheck -contains $normalized) { continue }
    $ext = [System.IO.Path]::GetExtension($normalized).ToLowerInvariant()
    $name = [System.IO.Path]::GetFileName($normalized)
    if ($textExtensions -notcontains $ext -and $name -notin @('.gitignore', '.gitattributes')) { continue }

    $full = Join-Path $RepoRoot $relative
    if (-not (Test-Path -LiteralPath $full -PathType Leaf)) { continue }
    $text = [System.IO.File]::ReadAllText($full)
    foreach ($pattern in $forbiddenContent) {
        if ($text -match $pattern) {
            $errors.Add("forbidden content ($pattern): $normalized")
        }
    }
}

if ($errors.Count -gt 0) {
    foreach ($errorItem in $errors) {
        Write-Host "FAIL $errorItem" -ForegroundColor Red
    }
    Write-Host "PUBLIC HYGIENE FAILED: $($errors.Count) problem(s)" -ForegroundColor Red
    exit 1
}

Write-Host "PUBLIC HYGIENE OK: $($files.Count) tracked file(s) checked"
exit 0
