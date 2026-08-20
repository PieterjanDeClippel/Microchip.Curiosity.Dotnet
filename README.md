# Microchip.Curiosity.Dotnet

Control the Microchip **Curiosity PIC32MX470** development board (DM320103) from C# over USB HID — no third-party libraries, no drivers.

- **`firmware/`** — MPLAB X project (fork of Harmony's `hid_basic`): a vendor-defined USB HID device with a `[cmd][seq][status]` protocol for LEDs, RGB PWM, button events, and expansion-header GPIO.
- **`host/Curiosity.Hid`** — the C# library (`CuriosityBoard`, `CuriosityBoardWatcher`), built only on the WinRT HID APIs that ship with the .NET SDK.
- **`host/Curiosity.ControlPanel`** — WinForms demo: LED toggles, RGB color sliders, live button indicator, header-pin control, hotplug-safe.
- **`host/Curiosity.SmokeTest`** / **`Curiosity.EventTest`** — hardware verification consoles.
- **`PRD.md`** and **`docs/`** — the plan, protocol spec, spike log, and research notes (including the board's pin maps and the MPLAB X ≤ 6.20 requirement for its PKOB debugger).

## Quick start

1. Build the firmware: `prjMakefilesGenerator.bat firmware\pic32mx470_curiosity.X` then `make` (MPLAB X ≥ 6.25 toolchain + XC32).
2. Flash it (needs **MPLAB X v6.20** — the last version supporting this board's PKOB debugger):
   `ipecmd.exe -P32MX470F512H -TPPKOB -F<hex> -M -OL`
3. Run `host\Curiosity.ControlPanel` (.NET 10, Windows).
