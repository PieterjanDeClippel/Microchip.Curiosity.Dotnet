# Curiosity PIC32MX470 (DM320103) — header pin mappings

*Agent research, 2026-08-20. Sources: user's guide DS70005283B Tables 2-3/2-4/2-6 + Appendix A schematics (https://ww1.microchip.com/downloads/en/DeviceDoc/70005283B.pdf), cross-checked against hpaluch/PIC32MX470-Curiosity. All mikroBUS signals pass through 0R series resistors (R37–R63).*

Protocol pin ids (firmware v0.4): header pins are ids **16..43** in the order listed below.

## J17 expansion header ("PIC32 I/Os HDR", 1x9, 2.54 mm) — ids 16..19

| J17 pin | Net | Pin id |
|---|---|---|
| 1 | +3.3V | — |
| 2 | +5V | — |
| 3 | **RB13** (AN13; JTAG TDI — usable because JTAGEN=OFF) | 16 |
| 4 | **RE2** | 17 |
| 5 | **RE1** | 18 |
| 6 | **RE0** | 19 |
| 7–9 | GND | — |

Ordering derived from schematic geometry only (no text table in the guide) — signals confirmed, pin *order* UNCONFIRMED by a second source. Verify with a multimeter before trusting pin numbers 3–6 positionally.

## mikroBUS A (J5) — I2C1/SPI1/UART1/OC1/INT1 — ids 20..31

| Signal | PIC32 | Analog | Pin id |
|---|---|---|---|
| AN | RB4 | AN4 | 20 |
| RST | RE3 | – | 21 |
| CS | RD4 | – | 22 |
| SCK | RD2 | – | 23 |
| MISO | RD3 | – | 24 |
| MOSI | RD5 | – | 25 |
| SDA | RD9 | – | 26 |
| SCL | RD10 | – | 27 |
| TX | RF0 | – | 28 |
| RX | RF1 | – | 29 |
| INT | RD1 | – | 30 |
| PWM | RB14 | AN14 | 31 |

## mikroBUS B (J10) — I2C2/SPI2/UART2/OC2/INT0 — ids 32..43

| Signal | PIC32 | Analog | Pin id |
|---|---|---|---|
| AN | RB11 | AN11 | 32 |
| RST | RB15 | AN15 | 33 |
| CS | RG9 | AN19 | 34 |
| SCK | RG6 | AN16 | 35 |
| MISO | RG7 | AN17 | 36 |
| MOSI | RG8 | AN18 | 37 |
| SDA | RF4 | – | 38 |
| SCL | RF5 | – | 39 |
| TX | RE5 | – | 40 |
| RX | RB9 | AN9 | 41 |
| INT | RD0 | – | 42 |
| PWM | RD8 | – | 43 |

## Conflicts / notes

- I2C1 (RD9/RD10) and I2C2 (RF4/RF5) carry on-board 1.8 kΩ pull-ups to 3.3 V (R76–R79) — those four pins always read high when floating.
- mikroBUS A shares SPI1/UART1 with the (unpopulated) BM64 Bluetooth footprint; mikroBUS B shares its buses with the X32 audio headers J14/J15 — conflicts only if those are populated/used.
- On-board LEDs (RE4/RE6/RE7, RB10/RB3/RB2) and S1 (RD6) do not appear on any header.
- PKOB debug uses PGEC2/PGED2 = RB6/RB7 (not on headers). RB3=PGED3/RB2=PGEC3 make ICSP port 3 unusable — irrelevant, PKOB uses port 2.
- JTAG (TMS=RB10, TDO=RB11, TCK=RB12, TDI=RB13) is disabled via `JTAGEN=OFF` config bit — required for RGB red, mikroBUS B AN, and J17 pin 3.
