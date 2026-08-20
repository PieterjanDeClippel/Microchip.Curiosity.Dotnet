# Research: PIC32MX470 Curiosity (DM320103) — board, toolchain, USB HID firmware

*Agent research report, 2026-08-20.*

## 1. The board and its USB topology

- **MCU**: PIC32MX470F512H, soldered on-board at position U9 (64-pin TQFP, MIPS M4K, up to 120 MHz, 512 KB flash / 128 KB RAM, full-speed USB OTG module). Confirmed in the official user's guide DS70005283B (https://ww1.microchip.com/downloads/en/DeviceDoc/70005283B.pdf).
- **Two separate USB connectors** (user's guide, board layout list and section 2.1.4):
  - **J3 — Debug USB, mini-B**: goes to the on-board PKOB debugger MCU (PIC24FJ256GB106), used for programming/debugging and can power the board.
  - **J12 — Target USB, micro-AB**: wired directly to the PIC32MX470F512H's integrated full-speed USB module. "The PIC32MX470F512H microcontroller has an integrated full-speed USB module that enables the user to implement the USB functionality through the micro-AB USB connector (J12)." The target acts as a USB device on J12, fully independent of the debug USB. Host mode also possible (jumper J13 drives VBUS).
- **Power options** (user's guide Table 2-1, jumper **J8** selects the source):
  - Debug USB J3 (mini-B) — J8 position 4-3
  - Target USB J12 (micro-AB) — J8 position 1-3
  - External +5 V header J7 — J8 position 5-3
  - 3.3 V from an MCP1727 regulator. When powered via J3, the PKOB must enumerate with the host PC before it enables the main board supply (MIC2005A high-side switch). For a pure USB-device use case the board can run from J12 alone (J8 = 1-3).
- Other hardware: 2 mikroBUS sockets (J5, J10), GPIO expansion header J17, ICSP header J16 for an external debugger (remove jumper J2 to hand over PGEC/PGED).

## 2. User I/O pin mappings (user's guide Tables 2-3/2-4, cross-checked against hpaluch/PIC32MX470-Curiosity)

| Item | Pin | Notes |
|---|---|---|
| LED1 (red) | RE4 | active high |
| LED2 (yellow) | RE6 | active high |
| LED3 (green) | RE7 | active high |
| LED4 RGB — red | RB10 | active low; remappable pins with Output Compare so PWM color/brightness possible |
| LED4 RGB — green | RB3 | active low |
| LED4 RGB — blue | RB2 | active low |
| S1 user button | RD6 | reads low when pressed |
| MCLR reset button | MCLR | not user GPIO |

3 discrete LEDs + 1 RGB LED and 1 user button (plus reset). Active levels are from the hpaluch repo (**UNCONFIRMED against the schematic page itself**, but consistent with the Harmony BSP and demo behavior).

## 3. Toolchain (Windows, 2025/2026) — all free

- **MPLAB X IDE** — free; latest stable reported as v6.30 (Jan 2026); installer ~700+ MB, several GB installed. https://www.microchip.com/en-us/tools-resources/develop/mplab-x-ide
- **MPLAB XC32** — free; since **XC32 v6.00 all optimization levels are free, no license key** (previously -O2/-Os/-O3 were PRO-only). https://www.microchip.com/en-us/tools-resources/develop/mplab-xc-compilers/xc32
- **MCC (MPLAB Code Configurator) with Harmony content** — free plugin installed from inside MPLAB X (Tools > Plugins). MCC's Content Manager pulls the needed repos (`csp`, `core`, `usb`, `dev_packs`, `bsp`, …) from GitHub — a further couple of GB, slow first download. https://developerhelp.microchip.com/xwiki/bin/view/software-tools/harmony/archive/mcc-overview/
- **PKOB** is recognized by MPLAB X directly as "Starter Kits (PKOB)" — no PICkit/ICD hardware needed. Gotchas: on first connect MPLAB X may update the PKOB firmware; the old standalone "MPLAB Harmony Configurator (MHC)" is deprecated — use MCC with Harmony content. Getting-started module for this board: https://developerhelp.microchip.com/xwiki/bin/view/software-tools/harmony/pic32mx470-getting-started-training-module/

## 4. Harmony v3 USB HID stack and the canonical demo — CONFIRMED

- Harmony 3 provides a full USB device stack with HID function driver supporting PIC32MX (FS driver `drv_usbfs`): https://github.com/Microchip-MPLAB-Harmony/usb
- Demo apps live in **https://github.com/Microchip-MPLAB-Harmony/usb_apps_device**, and a **pic32mx470_curiosity configuration exists** (verified via GitHub code search):
  - MPLAB X project: `apps/hid_basic/firmware/pic32mx470_curiosity.X` (with `hid_basic_pic32mx470_curiosity.mc3` MCC file)
  - Generated config: `apps/hid_basic/firmware/src/config/pic32mx470_curiosity/`
- **What hid_basic does** (readme: https://microchip-mplab-harmony.github.io/usb_apps_device/apps/hid_basic/readme.html, verified against `src/app.c` on master): custom (vendor-defined usage page) HID device, 64-byte interrupt IN/OUT reports. Command protocol in `app.c`: byte 0 = **0x80 → toggle LED**, **0x81 → reply with 64-byte report, byte 0 = 0x81, byte 1 = switch S1 state**. LED1 also signals "USB configured". Board is used via J12 with no special jumpers (beyond J8 power select). Host side: Microchip's `GenericHIDSimpleDemo.exe` (.NET) — but any HID API works; Windows HID writes are 65 bytes (report-ID 0 prefix + 64 data). This demo is the exact template — extend the command switch in `app.c`.
- Other useful configs for this board in the same repo: `cdc_com_port_single`, `hid_msd_basic`, `hid_keyboard`.

## 5. Clocking / USB requirements — board is ready as-is

- 20 MHz crystal (X2) on OSC1/OSC2, specifically because "The USB module requires ±0.25% or 2500 ppm clock accuracy. Therefore, an external crystal is required" (user's guide §2.1.7). 32 kHz secondary oscillator footprint (Y3) not populated.
- Verified config bits from the hid_basic pic32mx470_curiosity project (`initialization.c`):
  ```
  FNOSC=PRIPLL, POSCMOD=HS, FPLLIDIV=DIV_5, FPLLMUL=MUL_24, FPLLODIV=DIV_1  → SYSCLK = 20/5*24 = 96 MHz
  FPBDIV=DIV_2 → PBCLK 48 MHz
  UPLLEN=ON, UPLLIDIV=DIV_5 → 20 MHz/5 = 4 MHz into the fixed 96 MHz USB PLL → 48 MHz USB clock
  FUSBIDIO=ON, FVBUSONIO=ON
  ```
- Gotchas: VBUS on J12 feeds the PIC32's VBUS sense; J13 is only for **host** mode — leave off for device mode. If powering from J3 while testing device mode on J12, remember J8 selects which VBUS powers the board.

## 6. VID/PID and licensing

- Harmony HID demos use **VID 0x04D8 (Microchip), PID 0x003F**.
- Microchip runs a **free VID sub-licensing program** (https://www.microchip.com/usblicensing/): a unique PID under VID 0x04D8 at no cost for products on Microchip silicon. For a personal/hobby device using the demo VID/PID is practically consequence-free (only risk: colliding with another 04D8:003F device on the same PC); Microchip asks the demo PID be changed before "manufacturing and marketing" a product.

## 7. Community projects

- **hpaluch/PIC32MX470-Curiosity** — most detailed community writeup for this board (pin maps, MPLAB X 6.x + XC32 4.x + MCC Harmony workflow, gotchas); focus is the audio codec, not HID.
- No prominent community project doing exactly "HID GPIO control on the PIC32MX470 Curiosity" was found (UNCONFIRMED that one exists). The ecosystem treats Microchip's own `hid_basic` as the canonical starting point. Generic hidapi/PyUSB host examples for 04D8:003F devices are abundant.
