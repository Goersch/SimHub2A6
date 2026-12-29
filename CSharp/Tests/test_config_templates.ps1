$ErrorActionPreference = 'Stop'
$check = Join-Path $PSScriptRoot 'check_config_templates.ps1'
$fixture = Join-Path ([IO.Path]::GetTempPath()) ('SimHub2SimRig-template-tests-' + [Guid]::NewGuid().ToString('N'))
$ini = Join-Path $fixture 'INI'
$templates = Join-Path $ini 'Templates'
$names = @('A6', 'General', 'MODBUS', 'RIG')
$json = '{"parameterCount":2,"notes":["test"],"parameters":{"C00.01":{"default":0,"actualValues":{"1":0},"source":{"page":1}},"C00.02":{"default":1}}}'
$passed = 0

function Reset-Fixture {
    # Delete only the contents of our uniquely named, isolated fixture directory.
    Get-ChildItem -LiteralPath $ini -File | Remove-Item -Force
    Get-ChildItem -LiteralPath $templates -File | Remove-Item -Force
    foreach ($name in $names) {
        [IO.File]::WriteAllText((Join-Path $ini "SimHub2SimRigCom_$name.ini"), "[settings]`nfirst = 1`nsecond = 2`n")
        [IO.File]::WriteAllText((Join-Path $templates "SimHub2SimRigCom_$name.template.ini"), "[settings]`nfirst = 1`nsecond = 2`n")
    }
    foreach ($name in @('SimHub2SimRigHMI', 'Accelerometer')) {
        [IO.File]::WriteAllText((Join-Path $ini "$name.ini"), "[ui]`nrefresh_ms = 100`n")
        [IO.File]::WriteAllText((Join-Path $templates "$name.template.ini"), "[ui]`nrefresh_ms = 100`n")
    }
    [IO.File]::WriteAllText((Join-Path $ini 'A6.json'), $json)
    [IO.File]::WriteAllText((Join-Path $templates 'A6.template.json'), $json)
}

function Test-Case([string]$Name, [scriptblock]$Change, [string]$ExpectedError = '') {
    Reset-Fixture
    & $Change
    $failure = $null
    try { & $check -RepositoryRoot $fixture *> $null } catch { $failure = $_.Exception.Message }
    if ($ExpectedError) {
        if (-not $failure -or -not $failure.Contains($ExpectedError)) { throw "${Name}: Expected '$ExpectedError', got '$failure'" }
    } elseif ($failure) { throw "${Name}: Unexpected failure: $failure" }
    $script:passed++
    Write-Host "PASS: $Name"
}

try {
    New-Item -ItemType Directory -Path $templates -Force | Out-Null
    $localIni = Join-Path $ini 'SimHub2SimRigCom_General.ini'
    $templateIni = Join-Path $templates 'SimHub2SimRigCom_General.template.ini'
    $localJson = Join-Path $ini 'A6.json'
    $templateJson = Join-Path $templates 'A6.template.json'
    Test-Case 'Matching structures' {}
    Test-Case 'Different values, comments, ordering and INI casing are allowed' {
        [IO.File]::WriteAllText($localIni, "# local`n[SETTINGS]`nSECOND = 999`nFIRST = custom=value`n")
        [IO.File]::WriteAllText($localJson, $json.Replace('"default":0', '"default":123').Replace('"1":0', '"1":456').Replace('["test"]', '["other", "notes"]'))
    }
    Test-Case 'Local INI addition needs template addition' { Add-Content $localIni 'third = 3' } 'Missing key [settings] third'
    Test-Case 'Local INI deletion needs template deletion' { [IO.File]::WriteAllText($localIni, "[settings]`nfirst = 1") } 'Extra key [settings] second'
    Test-Case 'Template INI addition needs local addition' { Add-Content $templateIni 'third = 3' } 'Extra key [settings] third'
    Test-Case 'Section addition' { Add-Content $localIni "`n[new_section]" } 'Missing section [new_section]'
    Test-Case 'Section deletion' { [IO.File]::WriteAllText($localIni, "[other]`nfirst=1") } 'Extra section [settings]'
    Test-Case 'Duplicate INI key' { Add-Content $templateIni 'FIRST=3' } 'duplicate key'
    Test-Case 'Duplicate INI section' { Add-Content $templateIni '[settings]' } 'Duplicate section'
    Test-Case 'Malformed INI' { Add-Content $templateIni 'invalid line' } 'Invalid INI line'
    Test-Case 'Missing template' { Remove-Item -LiteralPath $templateIni } 'Missing template: SimHub2SimRigCom_General.template.ini'
    Test-Case 'New Com files are discovered' { [IO.File]::WriteAllText((Join-Path $ini 'SimHub2SimRigCom_New.ini'), "[new]`nkey=1") } 'Missing template: SimHub2SimRigCom_New.template.ini'
    Test-Case 'Fresh checkout without ignored files' { Get-ChildItem -LiteralPath $ini -File | Remove-Item }
    Test-Case 'HMI fields are checked' { Add-Content (Join-Path $ini 'SimHub2SimRigHMI.ini') 'new_setting = 1' } 'Missing key [ui] new_setting'
    Test-Case 'Accelerometer fields are checked' { Add-Content (Join-Path $ini 'Accelerometer.ini') 'new_setting = 1' } 'Missing key [ui] new_setting'
    Test-Case 'Optional display settings may be saved locally' {
        Add-Content (Join-Path $ini 'Accelerometer.ini') 'chart_vl_axes = 4'
        Add-Content (Join-Path $ini 'SimHub2SimRigHMI.ini') "`n[room_light]`nurl = http://localhost/"
    }
    Test-Case 'HMI template remains required on a clean checkout' {
        Get-ChildItem -LiteralPath $ini -File | Remove-Item
        Remove-Item -LiteralPath (Join-Path $templates 'SimHub2SimRigHMI.template.ini')
    } 'Missing template: SimHub2SimRigHMI.template.ini'
    Test-Case 'Accelerometer template remains required on a clean checkout' {
        Get-ChildItem -LiteralPath $ini -File | Remove-Item
        Remove-Item -LiteralPath (Join-Path $templates 'Accelerometer.template.ini')
    } 'Missing template: Accelerometer.template.ini'
    Test-Case 'Standard templates remain required without local files' {
        Get-ChildItem -LiteralPath $ini -File | Remove-Item
        Remove-Item -LiteralPath $templateIni
    } 'Missing template: SimHub2SimRigCom_General.template.ini'
    Test-Case 'A6 parameter deletion with consistent count' {
        [IO.File]::WriteAllText($localJson, $json.Replace('"parameterCount":2', '"parameterCount":1').Replace(',"C00.02":{"default":1}', ''))
    } "Extra field $['parameters']['C00.02']"
    Test-Case 'A6 parameter addition with consistent count' {
        [IO.File]::WriteAllText($localJson, $json.Replace('"parameterCount":2', '"parameterCount":3').Replace('"C00.02":{"default":1}', '"C00.02":{"default":1},"C00.03":{"default":2}'))
    } "Missing field $['parameters']['C00.03']"
    Test-Case 'A6 nested field deletion' { [IO.File]::WriteAllText($localJson, $json.Replace(',"source":{"page":1}', '')) } "Extra field $['parameters']['C00.01']['source']"
    Test-Case 'A6 nested field addition' { [IO.File]::WriteAllText($localJson, $json.Replace('"page":1', '"page":1,"newField":0')) } "Missing field $['parameters']['C00.01']['source']['newField']"
    Test-Case 'A6 drive key addition' { [IO.File]::WriteAllText($localJson, $json.Replace('"1":0', '"1":0,"2":0')) } "Missing field $['parameters']['C00.01']['actualValues']['2']"
    Test-Case 'A6 JSON field casing is significant' { [IO.File]::WriteAllText($localJson, $json.Replace('"default":0', '"Default":0')) } "Missing field $['parameters']['C00.01']['Default']"
    Test-Case 'Invalid local A6 count' { [IO.File]::WriteAllText($localJson, $json.Replace('"parameterCount":2', '"parameterCount":3')) } 'parameterCount must equal'
    Test-Case 'Invalid template A6 count without local file' {
        Remove-Item -LiteralPath $localJson
        [IO.File]::WriteAllText($templateJson, $json.Replace('"parameterCount":2', '"parameterCount":3'))
    } 'parameterCount must equal'
    Test-Case 'Missing A6 template' { Remove-Item -LiteralPath $templateJson } 'A6.template.json'
    Test-Case 'Malformed A6 JSON' { [IO.File]::WriteAllText($templateJson, '{') } 'JSON'
    Test-Case 'A6 parameter must remain an object' { [IO.File]::WriteAllText($templateJson, $json.Replace('"C00.02":{"default":1}', '"C00.02":1')) } 'must be an object'
    Test-Case 'Paired additions and deletions pass' {
        foreach ($path in @($localIni, $templateIni)) { [IO.File]::WriteAllText($path, "[new]`nthird=3") }
        foreach ($path in @($localJson, $templateJson)) { [IO.File]::WriteAllText($path, $json.Replace('C00.02', 'C00.03')) }
    }
    Write-Host "Configuration template regression tests passed: $passed"
} finally {
    # The target is constructed directly under TEMP with a GUID, never supplied by a caller.
    $resolved = [IO.Path]::GetFullPath($fixture)
    $tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') + '\'
    if (-not $resolved.StartsWith($tempRoot, [StringComparison]::OrdinalIgnoreCase) -or
        [IO.Path]::GetFileName($resolved) -notmatch '^SimHub2SimRig-template-tests-[0-9a-f]{32}$') { throw 'Unsafe fixture cleanup path' }
    if (Test-Path -LiteralPath $resolved) { Remove-Item -LiteralPath $resolved -Recurse -Force }
}
