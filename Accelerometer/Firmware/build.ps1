param(
    [string]$Cli = "$env:LOCALAPPDATA/Programs/Arduino IDE/resources/app/lib/backend/resources/arduino-cli.exe",
    [string]$Fqbn = 'esp32:esp32:esp32s3:FlashSize=16M,FlashMode=qio,PSRAM=opi,PartitionScheme=app3M_fat9M_16MB,CDCOnBoot=cdc,USBMode=hwcdc',
    [string]$BuildPath = (Join-Path $PSScriptRoot 'build')
)
$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'Prepare-Firmware.ps1')
& $Cli compile --fqbn $Fqbn --build-path $BuildPath --warnings all (Join-Path $PSScriptRoot 'Accelerometer')
if ($LASTEXITCODE -ne 0) { throw 'Firmware compilation failed' }
