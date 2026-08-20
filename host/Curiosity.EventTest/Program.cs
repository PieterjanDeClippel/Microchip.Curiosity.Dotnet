// M4 verification: unsolicited input-change events + a SET_PIN mirror.
// Also polls GET_INPUTS in parallel so a dead event path is distinguishable
// from "nobody pressed the button".

using Curiosity.Hid;

using CuriosityBoard? board = await CuriosityBoard.OpenAsync();
if (board is null) { Console.WriteLine("FAIL: no board."); return 1; }

DeviceInfo info = await board.GetInfoAsync();
Console.WriteLine($"Firmware {info.FirmwareMajor}.{info.FirmwareMinor} (need 0.2+ for events)");
if (info is not { FirmwareMajor: 0, FirmwareMinor: >= 2 }) { Console.WriteLine("FAIL: old firmware."); return 2; }

int events = 0, polledPresses = 0;
var start = DateTime.UtcNow;

board.InputsChanged += inputs =>
{
    bool pressed = (inputs & 1) != 0;
    Interlocked.Increment(ref events);
    Console.WriteLine($"[{(DateTime.UtcNow - start).TotalSeconds,6:F2}s] EVENT  S1 {(pressed ? "PRESSED" : "released")}");
    _ = board.SetPinAsync(CuriosityPin.Led3, pressed ? PinAction.On : PinAction.Off);
};

Console.WriteLine("Press S1 a few times within 30 seconds — LED3 should mirror it live...");

bool lastPolled = false;
var end = DateTime.UtcNow + TimeSpan.FromSeconds(30);
while (DateTime.UtcNow < end)
{
    bool pressed = await board.IsButtonPressedAsync();
    if (pressed && !lastPolled)
    {
        polledPresses++;
        Console.WriteLine($"[{(DateTime.UtcNow - start).TotalSeconds,6:F2}s] POLL   S1 PRESSED");
    }
    lastPolled = pressed;
    await Task.Delay(50);
}

Console.WriteLine($"Result: {events} event(s), {polledPresses} polled press(es).");
if (events > 0) { Console.WriteLine("PASS: event path works."); return 0; }
if (polledPresses > 0) { Console.WriteLine("FAIL: presses seen by polling but no events — firmware event path broken."); return 3; }
Console.WriteLine("INCONCLUSIVE: S1 was never pressed during the window.");
return 4;
