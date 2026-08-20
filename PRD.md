# PRD / Plan — USB HID GPIO Control for the Curiosity PIC32MX470

**Status:** Draft (research complete, spikes pending)
**Date:** 2026-08-20
**Board:** Microchip Curiosity PIC32MX470 Development Board (DM320103)
**Goal:** Control pins (LEDs, header GPIO) and read the on-board button from a handwritten Windows C# application over USB HID — no third-party libraries on the host.

---

## 1. Summary

Build two pieces:

1. **Firmware** for the on-board PIC32MX470F512H: a vendor-defined USB HID device with 64-byte interrupt IN/OUT reports, implementing a small command/response protocol for GPIO set/read/configure. Based directly on Microchip's Harmony v3 `hid_basic` demo, which has a first-class configuration for this exact board.
2. **Host application** in C# (WinForms or console, .NET 8/9): finds the device by VID/PID, sends commands, receives responses and button-change events. Uses only Microsoft-shipped APIs — either WinRT `Windows.Devices.HumanInterfaceDevice` (recommended) or hand-written P/Invoke (fallback).

HID is the right transport: Windows binds the inbox HID class driver with zero driver installation, gives free message framing (fixed 64-byte reports), robust device identification by VID/PID, and free hotplug events. The trade-off vs USB CDC (virtual COM port, trivially usable via `System.IO.Ports.SerialPort`) was considered: CDC has simpler host code but suffers COM-port-number roulette and requires inventing byte-stream framing. HID wins for a robust tool.

## 2. Hardware facts (verified against user's guide DS70005283B)

- **MCU:** PIC32MX470F512H (U9), full-speed USB device module on-chip.
- **Two USB connectors — do not confuse them:**
  - **J3 (mini-B)** = debug USB → on-board PKOB programmer/debugger. MPLAB X sees it as "Starter Kits (PKOB)".
  - **J12 (micro-AB)** = target USB → wired directly to the PIC32's USB module. This is where the HID device enumerates.
- **Power:** jumper **J8** selects the source: 1-3 = target USB J12, 4-3 = debug USB J3, 5-3 = external. The board can run entirely from J12 once programmed. Leave **J13** (host-mode VBUS drive) off — we are a device.
- **Clock:** 20 MHz crystal on board; the demo config bits give SYSCLK 96 MHz and the required 48 MHz USB clock (`FPLLIDIV=DIV_5, FPLLMUL=MUL_24, UPLLIDIV=DIV_5, UPLLEN=ON`). Copy the demo config verbatim — USB clocking just works.

### User I/O map

| Item | Pin | Active level |
|---|---|---|
| LED1 (red) | RE4 | high |
| LED2 (yellow) | RE6 | high |
| LED3 (green) | RE7 | high |
| RGB LED red | RB10 | low (PWM-capable via OC remap) |
| RGB LED green | RB3 | low |
| RGB LED blue | RB2 | low |
| Button S1 | RD6 | low when pressed |

Additional GPIO available on mikroBUS sockets (J5, J10) and expansion header J17 — exact pin list to be enumerated during Spike F1.

*Caveat: active levels come from a community repo (hpaluch/PIC32MX470-Curiosity), consistent with the Harmony BSP but not re-verified against the schematic. Verify in Spike F1.*

## 3. Toolchain (all free)

Already installed on this machine: MPLAB X v6.25 + v6.30, XC32 v5.10 (pre-6.00, so only -O1 free — fine here), MCC + Harmony content, and the `usb_apps_device` repo at `C:\Repos\usb_apps_device`.

**Critical constraint discovered (Spike F1):** this board's on-board PKOB is a 3rd-generation debugger, and **MPLAB X v6.20 is the last version that can talk to it** — support was removed in v6.25+. Programming/debugging must go through a v6.20 install (side-by-side is fine); building works on any version. See `docs/spikes.md`.

Canonical starting point: **`Microchip-MPLAB-Harmony/usb_apps_device`**, `apps/hid_basic/firmware/pic32mx470_curiosity.X` — a ready-made, fully self-contained MPLAB X project for this board (whole USB stack vendored under `src/config`; builds headlessly with `prjMakefilesGenerator.bat` + `make`).

## 4. Firmware design

Start from `hid_basic` and replace its toy command handler (`0x80` toggle LED, `0x81` read switch — no status, no framing) with the protocol below. The USB plumbing (descriptors, endpoints, Harmony HID function driver, report re-arm loop in `app.c`) is reused as-is.

### USB identity

- VID/PID: **0x04D8 / 0x003F** (Microchip demo IDs) for bench work. Fine for a personal project; Microchip offers free PID sub-licensing under their VID if this ever ships.
- Report descriptor: the canonical 28-byte Microchip vendor descriptor — Usage Page 0xFF00, Usage 0x01, 64-byte Input array + 64-byte Output array, **no report IDs**. Copy verbatim from `usb_device_init_data.c` in the demo config; do not "improve" it (known Windows enumeration pitfalls with modified vendor HID descriptors — Harmony usb repo issue #7).
- Endpoints: EP1 IN/OUT, interrupt, 64 bytes, bInterval 1 (1 ms polling).

### Protocol (v1)

All reports are 64 bytes. Lessons taken from MCP2221's documented HID protocol, plus a `seq` byte it lacks (its absence forces the Linux MCP2221 driver to serialize all traffic behind a mutex).

```
OUT (host→device): [cmd][seq][payload...62]
IN  (device→host): [cmd][seq][status][payload...61]     status 0x00 = OK
Event (unsolicited): [0xE0][counter][payload...]        cmd ≥ 0xE0 reserved for events
```

| cmd | Name | OUT payload | IN payload |
|---|---|---|---|
| 0x01 | GET_INFO | – | protocol ver, fw ver major/minor, board ID, pin count |
| 0x10 | SET_PIN | pin ID, value (0/1/2=toggle) | pin ID, resulting value |
| 0x11 | SET_PINS | bitmask + alter-mask (only masked pins change) | – |
| 0x12 | CONFIG_PIN | pin ID, direction (0=out/1=in), pull (0/up/down) | – |
| 0x20 | GET_INPUTS | – | full input snapshot as bitmask |
| 0xE0 | EVENT_INPUT_CHANGED | (device-initiated) | same layout as GET_INPUTS reply |

Design rules:
- **Every command gets a response**, including SETs (the demo's silent 0x80 makes a dead device undetectable).
- Response echoes `cmd` and `seq` → host keeps a pending-request dictionary keyed on seq; stale replies are discarded.
- Reads always return the whole input bank in one report — never one pin per round trip.
- Alter-mask on SET_PINS so one command can't clobber unmentioned pins (MCP2221 pattern).
- cmd 0x00 and 0xFF invalid, so all-zero / all-0xFF buffers self-identify as garbage.
- Buttons debounced **in firmware**; EVENT_INPUT_CHANGED sent on debounced change (~1–2 ms latency to host, effectively free on an idle interrupt endpoint).
- Pin IDs are logical (0=LED1, 1=LED2, … then header pins), mapped in a firmware table — the host never knows PIC32 port names.

Bandwidth is a non-issue: full-speed interrupt = 64 bytes/1 ms ≈ 64 KB/s per direction; command round trip ≈ 2–4 ms through the Windows HID stack.

## 5. Host application design (C#)

### Primary approach: WinRT `HidDevice` (recommended)

- TFM `net8.0-windows10.0.19041.0` (or net9.0 equivalent) — the WinRT projections ship **inside the .NET SDK** (`Microsoft.Windows.SDK.NET.dll`), zero `PackageReference`. Genuinely no third-party code.
- `HidDevice.GetDeviceSelector(0xFF00, 0x01, 0x04D8, 0x003F)` → `DeviceInformation.FindAllAsync` → `HidDevice.FromIdAsync(id, FileAccessMode.ReadWrite)`.
- Reads: `InputReportReceived` event (fires on a thread-pool thread — dispatch before touching UI). Writes: `CreateOutputReport()` + `SendOutputReportAsync`.
- Hotplug: `DeviceInformation.CreateWatcher(selector)` Added/Removed events.
- Report buffers are 65 bytes: byte 0 = report ID (0), bytes 1–64 = payload. Same rule on both API routes.
- Known wart: `FromIdAsync` returns **null** (no exception, no HRESULT) when the device is in use or access is denied. Vendor usage pages are not blocked (only keyboard/mouse pages are).

### Fallback: Win32 P/Invoke

If WinRT proves flaky (Spike H1 decides): enumerate via **cfgmgr32** (`CM_Get_Device_Interface_List` — two functions, no structs, sidesteps the notorious `SP_DEVICE_INTERFACE_DETAIL_DATA.cbSize` x64 trap of SetupDi), match with `HidD_GetAttributes`, open `CreateFile` with `FILE_FLAG_OVERLAPPED` + `FILE_SHARE_READ|WRITE`, then wrap the handle in `FileStream(handle, isAsync: true)` so reads/writes are plain `await stream.ReadAsync(...)` — no OVERLAPPED interop at all. Unplug surfaces as `IOException` on the pending read. ~150–250 lines total. A working sketch of both routes is preserved in `docs/research/` (see §9).

### App structure

- `HidTransport` — open/close, 65-byte read loop, write, hotplug reconnect.
- `CuriosityProtocol` — seq allocation, pending-request map (`TaskCompletionSource` per seq), timeout, event dispatch for 0xE0 reports. Public API: `Task<DeviceInfo> GetInfoAsync()`, `Task SetPinAsync(pin, value)`, `Task<uint> GetInputsAsync()`, `event InputsChanged`.
- UI: simple WinForms panel — LED toggles, RGB toggles, live button indicator, connection status. (Console smoke-test first.)

## 6. Spikes

Run these before committing to the milestone plan; each is a half-day-or-less experiment with a written conclusion.

| # | Spike | Question it answers | Done when |
|---|---|---|---|
| **F1** | Flash stock `hid_basic` onto the board | Does the whole toolchain + board + J12 enumeration path work end-to-end before we write any code? Also: verify LED/button pin mappings and active levels against the schematic. | Device shows up in Windows Device Manager as HID 04D8:003F; LED toggles via any existing generic HID tester; pin map confirmed. |
| **H1** | Minimal C# WinRT console app against stock `hid_basic` | Can WinRT `HidDevice` open this device, send `0x80` (LED toggles), send `0x81` and receive the reply? Does `FromIdAsync` behave? | LED toggles and button state prints from ~50 lines of C# with zero packages. |
| **H2** *(only if H1 fails/annoys)* | Same test via P/Invoke route | Is the cfgmgr32 + FileStream-async pattern solid? | Same behavior as H1. |
| **F2** | Modify one thing in firmware | Can we edit `app.c` (e.g., add command 0x82 = echo), rebuild with MCC/XC32, reflash, and see it on the host? Measures the edit-build-flash loop cost. | New command round-trips from the C# app. |
| **P1** *(optional)* | Unsolicited event report | Does an out-of-band `ReportSend` on button change arrive cleanly at the host while a command/response is in flight? | Button press fires the C# event with no interleaving corruption. |

Spike order: F1 → H1 (→ H2) → F2 → P1. After F2 succeeds, the risk is essentially retired and milestones below are safe to plan in detail.

## 7. Milestones

1. **M0 — Environment**: ✅ Done (2026-08-20). MPLAB X v6.25/v6.30, XC32 v5.10, MCC + Harmony content all installed; `usb_apps_device` already cloned at `C:\Repos\usb_apps_device` and self-contained. **Constraint discovered:** this board's debugger is the old-generation PKOB (SKDE, USB PID 0x8107), a 3rd-generation tool whose support was removed from MPLAB X v6.25+ — `ipecmd`/`mdb` on v6.25/v6.30 list no tools at all. **MPLAB X v6.20 is the last version that supports it** (per Microchip's gen-3 tools discontinuation notice); installing v6.20 side-by-side should restore both IDE and headless (`ipecmd`) flashing. See `docs/spikes.md`.
2. **M1 — Spikes**: F1 ✅ (board flashed via v6.20 `ipecmd`, enumerates as 04D8:003F), H1 ✅ (C# WinRT console app toggles LED + reads S1, zero packages — `spikes/H1.HidConsole`), H2 skipped (WinRT route confirmed). F2 remaining. Conclusions in `docs/spikes.md`.
3. **M2 — Firmware v1**: ✅ Done (2026-08-20). Protocol implemented in `firmware/src/app.c` (forked from hid_basic): GET_INFO (0x01), SET_PIN (0x10), SET_PINS with alter-mask (0x11), GET_INPUTS (0x20), ECHO (0x7F); `[cmd][seq]` echoed, status byte in every reply. CONFIG_PIN deferred until header pins are exposed (all current pins are fixed-function LEDs/button). Flashed and verified.
4. **M3 — Host library**: ✅ Done (2026-08-20). `host/Curiosity.Hid` (single public `CuriosityBoard` class: typed async API, seq-correlated pending-request map, 1 s timeouts, `CuriosityProtocolException` on error status) + `host/Curiosity.SmokeTest` exercising every command — ALL PASS, measured **2.0 ms per command round trip**.
5. **M4 — Events + hotplug**: ✅ Done (2026-08-20). Firmware v0.2: 20 ms core-timer debounce, unsolicited `0xE0` input-change reports (cmd ≥ 0xE0 reserved for events). Library: `CuriosityBoard.InputsChanged` event + `CuriosityBoardWatcher` (DeviceWatcher-based connect/disconnect). Verified on hardware: every press evented ahead of a parallel 20 Hz poll; one sub-50 ms press was caught *only* by the event path.
6. **M5 — UI**: ✅ Done (2026-08-20). `host/Curiosity.ControlPanel` — WinForms panel with per-LED toggles, "all off" (bulk SET_PINS), live S1 indicator via InputsChanged, and watcher-driven connect/disconnect status (unplug-safe).
7. **M6 — Stretch**: ✅ Done (2026-08-20), except analog reads (still open, optional). RGB PWM: fw v0.3, software PWM at ~183 Hz, `0x13 SET_PWM`, `SetPwmAsync`/`SetColorAsync`, panel sliders + swatch. Header GPIO: fw v0.4, 28 pins (J17 pins 3–6 = RB13/RE2/RE1/RE0; both mikroBUS sockets), `0x12 CONFIG_PIN` (input/output/pull-up/pull-down, ANSEL handled) + `0x21 READ_PIN`, pin ids 16–43, `ConfigurePinAsync`/`ReadPinAsync`, panel pin section. Electrically verified via output read-back and pull-resistor checks on RB13. Full pin map + conflict notes in `docs/research/header-pinmap.md`.

## 8. Risks & open questions

- **Toolchain friction** is the dominant risk (multi-GB downloads, MCC content manager quirks, first-connect PKOB firmware update) — this is why Spike F1 comes first and uses the unmodified demo.
- Active levels / pin map partially community-sourced — verify in F1.
- WinRT `FromIdAsync` null-with-no-reason failure mode — H2 is the escape hatch.
- Demo VID/PID collision with another 04D8:003F device on the same PC — acceptable for hobby use; free Microchip PID available if needed.
- Composite/multi-collection devices expose multiple HID paths — filter on usage page 0xFF00, not just VID/PID.

## 9. Reference material

Full research reports (firmware/board, C# host APIs, protocol design incl. MCP2221 analysis) should be preserved under `docs/research/`. Primary sources:

- User's guide DS70005283B: https://ww1.microchip.com/downloads/en/DeviceDoc/70005283B.pdf
- hid_basic demo (this board): https://github.com/Microchip-MPLAB-Harmony/usb_apps_device — `apps/hid_basic/firmware/pic32mx470_curiosity.X`, readme: https://microchip-mplab-harmony.github.io/usb_apps_device/apps/hid_basic/readme.html
- Report descriptor + endpoint config: `apps/hid_basic/firmware/src/config/pic32mx470_curiosity/usb_device_init_data.c`
- WinRT HID API: https://learn.microsoft.com/en-us/uwp/api/windows.devices.humaninterfacedevice
- MCP2221 protocol as design template: https://github.com/torvalds/linux/blob/master/drivers/hid/hid-mcp2221.c
- Board community notes: https://github.com/hpaluch/PIC32MX470-Curiosity
- Microchip VID/PID sub-licensing: https://www.microchip.com/usblicensing/
