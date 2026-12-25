param()
$ErrorActionPreference = 'Stop'
$out = Join-Path $PSScriptRoot '../../Tests/work/sensor-clock'
New-Item -ItemType Directory -Force -Path $out, (Join-Path $out 'driver'), (Join-Path $out 'soc') | Out-Null
foreach ($file in @('SensorClock.h', 'BoardConfig.h')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot "../Accelerometer/$file") -Destination $out -Force
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'SensorClockTests.cpp') -Destination $out -Force
foreach ($header in @('Arduino.h', 'driver/gpio.h', 'esp_rom_gpio.h', 'soc/gpio_sig_map.h')) {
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
cl /nologo /EHsc /std:c++14 /W4 /WX /I. SensorClockTests.cpp /Fe:SensorClockTests.exe
if errorlevel 1 exit /b 1
SensorClockTests.exe
"@
[IO.File]::WriteAllText((Join-Path $out 'test.cmd'), $batch)
Push-Location $out
try {
    & $env:ComSpec /c test.cmd
    if ($LASTEXITCODE -ne 0) { throw 'Sensor clock tests failed.' }
} finally { Pop-Location }
