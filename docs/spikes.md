# Spike log

## F1 — Flash stock `hid_basic` onto the board (in progress, 2026-08-20)

**Environment found on this machine:**
- MPLAB X v6.25 and v6.30 installed (`C:\Program Files\Microchip\MPLABX`)
- XC32 v5.10 (pre-6.00, so -O2/-O3 are PRO-gated; -O1 is fine for this project)
- MCC + Harmony content manager present (`~\.mcc`)
- `usb_apps_device` repo already cloned at `C:\Repos\usb_apps_device`
- Board connected on both cables; PKOB enumerates as `USB\VID_04D8&PID_8107` ("PIC32MX470 Family", HidUsb driver). Target side (J12) enumerates nothing yet — expected, factory demo is not a USB device.

**Headless build: WORKS.** No IDE needed:

```powershell
& "C:\Program Files\Microchip\MPLABX\v6.30\mplab_platform\bin\prjMakefilesGenerator.bat" C:\Repos\usb_apps_device\apps\hid_basic\firmware\pic32mx470_curiosity.X
# then, with MPLABX gnuBins + xc32 v5.10 bin on PATH, inside the .X directory:
make -j8
```

- The project is **self-contained**: the whole Harmony USB stack is vendored under `src/config/pic32mx470_curiosity/` — no sibling Harmony repos needed, no MCC generation step needed for a stock build.
- Project was authored for XC32 4.45; builds cleanly with 5.10.
- Output: `dist/pic32mx470_curiosity/production/pic32mx470_curiosity.X.production.hex`.

**Flashing: BLOCKED on MPLAB X version — root cause found.**
- Both `mdb` (`hwtool` lists no tools) and `ipecmd -TPPKOB` (misleading "Could not find device ... install pack" error, exit 36) fail on v6.25 and v6.30.
- Root cause: **MPLAB X v6.20 is the last version supporting 3rd-generation debuggers** (PICkit 3 / ICD 3 / REAL ICE **and the 3rd-gen PICkit-On-Board = this board's PKOB**). Support removed starting v6.25. Sources:
  - https://www.microchip.com/en-us/about/media-center/blog/2024/discontinued-ide-support-for-gen3-tools
  - https://support.microchip.com/s/article/MPLAB-X-no-longer-supports-MCU-development-tools-with-the-3rd-generation-PICkit-On-Board-Debugger--PKOB
- Fix: install MPLAB X **v6.20** side-by-side (versions coexist) and use *its* `ipecmd`/`mdb` for programming only; building can stay on v6.30 toolchain.
- ipecmd notes for later: device flag is `-P32MX470F512H` (it prefixes "PIC" itself); programmer flag `-TPPKOB`; program+verify `-M`, release from reset `-OL`.

**Flashing: SOLVED (2026-08-20).** MPLAB X v6.20 installed side-by-side (unattended: `MPLABX-v6.20-windows-installer.exe --mode unattended`). Its `ipecmd` drives the PKOB headlessly — no IDE needed after all:

```powershell
& 'C:\Program Files\Microchip\MPLABX\v6.20\mplab_platform\mplab_ipe\ipecmd.exe' `
  -P32MX470F512H -TPPKOB -F"<path>.hex" -M -OL
```

- First run auto-downgraded the PKOB firmware to v6.20's suite (01.56.09) — expected, harmless, reversible.
- Result: `Program Succeeded. Operation Succeeded`, and the target now enumerates as **HID `VID_04D8&PID_003F`** on J12. **F1 core: DONE.**
- Note for the future: v6.25+ cannot talk to this PKOB at all (IDE or CLI) — always flash via v6.20. Building stays on v6.30 toolchain + XC32 5.10.

**Remaining F1 nice-to-haves:** exercise 0x80/0x81 from the host (that's Spike H1's job now), verify pin map/active levels.

## H1 — Minimal C# WinRT console app: PASS (2026-08-20)

Code: `spikes/H1.HidConsole` (~90 lines, **zero NuGet packages**, TFM `net10.0-windows10.0.19041.0`).

Output against the freshly flashed board:

```
Matching devices: 1
Opened: VID=04D8 PID=003F UsagePage=FF00 Usage=01 Version=256
Sent LED toggle #1..#3
S1: released   (raw: 81 01, report len 65)
PASS: LED toggles sent, button polling round-trips working.
```

Confirmed:
- `HidDevice.GetDeviceSelector(0xFF00, 0x01, 0x04D8, 0x003F)` finds exactly one device; `FromIdAsync(ReadWrite)` opens it.
- Output reports via `CreateOutputReport()` + 65-byte buffer (`[0]` = report ID 0) work; `SendOutputReportAsync` drives the LED.
- `InputReportReceived` + a Channel gives a clean async receive; 0x81 replies arrive well within 500 ms.
- Conclusion: **WinRT route is the one** — Spike H2 (P/Invoke fallback) is NOT needed.

## F2 — Firmware edit-build-flash loop: PASS (2026-08-20)

- Firmware project **forked into this repo** at `firmware/` (196 files: `src/app.c`, `src/main.c`, `src/config/pic32mx470_curiosity/`, `pic32mx470_curiosity.X` minus build artifacts). A repo-boundary hook blocks editing the vendor clone — fork was the plan for M2 anyway. All project file references verified intact after the fork.
- Added `case 0x82` (echo payload) to `app.c`, regenerated makefiles, `make -j8`, flashed via v6.20 `ipecmd` — C# test: `F2 PASS: 0x82 echoed 62-byte payload verbatim.`
- Full loop timing: seconds for build, ~20 s for flash. Iteration is cheap.

## Spike verdicts → plan impact

- F1 ✅, H1 ✅, F2 ✅, H2 skipped (WinRT confirmed). P1 (unsolicited event reports) folds into M4.
- The full iteration loop is scripted end to end: `make` (v6.30 toolchain) → `ipecmd` (v6.20) → `dotnet run`. Proceed to M2.

## M2 + M3 (same day): protocol v1 firmware + C# library — DONE

- `firmware/src/app.c`: replaced the demo switch with `APP_ProcessCommand()` — uniform `[cmd][seq]` → `[cmd][seq][status][payload]`, logical pin abstraction (RGB active-low hidden from the host), commands 0x01/0x10/0x11/0x20/0x7F. BSP macros confirmed the researched pin map (LED1=RE4, LED2=RE6, LED3=RE7, RGB=RB10/RB3/RB2 active-low, S1=RD6 pull-up).
- `host/Curiosity.Hid`: `CuriosityBoard` — concurrent-safe command API via seq-keyed `TaskCompletionSource` map.
- Smoke test: GET_INFO, 61-byte echo, per-pin on/off/toggle with state verification, bulk set + alter-mask semantics, inputs read, client-side arg validation — **ALL PASS, 2.0 ms mean round trip** (matches the researched 1 ms-interrupt-endpoint prediction).
- Gotcha for the future: C# collection expressions (`[...]`) can't target `ReadOnlyMemory<byte>` parameters (CS9174) — use `new[] {...}` or `default`.

## M4: input events + hotplug — DONE (2026-08-20)

- Firmware v0.2: `APP_UpdateInputs()` debounces S1 with the CP0 core timer (20 ms, 48 MHz tick); on debounced change the idle path sends an unsolicited `[0xE0][counter][0x00][inputs]` report. Commands keep priority for the shared tx buffer.
- Host: events route by `cmd >= 0xE0` *before* the seq-based pending-map lookup (an event counter colliding with an in-flight command seq must not resolve that command). `CuriosityBoardWatcher` wraps `DeviceWatcher` for connect/disconnect.
- Hardware-verified by the user: every EVENT line preceded its POLL counterpart; a sub-50 ms tap was caught only by the event path. `host/Curiosity.EventTest` is the repro.
- Verification lesson: an agent-run test window requiring a physical button press fails silently when nobody is at the board — the poll-vs-event dual diagnostic distinguishes "path broken" from "nobody pressed"; better yet, have the user run it.

## M6 part 1: RGB PWM — DONE (2026-08-20)

- Firmware v0.3: 8-bit **software PWM** for the three RGB channels (avoids regenerating the MCC config for OC modules). Phase from the free-running CP0 core timer: 1024 ticks/step × 256 steps at 48 MHz ≈ 183 Hz, both powers of two so the phase wraps cleanly. `APP_PwmTask()` runs every `APP_Tasks` pass and owns the RGB latches; digital SET_PIN maps to duty 255/0 so the APIs stay coherent.
- Protocol: `0x13 SET_PWM [pin 3..5][duty]`; non-RGB pins → status 0x02.
- Library: `SetPwmAsync(pin, duty)` + `SetColorAsync(r, g, b)`.
- ControlPanel: R/G/B sliders with per-channel coalesced sending (one command in flight, latest value wins) + live color swatch.
- Verified: smoke test fade/coherence/arg-validation PASS on hardware.

**Empirical finding — exclusive access:** `HidDevice.FromIdAsync(ReadWrite)` fails (returns null) while another process has the board open. One app at a time; close the ControlPanel before running the test consoles.

**Follow-up fix (same day):** `CuriosityBoardWatcher` originally attempted the open only once (on the DeviceWatcher Added event), so an app started while the board was busy sat on "Waiting for board..." forever. It now retries every 2 s while the board is present and connects by itself once the other process releases it.

**Board fact:** the DM320103 has **no temperature sensor**; J2 is the debugger-select jumper (the tall black block is the jumper shunt). If temperature is ever wanted: CTMU die-temp (no hardware) or an MCP9700 on a mikroBUS AN pin — both routes require implementing the ADC (the open analog stretch item). Decision 2026-08-20: skipped.

## M6 part 2: header GPIO — DONE (2026-08-20)

- Firmware v0.4: 28 header pins (J17 3–6 + both mikroBUS sockets, ids 16–43; map in `docs/research/header-pinmap.md`). `CONFIG_PIN` (0x12) handles ANSEL (analog pins default analog!), pull-up/down via CNPU/CNPD, direction via TRIS; `READ_PIN` (0x21) reads PORT. Register access via the PIC32MX uniform port-block layout (0x100 stride, CLR/SET/INV shadows at +4/+8/+12).
- Prerequisite verified before coding: `JTAGEN=OFF` already in the config bits (RB13/RB11/RB12/RB10 free as GPIO — also why the RGB red LED works at all).
- **Self-verification trick (no wiring needed):** an output driven high/low must read back on PORT, and a floating input must follow its pull-up/pull-down. Both pass on RB13 → the electrical path is proven, not just the protocol.
- Library: pin enum extended (ids 16–43), `PinMode`, `ConfigurePinAsync`, `ReadPinAsync`; `DeviceInfo` gains HeaderPinFirst/Count. Panel: header-pin section (pin + mode combos, High toggle, Read).
- Caveat recorded in the pin map doc: J17 positional order (pins 3–6 ↔ RB13/RE2/RE1/RE0) comes from schematic geometry only — verify with a meter before trusting positions.
- Remaining stretch idea (open, optional): analog reads on the AN-capable pins — needs hand-written AD1 init, deferred.

## M5: WinForms control panel — DONE (2026-08-20)

- `host/Curiosity.ControlPanel`: LED checkboxes, bulk "all off", live S1 indicator, watcher-driven status. All board callbacks marshaled with `BeginInvoke` (events arrive on thread-pool threads).
