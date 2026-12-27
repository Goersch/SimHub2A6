param([switch]$Check)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$utf8 = New-Object System.Text.UTF8Encoding($false)
function Emit($name, $content) {
    $path = Join-Path $PSScriptRoot "Accelerometer/$name"
    $content = $content.Replace("`r`n", "`n")
    if ($Check) {
        if (-not (Test-Path $path) -or [IO.File]::ReadAllText($path).Replace("`r`n", "`n") -cne $content) { throw "Generated firmware resource is stale: $name" }
    } elseif (-not (Test-Path $path) -or [IO.File]::ReadAllText($path) -cne $content) { [IO.File]::WriteAllText($path, $content, $utf8) }
}
$obsoleteSdConfig = Join-Path $PSScriptRoot 'Accelerometer/SdConfig.generated.h'
if (Test-Path $obsoleteSdConfig) {
    if ($Check) { throw 'Obsolete generated firmware resource is present: SdConfig.generated.h' }
    Remove-Item -LiteralPath $obsoleteSdConfig
}
$language = [ordered]@{}
$active = $false
foreach ($line in [IO.File]::ReadAllLines((Join-Path $repo 'INI/Language.ini'))) {
    if ($line -match '^\[(.+)\]') { $active = $Matches[1] -eq 'AccelerometerWeb'; continue }
    if ($active -and $line -match '^\s*([^;#=]+?)\s*=\s*(.*)$') { $language[$Matches[1].Trim()] = $Matches[2].Trim() }
}
$html = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'WebUi.html'))
foreach ($match in [regex]::Matches($html, '(?:data-i18n="|\bt\([''"])([a-z_]+)')) {
    if (-not $language.Contains($match.Groups[1].Value)) { throw "Missing web language key: $($match.Groups[1].Value)" }
}
# These keys are selected dynamically by chart creation, pause state and the
# firmware status/error protocol rather than literal t('key') calls.
$dynamicKeys = @('sensor_vl','sensor_vr','sensor_hl','sensor_hr','pause','resume',
    'adxl_detected','adxl_not_detected',
    'sd_missing','sd_fat32','sd_error','sd_full','sd_ready','idle','recording',
    'sd_spi_error','sd_mount_error','sd_filesystem_error','sd_probe_error',
    'sd_stage_spi','sd_stage_mount','sd_stage_card','sd_stage_filesystem','sd_stage_probe','sd_stage_directory','sd_stage_ready',
    'record_error','record_full','sensors_missing','busy','invalid_file',
    'active_file','invalid_request','usb_active','invalid_time','delete_error',
    'unit','angle_unit','limit_angle',
    'detect_accelerometers','detecting_accelerometers',
    'wifi_apply','wifi_connect','wifi_scan','wifi_scanning',
    'wifi_connect_error','wifi_save_error','wifi_settings_error','wifi_scan_error','wifi_ap_error')
foreach ($key in $dynamicKeys) {
    if (-not $language.Contains($key)) { throw "Missing dynamic web language key: $key" }
}
foreach ($call in [regex]::Matches($html, '\bt\([''"](?<key>[a-z_]+)[''"],\{(?<arguments>[^}]+)\}\)')) {
    $key = $call.Groups['key'].Value
    $arguments = @([regex]::Matches($call.Groups['arguments'].Value, '(?:^|,)\s*(?<name>[A-Za-z_]\w*)\s*(?=:|,|$)') | ForEach-Object { $_.Groups['name'].Value })
    foreach ($placeholder in [regex]::Matches($language[$key], '\{(?<name>\w+)\}')) {
        if ($arguments -notcontains $placeholder.Groups['name'].Value) { throw "Unknown web language placeholder in ${key}: $($placeholder.Value)" }
    }
}
$json = ConvertTo-Json -InputObject $language -Compress
$html = $html.Replace('/*LANGUAGE*/{}', $json.Replace('<','\u003c').Replace('>','\u003e').Replace('&','\u0026'))
if ($html.Contains(')WEBRESOURCE"')) { throw 'Invalid raw string delimiter in web resource' }
Emit 'WebAssets.generated.h' "// Generated from WebUi.html and INI/Language.ini. Do not edit.`n#pragma once`n#include <Arduino.h>`nstatic const char WEB_PAGE[] PROGMEM = R`"WEBRESOURCE($html)WEBRESOURCE`";`n"
