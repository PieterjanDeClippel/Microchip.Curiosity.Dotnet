# Research: USB HID GPIO-control protocol design — PIC32MX470 Curiosity + Windows C# host

*Agent research report, 2026-08-20.*

## 1. Prior art: Harmony v3 `hid_basic` demo protocol

Demo apps live in **Microchip-MPLAB-Harmony/usb_apps_device** (`apps/hid_basic`). PIC32MX470 Curiosity is an explicitly supported board config (`firmware/src/config/pic32mx470_curiosity/`).

Confirmed protocol (from `apps/hid_basic/firmware/src/app.c`, master):
- Device posts a 64-byte `USB_DEVICE_HID_ReportReceive` and switches on `receiveDataBuffer[0]`:
  - **0x80 — Toggle LED.** `LED_Toggle();` then re-arm receive. **No response report.**
  - **0x81 — Get pushbutton state.** Reply: byte 0 = 0x81 (command echo), byte 1 = 0x00 if pressed, 0x01 if NOT pressed (active-low semantics leak into the protocol — do not copy), then `USB_DEVICE_HID_ReportSend(..., 64)`.
  - Unknown command: silently re-arm, no reply.
- All transfers full 64-byte reports.
- VID/PID: **0x04D8 / 0x003F**.
- PC side: `GenericHIDSimpleDemo.exe` (.NET WinForms, MLA/AN1144 lineage): SetupDi enumeration + `HidD_GetAttributes`, plain `WriteFile`/`ReadFile` with **65-byte buffers** — byte 0 = report ID 0. (GenericHIDSimpleDemo internals from-memory, standard Windows HID rule.)

Sources: https://github.com/Microchip-MPLAB-Harmony/usb_apps_device · https://microchip-mplab-harmony.github.io/usb_apps_device/apps/hid_basic/readme.html

## 2. Report descriptor for a vendor-defined 64-byte IN/OUT device

Confirmed actual bytes from `apps/hid_basic/firmware/src/config/pic32mx470_curiosity/usb_device_init_data.c` (classic 28-byte Microchip vendor descriptor, unchanged since MLA days):

```c
0x06, 0x00, 0xFF,   // Usage Page = 0xFF00 (Vendor Defined Page 1)
0x09, 0x01,         // Usage (Vendor Usage 1)
0xA1, 0x01,         // Collection (Application)
0x19, 0x01,         //   Usage Minimum (1)
0x29, 0x40,         //   Usage Maximum (64)
0x15, 0x01,         //   Logical Minimum (1)
0x25, 0x40,         //   Logical Maximum (64)
0x75, 0x08,         //   Report Size (8 bits)
0x95, 0x40,         //   Report Count (64 fields)
0x81, 0x00,         //   Input (Data, Array, Abs)   -> 64-byte IN report
0x19, 0x01,         //   Usage Minimum (1)
0x29, 0x40,         //   Usage Maximum (64)
0x91, 0x00,         //   Output (Data, Array, Abs)  -> 64-byte OUT report
0xC0                // End Collection
```

- **No report IDs** — one implicit report per direction, exactly 64 bytes. Windows still requires the leading 0x00 report-ID byte in Write/Read buffers.
- Interface class 0x03, subclass none, protocol none. Endpoints: **EP1 IN 0x81 and EP1 OUT 0x01, interrupt, wMaxPacketSize 64, bInterval 1** (confirmed from the same init file).
- Host-side filtering: filter primarily on VID/PID, optionally verify UsagePage == 0xFF00 && Usage == 0x01. With WinRT you must supply usagePage/usageId in the selector: 0xFF00/0x01. Pick your own PID rather than shipping 0x04D8/0x003F.
- Pedantic note (unconfirmed impact): Logical Min 1 with array items is descriptor-lint questionable, but this exact descriptor has parsed everywhere for ~20 years. Copy verbatim; keep canonical (see https://github.com/Microchip-MPLAB-Harmony/usb/issues/7 for Windows enumeration pitfalls with modified vendor HID descriptors).

## 3. Protocol design recommendations

**Pattern: command/response with device-initiated event reports layered on top.** (What hid_basic, MCP2221, MCP2210, CMSIS-DAP, DFU-over-HID all do.)

- Button state — do both: poll via GET_INPUTS AND stream on-change. Interrupt IN with bInterval=1 means an unsolicited "input changed" report costs nothing when idle (NAK) and gives ~1–2 ms button latency. Put a distinguishing command/event code in byte 0 so responses and events can't be confused.
- Latency: full-speed interrupt, bInterval=1 → 1 ms frames. Command→response round trip typically 2–4 ms through the Windows HID stack. Debounce buttons in firmware.

Suggested framing:

```
OUT (host→device), 64 bytes:  [cmd][seq][payload ...62]
IN  (device→host), 64 bytes:  [cmd][seq][status][payload ...61]   status: 0x00 = OK
Unsolicited event:            [0xE0][counter][payload...]         (cmd range 0xE0+ reserved for events)
```

| cmd | meaning | payload out | payload in |
|---|---|---|---|
| 0x01 | GET_INFO / firmware version | – | proto ver, fw major.minor, board ID, pin count |
| 0x10 | SET_PIN | pin ID, value (0/1/toggle=2) | echoed pin, resulting value |
| 0x11 | SET_PINS (bulk) | bitmask + alter-mask | – |
| 0x12 | CONFIG_PIN | pin ID, direction (0=out,1=in), pull (none/up/down) | status |
| 0x20 | GET_INPUTS | – | 32-bit port bitmask(s) — all buttons in one report |
| 0xE0 | EVENT_INPUT_CHANGED (device-initiated) | – | same layout as GET_INPUTS response |

Design notes:
- Every command gets a response, even SET (status byte). hid_basic's silent 0x80 makes a dead device undetectable — don't copy.
- Echo `cmd` and `seq` in the response. One-byte seq, host increments per command; lets the host discard stale replies and makes async C# (pending-request dictionary keyed on seq) trivial. MCP2221's biggest wart is exactly the absence of this.
- Return the whole input state as a bitmask every time; never one-pin-per-transaction for reads.
- Reserve cmd 0x00 and 0xFF as invalid (all-zero and all-0xFF buffers self-identify as garbage).
- De-facto convention across Microchip / CMSIS-DAP / MCP2210/MCP2221: `[cmd][args...]` → `[cmd][status][data...]`. Adding `seq` is a strict improvement.

## 4. HID vs CDC vs WinUSB — honest tradeoff

| | HID (vendor page) | CDC-ACM (virtual COM) | WinUSB (vendor bulk) |
|---|---|---|---|
| Windows driver | Inbox, zero INF | Inbox (`usbser`) since Win10 | Inbox via MS OS 2.0 descriptors, or INF |
| .NET host code | P/Invoke or WinRT (no BCL HID API) | `System.IO.Ports.SerialPort` — zero deps | Needs a lib or P/Invoke |
| Hotplug | Free: DeviceWatcher / WM_DEVICECHANGE | COM port number roulette; WMI/registry VID/PID matching — clunky | Free via interface GUID |
| Framing | Free: fixed 64-byte reports | Must invent framing over a byte stream + partial reads | Bulk stream-ish |
| Device identity | VID/PID + usage page, robust | Port could be any serial device | VID/PID, robust |
| Throughput | 64 KB/s each way (FS) | up to ~1 MB/s FS bulk | same |
| Failure modes | Very stable, shared opens | Port busy/stuck, crash leaves port locked | Stable |
| Firmware (Harmony) | `hid_basic` template | `cdc_com_port_single` template | More setup (MS OS descriptors) |

Honest assessment: CDC is genuinely simpler on the host, but its two real costs hit exactly this use case: (a) finding WHICH COM port is the board, (b) inventing framing + resync. HID gives identity, hotplug, and framing for free; with WinRT/P-Invoke the "no third-party" constraint is still satisfied. WinUSB is overkill (its payoff is throughput not needed here).

## 5. Throughput / latency — confirmed

Full-speed interrupt, bInterval=1: max one 64-byte transaction per 1 ms frame per direction ⇒ ~64 KB/s each way (Microchip's readme states the same). Round trip low single-digit ms. More than sufficient for pin control.

## 6. MCP2221 as the "GPIO over HID" template

MCP2221/MCP2221A (Microchip HID USB↔I2C/UART/GPIO bridge, VID 0x04D8 PID 0x00DD); protocol documented in the datasheet (ch. 3) and implemented in mainline Linux `drivers/hid/hid-mcp2221.c` (verified):

- All commands 64-byte OUT, responses 64-byte IN, **byte 0 = command echo, byte 1 = status (0x00 = success)**.
- **0x50 GPIO SET** — per pin (GP0..GP3) a 4-byte group: `[change_value flag][value][change_direction flag][direction]`. Alter-flags mean one command touches any subset of pins atomically. Direction: 0=output, 1=input.
- **0x51 GPIO GET** — response carries per pin `[value][direction]`; special values 0xEE/0xEF mean "pin not in GPIO mode" — errors defined into the data format.
- **0x60/0x61 SET/GET SRAM settings** — pin function config packed as bitfields, guarded by "bit 7 = actually alter" so zeroed bytes are inert.
- Lessons to copy: cmd echo + status byte; alter flags; whole-bank snapshot in every GET; zero-filled buffer is a no-op. Lesson to fix: no sequence number → Linux driver serializes all traffic behind a mutex with 4 s timeout.

Sources: https://github.com/torvalds/linux/blob/master/drivers/hid/hid-mcp2221.c · http://ww1.microchip.com/downloads/en/DeviceDoc/20005565B.pdf · https://microchip-mplab-harmony.github.io/usb/00240.html

**Unconfirmed / flagged:** GenericHIDSimpleDemo internals not re-verified against source; the Logical-Min-1 descriptor nit is theoretical; MCP2210 format asserted by analogy.
