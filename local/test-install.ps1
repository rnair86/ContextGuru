#requires -Version 7.4
# Pack, install into an isolated tool path and run --doctor against an isolated database. No global tool is touched.
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

# Run from the repo root so global.json applies, and leave the caller's folder as it was.
Push-Location -LiteralPath (Split-Path -LiteralPath $PSScriptRoot)
$tempRoot = $null
$hadPreviousDb = Test-Path -LiteralPath 'Env:CONTEXTGURU_DB'
$previousDb = $env:CONTEXTGURU_DB
try {
    $tempRoot = Join-Path $env:TEMP ("contextguru-testinstall-" + [guid]::NewGuid().ToString('N'))
    $feed = Join-Path $tempRoot 'feed'
    $toolPath = Join-Path $tempRoot 'tool-path'
    $emptyFeed = Join-Path $tempRoot 'empty-feed'
    $emptyToolPath = Join-Path $tempRoot 'empty-tool-path'
    New-Item -ItemType Directory -Path $feed, $toolPath, $emptyFeed, $emptyToolPath | Out-Null

    # Install this exact version, so an older .nupkg left in the folder is never picked.
    $version = (dotnet msbuild src/ContextGuru -getProperty:Version).Trim()
    dotnet pack src/ContextGuru -c Release -o $feed

    # --source, not --add-source: nuget.org must not be searched for this package id.
    # --tool-path, not -g: the global tool must not be touched.
    dotnet tool install ContextGuru --version $version --source $feed --tool-path $toolPath
    Write-Host "PASS: pack and isolated tool install ($version)"

    $isolatedDbPath = Join-Path $tempRoot 'isolated.db'
    $env:CONTEXTGURU_DB = $isolatedDbPath
    $contextguru = Join-Path $toolPath 'contextguru.exe'
    $previousNativePreference = $PSNativeCommandUseErrorActionPreference
    $PSNativeCommandUseErrorActionPreference = $false
    try {
        $doctorOutput = & $contextguru --doctor 2>&1
        $doctorExit = $LASTEXITCODE
    }
    finally {
        $PSNativeCommandUseErrorActionPreference = $previousNativePreference
    }
    $doctorText = ($doctorOutput | Out-String)
    if ($doctorExit -ne 0) {
        throw "Installed contextguru --doctor failed with exit code $doctorExit. Output: $doctorText"
    }
    if ($doctorText -notmatch [regex]::Escape("version: $version")) {
        throw "Installed contextguru --doctor output does not contain 'version: $version'. Output: $doctorText"
    }
    $expectedDbPath = [System.IO.Path]::GetFullPath($isolatedDbPath)
    if ($doctorText -notmatch [regex]::Escape("database path: $expectedDbPath")) {
        throw "Installed contextguru --doctor output does not contain 'database path: $expectedDbPath'. Output: $doctorText"
    }
    if ($doctorText -notmatch [regex]::Escape('write test: skipped')) {
        throw "Installed contextguru --doctor output does not contain 'write test: skipped'. Output: $doctorText"
    }
    Write-Host "PASS: installed contextguru --doctor (version: $version, write test: skipped)"

    $previousNativePreference = $PSNativeCommandUseErrorActionPreference
    $PSNativeCommandUseErrorActionPreference = $false
    try {
        $negativeOutput = dotnet tool install ContextGuru --version $version --source $emptyFeed --tool-path $emptyToolPath 2>&1
        $negativeExit = $LASTEXITCODE
    }
    finally {
        $PSNativeCommandUseErrorActionPreference = $previousNativePreference
    }
    if ($negativeExit -eq 0) {
        throw "Install from an empty feed unexpectedly succeeded. Output: $($negativeOutput | Out-String)"
    }
    Write-Host "PASS: install from empty feed fails as expected (exit code $negativeExit)"
}
finally {
    if ($hadPreviousDb) {
        $env:CONTEXTGURU_DB = $previousDb
    }
    else {
        Remove-Item -LiteralPath 'Env:CONTEXTGURU_DB' -ErrorAction SilentlyContinue
    }
    try {
        if ($tempRoot -and (Test-Path -LiteralPath $tempRoot)) {
            Remove-Item -LiteralPath $tempRoot -Recurse -Force
        }
    }
    finally {
        Pop-Location
    }
}
