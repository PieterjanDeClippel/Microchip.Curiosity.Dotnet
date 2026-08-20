// Exercises every protocol v1 command against a connected board.

using Curiosity.Hid;

using CuriosityBoard? board = await CuriosityBoard.OpenAsync();
if (board is null)
{
    Console.WriteLine("FAIL: no board found (or it could not be opened).");
    return 1;
}

int failures = 0;
void Check(string name, bool ok)
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}");
    if (!ok) failures++;
}

// GET_INFO
DeviceInfo info = await board.GetInfoAsync();
Console.WriteLine($"Info: proto v{info.ProtocolVersion}, fw {info.FirmwareMajor}.{info.FirmwareMinor}, " +
                  $"board 0x{info.BoardId:X2}, {info.OutputPinCount} outputs, {info.InputPinCount} inputs");
Check("GET_INFO", info is { ProtocolVersion: 1, OutputPinCount: 6, InputPinCount: 1 });

// ECHO with a full 61-byte pattern
var pattern = Enumerable.Range(0, 61).Select(i => (byte)(i * 5 + 1)).ToArray();
byte[] echoed = await board.EchoAsync(pattern);
Check("ECHO 61 bytes", echoed.AsSpan().SequenceEqual(pattern));

// SET_PIN on/off/toggle on every output, verifying the reported resulting state
bool setPinOk = true;
foreach (CuriosityPin pin in Enum.GetValues<CuriosityPin>())
{
    setPinOk &= await board.SetPinAsync(pin, PinAction.On) == true;
    await Task.Delay(120);
    setPinOk &= await board.SetPinAsync(pin, PinAction.Off) == false;
    setPinOk &= await board.SetPinAsync(pin, PinAction.Toggle) == true;   // off -> on
    setPinOk &= await board.SetPinAsync(pin, PinAction.Toggle) == false;  // on -> off
}
Check("SET_PIN on/off/toggle x6 pins", setPinOk);

// SET_PINS: all six on, then alter-mask only the RGB (bits 3..5) off
byte all = await board.SetPinsAsync(0b0011_1111, 0b0011_1111);
bool bulkOn = all == 0b0011_1111;
await Task.Delay(400);
byte after = await board.SetPinsAsync(0b0000_0000, 0b0011_1000);
bool rgbOff = after == 0b0000_0111;   // LEDs 1-3 untouched, RGB off
await Task.Delay(400);
byte cleared = await board.SetPinsAsync(0b0000_0000, 0b0011_1111);
Check("SET_PINS bulk + alter-mask", bulkOn && rgbOff && cleared == 0);

// GET_INPUTS
byte inputs = await board.GetInputsAsync();
Console.WriteLine($"Inputs bitmask: 0b{Convert.ToString(inputs, 2).PadLeft(8, '0')} (S1 {((inputs & 1) != 0 ? "pressed" : "released")})");
Check("GET_INPUTS", inputs is 0 or 1);

// Error path: unknown command must yield status 0x01
try
{
    await board.EchoAsync(new byte[62]);
    Check("oversize echo rejected client-side", false);
}
catch (ArgumentException) { Check("oversize echo rejected client-side", true); }

// Latency measurement: 100 GET_INPUTS round trips
var sw = System.Diagnostics.Stopwatch.StartNew();
for (int i = 0; i < 100; i++) await board.GetInputsAsync();
sw.Stop();
Console.WriteLine($"Latency: {sw.Elapsed.TotalMilliseconds / 100:F2} ms per command round trip");

// SET_PWM (fw 0.3+): fade red up and down, then a color mix — visible on the board
if (info.FirmwareMinor >= 3)
{
    bool pwmOk = true;
    try
    {
        for (int d = 0; d <= 255; d += 5) await board.SetPwmAsync(CuriosityPin.RgbRed, (byte)d);
        for (int d = 255; d >= 0; d -= 5) await board.SetPwmAsync(CuriosityPin.RgbRed, (byte)d);
        await board.SetColorAsync(255, 64, 0);   // orange
        await Task.Delay(400);
        // digital Off must win over a PWM duty (coherence check)
        pwmOk &= await board.SetPinAsync(CuriosityPin.RgbRed, PinAction.Off) == false;
        await board.SetColorAsync(0, 0, 0);
        try { await board.SetPwmAsync(CuriosityPin.Led1, 100); pwmOk = false; }   // non-RGB pin must be rejected
        catch (CuriosityProtocolException ex) when (ex.Status == 0x02) { }
    }
    catch { pwmOk = false; }
    Check("SET_PWM fade + coherence + arg validation", pwmOk);
}

// Header GPIO (fw 0.4+): self-verifying via PORT read-back on J17 pin 3 (RB13).
// Output high/low must read back; a floating input must follow its pull resistor.
if (info.FirmwareMinor >= 4)
{
    Console.WriteLine($"Header pins: first id {info.HeaderPinFirst}, count {info.HeaderPinCount}");
    var pin = CuriosityPin.J17Rb13;
    bool gpioOk = true;
    try
    {
        await board.ConfigurePinAsync(pin, PinMode.Output);
        await board.SetPinAsync(pin, PinAction.On);
        gpioOk &= await board.ReadPinAsync(pin) == true;
        await board.SetPinAsync(pin, PinAction.Off);
        gpioOk &= await board.ReadPinAsync(pin) == false;
        await board.ConfigurePinAsync(pin, PinMode.InputPullUp);
        gpioOk &= await board.ReadPinAsync(pin) == true;
        await board.ConfigurePinAsync(pin, PinMode.InputPullDown);
        gpioOk &= await board.ReadPinAsync(pin) == false;
        await board.ConfigurePinAsync(pin, PinMode.Input);   // leave high-Z
        try { await board.ConfigurePinAsync(CuriosityPin.Led1, PinMode.Input); gpioOk = false; }
        catch (CuriosityProtocolException ex) when (ex.Status == 0x02) { }
    }
    catch { gpioOk = false; }
    Check("CONFIG_PIN/READ_PIN drive + pull read-back (J17 RB13)", gpioOk);
}

// Finale: brief RGB color cycle so success is visible on the board
foreach (var pin in new[] { CuriosityPin.RgbRed, CuriosityPin.RgbGreen, CuriosityPin.RgbBlue })
{
    await board.SetPinAsync(pin, PinAction.On);
    await Task.Delay(250);
    await board.SetPinAsync(pin, PinAction.Off);
}

Console.WriteLine(failures == 0 ? "ALL PASS" : $"{failures} FAILURE(S)");
return failures;
