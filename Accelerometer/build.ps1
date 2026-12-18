param([switch]$Test)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
& (Join-Path $root 'CSharp/Tests/check_hmi_language.ps1') -RepositoryRoot $root
$out = Join-Path $PSScriptRoot 'bin'
New-Item -ItemType Directory -Force -Path $out | Out-Null
$assets = Join-Path $PSScriptRoot 'Assets'
$applicationIcon = Join-Path $assets 'Accelerometer.ico'
& (Join-Path $assets 'Build-ApplicationIcon.ps1') -Source (Join-Path $assets 'Accelerometer.png') -Destination $applicationIcon
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$common = @('/nologo', '/warn:4', '/warnaserror+', '/optimize+', '/platform:x64', '/langversion:5', '/codepage:65001', '/r:System.Core.dll')
$shared = @(Get-ChildItem -LiteralPath (Join-Path $root 'CSharp/Shared') -Filter '*.cs' | ForEach-Object FullName)
& $compiler @common /target:library "/out:$out/SimHub2SimRig.Shared.dll" /r:System.Web.Extensions.dll @shared
if ($LASTEXITCODE -ne 0) { throw 'Shared compilation failed.' }
$sources = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'CSharp') -Filter '*.cs' | ForEach-Object FullName)
$references = @("/r:$out/SimHub2SimRig.Shared.dll", '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', '/r:System.Windows.Forms.DataVisualization.dll')
& $compiler @common @references /target:winexe "/out:$out/Accelerometer.exe" "/win32icon:$applicationIcon" @sources
if ($LASTEXITCODE -ne 0) { throw 'Accelerometer compilation failed.' }
Copy-Item -LiteralPath (Join-Path $root 'CSharp/app.config') -Destination (Join-Path $out 'Accelerometer.exe.config') -Force
if ($Test) {
    $testOut = Join-Path $PSScriptRoot 'Tests/bin'
    New-Item -ItemType Directory -Force -Path $testOut | Out-Null
    Copy-Item -LiteralPath (Join-Path $out 'SimHub2SimRig.Shared.dll') -Destination $testOut -Force
    Copy-Item -LiteralPath (Join-Path $out 'Accelerometer.exe') -Destination $testOut -Force
    $tests = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'Tests') -Filter '*.cs' | ForEach-Object FullName)
    & $compiler @common @references /target:exe "/out:$testOut/Accelerometer.Tests.exe" "/r:$out/Accelerometer.exe" @tests
    if ($LASTEXITCODE -ne 0) { throw 'Accelerometer test compilation failed.' }
    & (Join-Path $testOut 'Accelerometer.Tests.exe') $root
    if ($LASTEXITCODE -ne 0) { throw 'Accelerometer tests failed.' }
}
Write-Host "Accelerometer build successful: $out"
