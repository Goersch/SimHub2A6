param()
$ErrorActionPreference = 'Stop'
$out = Join-Path $PSScriptRoot '../../Tests/work/daily-archive'
New-Item -ItemType Directory -Force -Path $out | Out-Null
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vs) { throw 'Visual Studio C++ Build Tools are required.' }
$vcvars = Join-Path $vs 'VC/Auxiliary/Build/vcvars64.bat'
$source = Join-Path $PSScriptRoot 'DailyArchiveTests.cpp'
$batch = @"
@echo off
call "$vcvars" >nul
if errorlevel 1 exit /b 1
cl /nologo /EHsc /std:c++17 /W4 /WX /D_CRT_SECURE_NO_WARNINGS /D_CRT_NONSTDC_NO_WARNINGS "$source" /Fe:DailyArchiveTests.exe
if errorlevel 1 exit /b 1
DailyArchiveTests.exe
"@
[IO.File]::WriteAllText((Join-Path $out 'test.cmd'), $batch)
Push-Location $out
try {
    & $env:ComSpec /c test.cmd
    if ($LASTEXITCODE -ne 0) { throw 'Daily archive tests failed.' }
    $members = @(& tar -tf '2026-12-24.tar')
    if ($LASTEXITCODE -ne 0 -or ($members -join ',') -cne 'a.csv,b.csv,c.csv') { throw 'Standard TAR reader rejected archive members.' }
    $extracted = Join-Path $out 'extracted'
    New-Item -ItemType Directory -Force -Path $extracted | Out-Null
    & tar -xf '2026-12-24.tar' -C $extracted
    if ($LASTEXITCODE -ne 0) { throw 'Standard TAR extraction failed.' }
    $a = [IO.File]::ReadAllBytes((Join-Path $extracted 'a.csv'))
    $b = [IO.File]::ReadAllBytes((Join-Path $extracted 'b.csv'))
    if ($a.Length -ne 513 -or $b.Length -ne 8193) { throw 'Extracted CSV sizes differ.' }
    for ($i = 0; $i -lt $a.Length; $i++) {
        $expected = if ($i -eq 3) { 0 } else { 97 }
        if ($a[$i] -ne $expected) { throw 'Binary CSV content differs.' }
    }
    if (@($b | Where-Object { $_ -ne 98 }).Count -or [IO.File]::ReadAllText((Join-Path $extracted 'c.csv')) -cne 'late file') {
        throw 'Extracted CSV content differs.'
    }
} finally { Pop-Location }
