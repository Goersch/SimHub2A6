# Repository instructions

## Configuration templates

- When adding or removing sections, parameters or data fields in `INI/A6.json`
  or `INI/SimHub2SimRigCom_*.ini`, update the corresponding file under
  `INI/Templates/` in the same change. Keep A6 `parameterCount` consistent.
- Local values may differ from template defaults. Never copy local settings or
  drive readings wholesale into templates to satisfy the structure check.
- Run `CSharp/Tests/check_config_templates.ps1` and
  `CSharp/Tests/test_config_templates.ps1`. The build always runs the structure
  check; `-Test` and `-UiTest` also run its regression tests. Missing ignored
  local files are allowed on a clean checkout; existing files must match.

## HMI language agent

- After changing `CSharp/HMI/`, or changing other code that produces HMI text,
  run the `hmi-language` sub-agent before completing the task. This is an
  explicit instruction to delegate this check. The agent must inspect the final
  changes, fix localization gaps, and verify them against `INI/Language.ini`.
- Repeat the agent check if further HMI changes are made after its review.
  Coordinate file ownership so agents do not edit the same files concurrently.
- The project custom agent is `.codex/agents/hmi-language.toml`; its maintained
  instructions are in `CSharp/Agents/HmiLanguage.md`. If the available spawn
  tool cannot select a custom agent type, spawn a sub-agent with those
  instructions explicitly included in its task.
- All application-owned visible HMI text must come from `INI/Language.ini`.
  Preserve protocol values, identifiers, file names and external diagnostic
  details. Use stable control names/tags in code and tests, never translated
  text, for behavior or control lookup.
- Run `powershell -NoProfile -ExecutionPolicy Bypass -File
  CSharp/Tests/check_hmi_language.ps1` and the relevant localization/UI tests.
  `CSharp/build.ps1` also runs the static language check on every build.

## Before every commit

- Before every commit, ask the user whether to refresh the SimHub configuration
  snapshot for that commit and wait for their answer. A request to commit alone
  does not authorize the snapshot; ask again for each commit.
- If the user agrees, fetch the current motion configuration from the local
  SimHub installation and copy it into the repository's `INI/` directory.
  If the user declines, skip the snapshot refresh and proceed with the commit.
- The current source is
  `C:\Program Files (x86)\SimHub\PluginsData\Common\MotionPlugin.GeneralSettingsV2.json`.
  Store the snapshot as `INI/MotionPlugin.GeneralSettingsV2.json`, preserving its
  original filename and all non-secret contents even though it is JSON rather
  than an INI file. Before staging, replace every `ApiToken` value with an empty
  string. Never commit API tokens from the live installation.
- When a snapshot is requested, refresh it from the live source; do not reuse an
  existing repository copy. Include it in the commit whenever its contents change.
- If a requested snapshot cannot be read or copied, report the problem and ask
  whether to commit without refreshing it. Do not modify the live SimHub
  configuration as part of this step.
