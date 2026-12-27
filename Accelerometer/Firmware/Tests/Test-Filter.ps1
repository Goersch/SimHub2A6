param()
$ErrorActionPreference = 'Stop'
$out = Join-Path $PSScriptRoot '../../Tests/work/filter-tests'
New-Item -ItemType Directory -Force -Path $out | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '../Accelerometer/Filter.h') -Destination $out -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '../Accelerometer/Inclination.h') -Destination $out -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'FilterTests.cpp') -Destination $out -Force
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vs) { throw 'Visual Studio C++ Build Tools are required.' }
$vcvars = Join-Path $vs 'VC/Auxiliary/Build/vcvars64.bat'
$batch = @"
@echo off
call "$vcvars" >nul
if errorlevel 1 exit /b 1
cl /nologo /EHsc /std:c++14 /W4 /WX /I. FilterTests.cpp /Fe:FilterTests.exe
if errorlevel 1 exit /b 1
FilterTests.exe
if errorlevel 1 exit /b 1
cl /nologo /EHsc /std:c++14 /W4 /WX /D_CRT_SECURE_NO_WARNINGS "$PSScriptRoot/LoggerFormatTests.cpp" /Fe:LoggerFormatTests.exe
if errorlevel 1 exit /b 1
LoggerFormatTests.exe
if errorlevel 1 exit /b 1
cl /nologo /EHsc /std:c++14 /W4 /WX "$PSScriptRoot/WireProtocolTests.cpp" /Fe:WireProtocolTests.exe
if errorlevel 1 exit /b 1
WireProtocolTests.exe
if errorlevel 1 exit /b 1
cl /nologo /EHsc /std:c++14 /W4 /WX "$PSScriptRoot/WebLiveTests.cpp" /Fe:WebLiveTests.exe
if errorlevel 1 exit /b 1
WebLiveTests.exe
if errorlevel 1 exit /b 1
cl /nologo /EHsc /std:c++14 /W4 /WX "$PSScriptRoot/ResourceStatsTests.cpp" /Fe:ResourceStatsTests.exe
if errorlevel 1 exit /b 1
ResourceStatsTests.exe
if errorlevel 1 exit /b 1
cl /nologo /EHsc /std:c++14 /W4 /WX "$PSScriptRoot/SdMountTests.cpp" /Fe:SdMountTests.exe
if errorlevel 1 exit /b 1
SdMountTests.exe
"@
[IO.File]::WriteAllText((Join-Path $out 'test.cmd'), $batch)
Push-Location $out
try {
    & $env:ComSpec /c test.cmd
    if ($LASTEXITCODE -ne 0) { throw 'Accelerometer filter tests failed.' }
} finally { Pop-Location }
