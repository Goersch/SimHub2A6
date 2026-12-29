param([string]$RepositoryRoot = (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)))
$ErrorActionPreference = 'Stop'

# Repository/build check only. Never copy local settings into distribution defaults.
$iniDirectory = Join-Path $RepositoryRoot 'INI'
$templateDirectory = Join-Path $iniDirectory 'Templates'
$problems = New-Object 'System.Collections.Generic.List[string]'

function Read-IniStructure([string]$Path) {
    $sections = @{}
    $section = $null
    foreach ($raw in [IO.File]::ReadAllLines($Path)) {
        $line = $raw.Trim()
        if (-not $line -or $line.StartsWith(';') -or $line.StartsWith('#')) { continue }
        if ($line.StartsWith('[') -and $line.EndsWith(']')) {
            $section = $line.Substring(1, $line.Length - 2)
            if ($sections.ContainsKey($section)) { throw "${Path}: Duplicate section [$section]" }
            $sections[$section] = @{}
        } else {
            $at = $line.IndexOf('=')
            if ($at -lt 0 -or $null -eq $section) { throw "${Path}: Invalid INI line: $raw" }
            $key = $line.Substring(0, $at).Trim()
            if (-not $key -or $sections[$section].ContainsKey($key)) { throw "${Path}: Empty or duplicate key [$section] $key" }
            $sections[$section][$key] = $true
        }
    }
    if ($sections.Count -eq 0) { throw "${Path}: No INI sections" }
    # Optional installation settings may be added by the UI or the user.
    $fileName = [IO.Path]::GetFileName($Path)
    if ($fileName -like 'SimHub2SimRigHMI*.ini') { $sections.Remove('room_light') }
    if ($fileName -like 'Accelerometer*.ini' -and $sections.ContainsKey('ui')) {
        foreach ($key in @('chart_vl_axes', 'chart_vr_axes', 'chart_hr_axes', 'chart_hl_axes')) { $sections['ui'].Remove($key) }
    }
    return $sections
}

function Compare-IniStructure($Local, $Template, [string]$Name) {
    foreach ($section in $Local.Keys) {
        if (-not $Template.ContainsKey($section)) { $problems.Add("${Name}: Missing section [$section]"); continue }
        foreach ($key in $Local[$section].Keys) {
            if (-not $Template[$section].ContainsKey($key)) { $problems.Add("${Name}: Missing key [$section] $key") }
        }
    }
    foreach ($section in $Template.Keys) {
        if (-not $Local.ContainsKey($section)) { $problems.Add("${Name}: Extra section [$section]"); continue }
        foreach ($key in $Template[$section].Keys) {
            if (-not $Local[$section].ContainsKey($key)) { $problems.Add("${Name}: Extra key [$section] $key") }
        }
    }
}

function Read-A6([string]$Path) {
    try { $data = Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json }
    catch { throw "${Path}: Cannot read A6 JSON: $($_.Exception.Message)" }
    if ($null -eq $data -or $data.parameters -isnot [pscustomobject]) { throw "${Path}: Missing parameters object" }
    $count = @($data.parameters.PSObject.Properties).Count
    if ($count -eq 0 -or $data.parameterCount -ne $count) { throw "${Path}: parameterCount must equal the number of parameters ($count)" }
    foreach ($parameter in $data.parameters.PSObject.Properties) {
        if ($parameter.Value -isnot [pscustomobject]) { throw "${Path}: Parameter $($parameter.Name) must be an object" }
    }
    return $data
}

function Compare-JsonStructure($Local, $Template, [string]$Path, [string]$Name) {
    # Scalar values and array contents (notes, page lists) are installation data.
    # Object fields include parameter IDs, metadata fields and actualValues drive IDs.
    if (($Local -is [pscustomobject]) -ne ($Template -is [pscustomobject])) {
        $problems.Add("${Name}: Object structure differs at $Path")
        return
    }
    if ($Local -isnot [pscustomobject]) { return }
    $localKeys = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
    $templateKeys = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
    foreach ($property in $Local.PSObject.Properties) { [void]$localKeys.Add($property.Name) }
    foreach ($property in $Template.PSObject.Properties) { [void]$templateKeys.Add($property.Name) }
    foreach ($key in $localKeys) {
        $child = "$Path['$key']"
        if (-not $templateKeys.Contains($key)) { $problems.Add("${Name}: Missing field $child") }
        else { Compare-JsonStructure $Local.PSObject.Properties[$key].Value $Template.PSObject.Properties[$key].Value $child $Name }
    }
    foreach ($key in $templateKeys) {
        if (-not $localKeys.Contains($key)) { $problems.Add("${Name}: Extra field $Path['$key']") }
    }
}

# Include new Com files automatically, and require the four standard templates
# even on a clean checkout with no ignored local configuration files.
$names = @('SimHub2SimRigCom_A6.ini', 'SimHub2SimRigCom_General.ini', 'SimHub2SimRigCom_MODBUS.ini', 'SimHub2SimRigCom_RIG.ini', 'SimHub2SimRigHMI.ini', 'Accelerometer.ini')
$names += @(Get-ChildItem -LiteralPath $iniDirectory -Filter 'SimHub2SimRigCom_*.ini' -File | ForEach-Object Name)
$names += @(Get-ChildItem -LiteralPath $templateDirectory -Filter 'SimHub2SimRigCom_*.template.ini' -File | ForEach-Object { $_.Name.Replace('.template.ini', '.ini') })
foreach ($name in ($names | Sort-Object -Unique)) {
    $templateName = $name.Replace('.ini', '.template.ini')
    $templatePath = Join-Path $templateDirectory $templateName
    if (-not (Test-Path -LiteralPath $templatePath -PathType Leaf)) { $problems.Add("Missing template: $templateName"); continue }
    $template = Read-IniStructure $templatePath
    $localPath = Join-Path $iniDirectory $name
    if (Test-Path -LiteralPath $localPath -PathType Leaf) {
        Compare-IniStructure (Read-IniStructure $localPath) $template $templateName
    } else { Write-Host "Template structure only (local file absent): $name" }
}
$a6Template = Read-A6 (Join-Path $templateDirectory 'A6.template.json')
$a6LocalPath = Join-Path $iniDirectory 'A6.json'
if (Test-Path -LiteralPath $a6LocalPath -PathType Leaf) {
    Compare-JsonStructure (Read-A6 $a6LocalPath) $a6Template '$' 'A6.template.json'
} else { Write-Host 'Template structure only (local file absent): A6.json' }
if ($problems.Count -gt 0) { throw ("Configuration template check failed:`n" + (($problems | Sort-Object) -join "`n")) }
Write-Host 'Configuration template structure check passed.'
