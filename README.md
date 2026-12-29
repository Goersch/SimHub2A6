# SimHub2SimRig

Die aktuelle Anwendung ist nach C# portiert und in zwei Programme aufgeteilt:

- **SimHub2SimRigHMI** enthält die Dialoge und Lichtbedienung.
- **SimHub2SimRigCom** übernimmt die gesamte Kommunikation, Bewegung, Aufzeichnung,
  Playback, Wartung, Schmierung und Leveling.

Bauen unter Windows mit .NET Framework 4.8:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\CSharp\build.ps1
```

Anschließend `CSharp/bin/SimHub2SimRigCom.exe` und
`CSharp/bin/SimHub2SimRigHMI.exe` starten. Das HMI kommuniziert ausschließlich über
eine lokale Named Pipe mit Com; für den Betrieb ist Python nicht erforderlich.

Startoptionen, Architektur, bestehende Datenformate, Simulation und Tests:
**[C#-Dokumentation](CSharp/README.md)**.

Die Python-Version mit `LIB`, `tools`, `analysis`, `tests` und ihren
Abhängigkeitsdateien liegt vollständig unter **[Python](Python/README.md)**.
`INI` und `LOG` im Hauptverzeichnis werden von beiden Versionen gemeinsam verwendet.
Die CSV-Aufzeichnungen liegen unter `LOG/SimHubData`.

Die folgenden Hardware- und SimHub-Hinweise gelten weiterhin. Die beschriebenen
Python-Startbefehle gehören zur für Regressionstests beibehaltenen Referenzversion.

## Python reference and hardware documentation

SimHub2A6 is a Windows bridge between the SimHub Motion Addon and a custom
seven-axis motion rig built with **StepperOnline A6 750 W servo motors and
drives**. SimHub sends calculated actuator positions over UDP; this application
validates them and controls the A6 drives over Modbus RTU/RS-485.

The project includes homing, synchronized position updates, four-corner load
leveling, load calibration, maintenance controls, greasing reminders, live
diagnostics, and CSV motion recording.

## Key features

### Leveling

The leveling workflow automatically compensates for uneven loads across the
rig and keeps the platform balanced during operation. It measures the current
load distribution, selects the most suitable fixed reference axis, and applies
small corrective offsets to the active actuators until the platform sits within
the configured tolerance. This reduces tilt, improves motion fidelity, and helps
keep the rig mechanically stable over time.

### Grease

The grease routine supports periodic maintenance for the rig's moving parts. It
tracks operating time, reminds the user when lubrication intervals are due, and
lets the operator run a controlled maintenance cycle for the selected axes. The
system can record the last greasing event and accumulate runtime so the service
schedule remains consistent and easy to monitor.

### Analysis

The analysis tools make it easier to inspect recorded SimHub motion data and
verify how the rig behaves in real use. The project can load CSV recordings,
plot target values and actual positions, compare motion traces, and highlight
signals such as ground deviation or calculated actual position. This is useful
for diagnosing setup issues, tuning geometry, and validating motion quality.

### Motion mode radio buttons

The mode selection controls the behaviour of the rig during operation. The
available radio-button options let the user switch between normal SimHub-driven
motion, actual-position reading, and a centered inactive mode. This makes it
possible to test individual axes, inspect actual feedback, or safely move the
rig to a neutral centered position without leaving SimHub control active.

## SimRig videos

A few videos of the rig are available on YouTube: [G3org1970](https://www.youtube.com/@G3org1970)

> [!WARNING]
> This software moves high-power machinery. Start with the rig unloaded, use
> conservative speed limits, and keep a tested hardware emergency stop within
> reach. Read [SECURITY.md](SECURITY.md) before enabling servo power.

## Installation and hardware overview

This project is designed for a custom seven-axis motion rig driven by
StepperOnline A6 750 W servo drives and controlled through Modbus RTU over
RS-485. The software acts as a bridge between SimHub motion data and the
physical rig, validating incoming positions, applying safety checks, and
sending synchronized actuator commands to the servo hardware.

The reference installation uses seven StepperOnline A6 750 W servo axes:

| Axis | Function | Default Modbus group |
| ---: | --- | --- |
| 1 | Front traction-loss slide | COM9 |
| 2 | Longitudinal/surge slide | COM9 |
| 3 | Rear traction-loss slide | COM9 |
| 4 | Front-left lift actuator | COM7 |
| 5 | Front-right lift actuator | COM6 |
| 6 | Rear-right lift actuator | COM7 |
| 7 | Rear-left lift actuator | COM6 |

Each A6 drive must have a unique Modbus slave ID matching its axis number. The
default connection is 115200 baud over three RS-485 adapters. Change the COM
ports and bus axis groups in `INI/SimHub2SimRigCom_MODBUS.ini` to match your wiring.

The supplied reference geometry is:

- 990 mm between the left and right lift actuators
- 1660 mm between the front and rear lift actuators
- 200 mm actuator stroke
- 900 mm center-of-gravity height
- 10 mm spindle pitch for axes 1–3 and 5 mm for axes 4–7

These values are installation-specific. Measure your rig and update the INI
before moving any axis.

The rig is organized as a four-corner lift platform with a dedicated surge axis
and two traction-loss axes. The actuators work together to generate pitch,
roll, heave, and longitudinal motion while the controller keeps the load
balanced and the safety limits enforced at software and hardware level.

## Requirements

- Windows 10 or Windows 11
- Python 3.10 or newer with Tkinter
- [SimHub](https://www.simhubdash.com/download-2/) with the Motion Addon enabled
- Seven StepperOnline A6 750 W servo motor/drive sets
- RS-485 adapters and correctly terminated, grounded Modbus wiring
- Mechanical end stops, drive limits, brakes where required, and a hardware
  emergency-stop circuit

SimHub supports generic serial/UDP controllers for custom motion systems. Its
official [Motion Addon getting-started guide](https://manual.simhubdash.com/motion-addon/getting-started)
explains how to enable the addon and create a platform.

## Installation

Open PowerShell in the directory that will contain the repository:

```powershell
git clone https://github.com/Goersch/SimHub2A6.git
cd SimHub2A6
python -m venv .venv
.\.venv\Scripts\Activate.ps1
python -m pip install --upgrade pip
python -m pip install -r Python/requirements.txt
```

COM creates missing local `INI/SimHub2SimRigCom_*.ini` files from the corresponding
`INI/Templates/*.template.ini` files at startup. Existing files are preserved. Before initializing the drives, verify every
`port`, `axes`, geometry, spindle pitch, per-axis minimum/maximum/homing
positions, zero offset, speed, and acceleration/deceleration values.

Run the Python application from the repository directory:

```powershell
.\.venv\Scripts\python.exe -m Python.SimHub2SimRig
```

To request a clean shutdown from another terminal:

```powershell
.\.venv\Scripts\python.exe -m Python.ShutDown
```

## SimHub configuration

### 1. Enable and build the motion platform

1. In SimHub, open **Add / Remove Features** and enable **Motion**.
2. Open **Motion → Configure your platform**.
3. Configure the reference rig as a four-corner 3DOF linear platform plus a
   dedicated surge axis and dual front/rear traction-loss axes.
4. Enter the measured geometry. For the reference rig, use 990 mm width,
   1660 mm length, 200 mm lift stroke, and 900 mm center-of-gravity height.
5. Add a **Generic UDP output** controller with seven axes.

SimHub's official controller documentation notes that generic UDP output is
intended for DIY or unsupported controllers whose protocol is known. Review the
[supported controllers](https://manual.simhubdash.com/motion-addon/supported-controllers)
and [supported motion setups](https://manual.simhubdash.com/motion-addon/supported-motion-setups)
pages before configuring a different geometry.

### 2. Configure Generic UDP output

Use these controller settings:

| Setting | Value |
| --- | --- |
| Target IP address | `127.0.0.1` |
| Target UDP port | `9999` |
| Controlled axes | `7` |
| Axis resolution | `17 bit` (`0`–`131071`) |
| Axis format | Decimal string |
| Startup command | `START` |
| Startup delay | `0 ms` |
| Update command | `POSITIONS <Axis1> <Axis2> <Axis3> <Axis4> <Axis5> <Axis6> <Axis7>` |
| Update command delay | `10 ms` |
| Shutdown command | `END` |
| Shutdown delay | `0 ms` |

The command text is case-insensitive in SimHub2A6, but the SimHub placeholders
such as `<Axis1>` are case-sensitive.

### 3. Assign axes

Assign and test one output at a time:

1. Axis 1 → front traction loss
2. Axis 2 → dedicated surge/longitudinal slide
3. Axis 3 → rear traction loss
4. Axis 4 → front-left lift
5. Axis 5 → front-right lift
6. Axis 6 → rear-right lift
7. Axis 7 → rear-left lift

Reverse an axis in SimHub only when its physical direction is opposite to the
table. Confirm direction at low gain with nobody in the rig.

### 4. Recommended reference-profile values

The included helper checks or updates three values in SimHub's active motion
profile:

- Front/Rear Traction Loss smoothing: `15`
- Generic UDP update delay: `10 ms`
- Four-lift geometry actuator spike filter: `135 mm/s`

Close SimHub first. Run a preview from the repository directory:

```powershell
python Python\tools\update_simhub_motion_config.py
```

If the detected device, profile, game, and changes are correct, open PowerShell
as Administrator and apply them:

```powershell
python Python\tools\update_simhub_motion_config.py --apply
```

The helper creates a timestamped backup next to SimHub's
`MotionPlugin.GeneralSettingsV2.json` and restores it if the write fails.
Profile gains and effects remain rig- and game-specific; begin at low gain and
tune one effect at a time.

## First safe startup

1. Disconnect mechanical loads where possible and clear the motion envelope.
2. Verify the hardware emergency stop disables every drive.
3. Configure each A6 slave ID and the INI COM-port mapping.
4. Start SimHub2A6 while SimHub motion output is disabled.
5. Use **Maintenance** to home and test one axis group at a time.
6. Confirm the displayed actual position and direction.
7. Test SimHub's manual axis assignment at minimum gain.
8. Only after every axis is correct, enable the complete geometry.

If homing, direction, limits, brakes, or communications are uncertain, stop and
remove servo power before troubleshooting.

## Configuration and generated data

The four local COM INI files, `INI/SimHub2SimRigHMI.ini`, and
`INI/Accelerometer.ini` are ignored by Git. Only their matching
`INI/Templates/*.template.ini` files are versioned and packaged. Each application
copies its missing local files from these templates at startup, preserving existing
settings. Restart the affected application after editing local settings.

- `INI/SimHub2SimRigCom_MODBUS.ini` contains serial settings and bus axis assignments.
- `INI/SimHub2SimRigCom_RIG.ini` contains geometry, motion limits and axis parameters.
- `INI/SimHub2SimRigCom_A6.ini` contains the `[a6_init]` drive initialization parameters.
- `INI/SimHub2SimRigCom_General.ini` contains motion control, homing, recording,
  leveling, greasing, and telemetry settings.
- `INI/SimHub2SimRigHMI.ini` contains display refresh, chart, color, and optional
  room-light settings. HMI receives position ranges and grease thresholds from Com.
- `INI/Accelerometer.ini` contains sensor serial, clock, firmware, and display settings.
  Its template leaves the serial port empty; select the local port in the application.
- `INI/Language.ini` contains every user-visible dialog string.
- `INI/grease_data.json`, `INI/leveling_offsets.json`, and
  `INI/simrig_load_values.json` are generated locally and intentionally ignored
  by Git. Neutral examples are available in `INI/examples/`.
- `LOG/` contains local logs and the recordings in `LOG/SimHubData/`; all are ignored.

Set room-light options under `[room_light]` in the HMI INI or in the private
`INI/room_light.ini` override. Use `uri` for the endpoint (with `{status}` for
on/off) and `request_timeout_ms` for its timeout.

## UDP protocol

SimHub2A6 listens on the configured UDP address and accepts semicolon-separated
ASCII commands:

```text
START
POSITIONS 65535 65535 65535 65535 65535 65535 65535
END
```

`POSITIONS` requires exactly seven integers in the configured inclusive range.
`START` begins motion recording, and `END` stops it. `SHUTDOWN` is reserved for
the included shutdown client and returns shutdown status datagrams.

## Development

```powershell
python -m pip install -r Python/requirements-dev.txt
python -m pytest Python/tests
python -m ruff check --config Python/pyproject.toml Python CSharp/Tests
python -m pyright --project Python/pyproject.toml
```

GitHub Actions runs the test suite on every push and pull request. Additional
developer information is in [DEVELOPMENT.md](DEVELOPMENT.md).

## License and trademarks

The source code is available under the [MIT License](LICENSE).

SimHub is a product of its respective owner. StepperOnline and A6 are marks of
their respective owner. This independent project is not affiliated with or
endorsed by SimHub or StepperOnline. Obtain the current A6 manual directly from
the manufacturer; the third-party PDF is intentionally not redistributed here.
