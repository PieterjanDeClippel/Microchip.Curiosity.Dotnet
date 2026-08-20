// Spike H1: talk to the stock Harmony hid_basic firmware on the Curiosity PIC32MX470
// using only Windows SDK projections (no NuGet packages).
//
// hid_basic protocol (64-byte reports, no report IDs):
//   OUT [0x80, ...] -> toggles LED1, no reply
//   OUT [0x81, ...] -> reply IN [0x81, switch] where switch: 0x00 = S1 pressed, 0x01 = not pressed

using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Devices.Enumeration;
using Windows.Devices.HumanInterfaceDevice;

const ushort Vid = 0x04D8, Pid = 0x003F;
const ushort UsagePage = 0xFF00, UsageId = 0x01;

string selector = HidDevice.GetDeviceSelector(UsagePage, UsageId, Vid, Pid);
DeviceInformationCollection matches = await DeviceInformation.FindAllAsync(selector);
Console.WriteLine($"Matching devices: {matches.Count}");
if (matches.Count == 0)
{
    Console.WriteLine("FAIL: device not found. Is the J12 cable connected and hid_basic flashed?");
    return 1;
}

HidDevice? device = await HidDevice.FromIdAsync(matches[0].Id, Windows.Storage.FileAccessMode.ReadWrite);
if (device is null)
{
    Console.WriteLine("FAIL: FromIdAsync returned null (device in use or access denied).");
    return 2;
}

Console.WriteLine($"Opened: VID={device.VendorId:X4} PID={device.ProductId:X4} " +
                  $"UsagePage={device.UsagePage:X4} Usage={device.UsageId:X2} Version={device.Version}");

var reports = new System.Threading.Channels.UnboundedChannelOptions { SingleReader = true };
var inbox = System.Threading.Channels.Channel.CreateUnbounded<byte[]>(reports);
device.InputReportReceived += (s, e) => inbox.Writer.TryWrite(e.Report.Data.ToArray());

async Task SendAsync(byte cmd)
{
    HidOutputReport report = device.CreateOutputReport();
    var buf = new byte[report.Data.Length];   // [0] = report ID (0), [1..] = payload
    buf[1] = cmd;
    report.Data = buf.AsBuffer();
    await device.SendOutputReportAsync(report);
}

async Task<byte[]?> ReceiveAsync(TimeSpan timeout)
{
    using var cts = new CancellationTokenSource(timeout);
    try { return await inbox.Reader.ReadAsync(cts.Token); }
    catch (OperationCanceledException) { return null; }
}

// 0. Spike F2: echo test — custom firmware command 0x82 must return our payload verbatim.
{
    HidOutputReport report = device.CreateOutputReport();
    var buf = new byte[report.Data.Length];
    buf[1] = 0x82;
    for (int i = 2; i < buf.Length; i++) buf[i] = (byte)(i * 7);   // recognizable pattern
    report.Data = buf.AsBuffer();
    await device.SendOutputReportAsync(report);

    byte[]? echo = await ReceiveAsync(TimeSpan.FromMilliseconds(500));
    if (echo is null) { Console.WriteLine("F2 FAIL: no echo reply"); return 4; }
    bool ok = echo[1] == 0x82;
    for (int i = 2; ok && i < 65; i++) ok = echo[i] == (byte)(i * 7);
    Console.WriteLine(ok
        ? "F2 PASS: 0x82 echoed 62-byte payload verbatim."
        : $"F2 FAIL: mismatch (reply starts {echo[1]:X2} {echo[2]:X2} {echo[3]:X2})");
    if (!ok) return 5;
}

// 1. Toggle LED1 three times, visibly.
for (int i = 1; i <= 3; i++)
{
    await SendAsync(0x80);
    Console.WriteLine($"Sent LED toggle #{i}");
    await Task.Delay(600);
}

// 2. Poll button S1 for 8 seconds.
Console.WriteLine("Polling button S1 for 8 seconds — press it on the board!");
bool? lastPressed = null;
var end = DateTime.UtcNow + TimeSpan.FromSeconds(8);
while (DateTime.UtcNow < end)
{
    await SendAsync(0x81);
    byte[]? reply = await ReceiveAsync(TimeSpan.FromMilliseconds(500));
    if (reply is null) { Console.WriteLine("FAIL: no reply to 0x81 within 500 ms"); return 3; }
    // reply[0] = report ID (0), reply[1] = echoed cmd 0x81, reply[2] = switch state
    bool pressed = reply[2] == 0x00;
    if (pressed != lastPressed)
    {
        Console.WriteLine($"S1: {(pressed ? "PRESSED" : "released")}   (raw: {reply[1]:X2} {reply[2]:X2}, report len {reply.Length})");
        lastPressed = pressed;
    }
    await Task.Delay(50);
}

Console.WriteLine("PASS: LED toggles sent, button polling round-trips working.");
return 0;
