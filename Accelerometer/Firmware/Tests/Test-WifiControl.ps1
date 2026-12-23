param()
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $PSScriptRoot))
$out = Join-Path $repo 'Accelerometer/Tests/work/wifi-controller'
New-Item -ItemType Directory -Force -Path $out, (Join-Path $out 'mbedtls') | Out-Null
# Compile the production controller in isolation; never copy local credentials.
foreach ($file in @('WifiControl.cpp', 'WifiControl.h', 'BoardConfig.h')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot "../Accelerometer/$file") -Destination $out -Force
}
foreach ($file in @('WifiControlTests.cpp', 'WifiTestRuntime.h')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $out -Force
}
[IO.File]::WriteAllText((Join-Path $out 'WifiSecrets.h'), 'constexpr char WIFI_AP_PASSWORD[] = "test-password";')
foreach ($header in @('Arduino.h', 'WiFi.h', 'DNSServer.h', 'Preferences.h', 'esp_random.h', 'mbedtls/gcm.h', 'mbedtls/platform_util.h')) {
    [IO.File]::WriteAllText((Join-Path $out $header), '#pragma once')
}
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vs) { throw 'Visual Studio C++ Build Tools are required.' }
$vcvars = Join-Path $vs 'VC/Auxiliary/Build/vcvars64.bat'
$batch = @"
@echo off
call "$vcvars" >nul
if errorlevel 1 exit /b 1
cl /nologo /EHsc /std:c++14 /W4 /WX /I. WifiControlTests.cpp /Fe:WifiControlTests.exe
if errorlevel 1 exit /b 1
WifiControlTests.exe
"@
[IO.File]::WriteAllText((Join-Path $out 'test.cmd'), $batch)
Push-Location $out
try {
    & $env:ComSpec /c test.cmd
    if ($LASTEXITCODE -ne 0) { throw 'Wi-Fi controller tests failed.' }
} finally { Pop-Location }
