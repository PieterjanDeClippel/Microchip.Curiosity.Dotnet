using System.Collections.Concurrent;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Devices.Enumeration;
using Windows.Devices.HumanInterfaceDevice;
using Windows.Storage;

namespace Curiosity.Hid;

public enum CuriosityPin : byte
{
    Led1 = 0,
    Led2 = 1,
    Led3 = 2,
    RgbRed = 3,
    RgbGreen = 4,
    RgbBlue = 5,

    // Expansion header J17, pins 3..6 (pins 1/2 are +3.3V/+5V, 7..9 GND)
    J17Rb13 = 16,
    J17Re2 = 17,
    J17Re1 = 18,
    J17Re0 = 19,

    // mikroBUS socket A (J5)
    MikroAAn = 20, MikroARst = 21, MikroACs = 22, MikroASck = 23,
    MikroAMiso = 24, MikroAMosi = 25, MikroASda = 26, MikroAScl = 27,
    MikroATx = 28, MikroARx = 29, MikroAInt = 30, MikroAPwm = 31,

    // mikroBUS socket B (J10)
    MikroBAn = 32, MikroBRst = 33, MikroBCs = 34, MikroBSck = 35,
    MikroBMiso = 36, MikroBMosi = 37, MikroBSda = 38, MikroBScl = 39,
    MikroBTx = 40, MikroBRx = 41, MikroBInt = 42, MikroBPwm = 43,
}

public enum PinAction : byte
{
    Off = 0,
    On = 1,
    Toggle = 2,
}

public enum PinMode : byte
{
    Input = 0,
    Output = 1,
    InputPullUp = 2,
    InputPullDown = 3,
}

public sealed record DeviceInfo(
    byte ProtocolVersion, byte FirmwareMajor, byte FirmwareMinor,
    byte BoardId, byte OutputPinCount, byte InputPinCount,
    byte HeaderPinFirst, byte HeaderPinCount);

public sealed class CuriosityProtocolException(byte status, byte command)
    : Exception($"Command 0x{command:X2} failed with status 0x{status:X2}")
{
    public byte Status { get; } = status;
    public byte Command { get; } = command;
}

/// <summary>
/// A Curiosity PIC32MX470 board running the Curiosity HID firmware (protocol v1).
/// Commands are safe to issue concurrently; replies are correlated by sequence number.
/// </summary>
public sealed class CuriosityBoard : IDisposable
{
    const ushort Vid = 0x04D8, Pid = 0x003F;
    const ushort UsagePage = 0xFF00, UsageId = 0x01;

    const byte CmdGetInfo = 0x01;
    const byte CmdSetPin = 0x10;
    const byte CmdSetPins = 0x11;
    const byte CmdConfigPin = 0x12;
    const byte CmdSetPwm = 0x13;
    const byte CmdGetInputs = 0x20;
    const byte CmdReadPin = 0x21;
    const byte CmdEcho = 0x7F;
    const byte EvtBase = 0xE0;
    const byte EvtInputsChanged = 0xE0;

    /// <summary>Raised (on a thread-pool thread) when the debounced input state changes.
    /// The argument is the inputs bitmask; bit 0 = button S1 (set = pressed).</summary>
    public event Action<byte>? InputsChanged;

    readonly HidDevice _device;
    readonly ConcurrentDictionary<byte, TaskCompletionSource<byte[]>> _pending = new();
    int _seq;

    CuriosityBoard(HidDevice device)
    {
        _device = device;
        _device.InputReportReceived += OnInputReport;
    }

    public static string DeviceSelector => HidDevice.GetDeviceSelector(UsagePage, UsageId, Vid, Pid);

    /// <summary>Opens the first connected board, or returns null when none is found or it cannot be opened.</summary>
    public static async Task<CuriosityBoard?> OpenAsync()
    {
        DeviceInformationCollection matches = await DeviceInformation.FindAllAsync(DeviceSelector);
        if (matches.Count == 0) return null;
        HidDevice? device = await HidDevice.FromIdAsync(matches[0].Id, FileAccessMode.ReadWrite);
        return device is null ? null : new CuriosityBoard(device);
    }

    public async Task<DeviceInfo> GetInfoAsync(CancellationToken ct = default)
    {
        byte[] p = await SendCommandAsync(CmdGetInfo, default, ct);
        return new DeviceInfo(p[0], p[1], p[2], p[3], p[4], p[5], p[6], p[7]);
    }

    /// <summary>Configures an expansion-header pin (J17/mikroBUS). Header pins reset
    /// as high-impedance inputs; configure before use. LED pins are fixed outputs
    /// and are rejected by the firmware.</summary>
    public async Task ConfigurePinAsync(CuriosityPin pin, PinMode mode, CancellationToken ct = default)
        => await SendCommandAsync(CmdConfigPin, new[] { (byte)pin, (byte)mode }, ct);

    /// <summary>Reads a pin's current level: header pins read the physical input,
    /// LED pins their logical state (true = lit).</summary>
    public async Task<bool> ReadPinAsync(CuriosityPin pin, CancellationToken ct = default)
    {
        byte[] p = await SendCommandAsync(CmdReadPin, new[] { (byte)pin }, ct);
        return p[1] != 0;
    }

    /// <summary>Sets one pin and returns its resulting state (true = lit).</summary>
    public async Task<bool> SetPinAsync(CuriosityPin pin, PinAction action, CancellationToken ct = default)
    {
        byte[] p = await SendCommandAsync(CmdSetPin, new[] { (byte)pin, (byte)action }, ct);
        return p[1] != 0;
    }

    /// <summary>
    /// Sets several pins in one atomic command. Only pins whose bit is set in
    /// <paramref name="alterMask"/> change. Returns the resulting state of all pins as a bitmask.
    /// </summary>
    public async Task<byte> SetPinsAsync(byte values, byte alterMask, CancellationToken ct = default)
    {
        byte[] p = await SendCommandAsync(CmdSetPins, new[] { values, alterMask }, ct);
        return p[0];
    }

    /// <summary>Sets the brightness (0..255) of one RGB channel
    /// (<see cref="CuriosityPin.RgbRed"/>, <see cref="CuriosityPin.RgbGreen"/> or
    /// <see cref="CuriosityPin.RgbBlue"/>). Digital SetPinAsync on the same pin
    /// maps to duty 255/0, so the two APIs stay coherent.</summary>
    public async Task SetPwmAsync(CuriosityPin pin, byte duty, CancellationToken ct = default)
        => await SendCommandAsync(CmdSetPwm, new[] { (byte)pin, duty }, ct);

    /// <summary>Sets the RGB LED color; each component is a 0..255 brightness.</summary>
    public Task SetColorAsync(byte red, byte green, byte blue, CancellationToken ct = default)
        => Task.WhenAll(
            SetPwmAsync(CuriosityPin.RgbRed, red, ct),
            SetPwmAsync(CuriosityPin.RgbGreen, green, ct),
            SetPwmAsync(CuriosityPin.RgbBlue, blue, ct));

    /// <summary>Reads all inputs; bit 0 = button S1 (set = pressed).</summary>
    public async Task<byte> GetInputsAsync(CancellationToken ct = default)
    {
        byte[] p = await SendCommandAsync(CmdGetInputs, default, ct);
        return p[0];
    }

    public async Task<bool> IsButtonPressedAsync(CancellationToken ct = default)
        => (await GetInputsAsync(ct) & 0x01) != 0;

    /// <summary>Round-trips up to 61 bytes through the firmware, returned verbatim.</summary>
    public async Task<byte[]> EchoAsync(ReadOnlyMemory<byte> payload, CancellationToken ct = default)
    {
        if (payload.Length > 61) throw new ArgumentException("Echo payload is at most 61 bytes.", nameof(payload));
        byte[] reply = await SendCommandAsync(CmdEcho, payload, ct);
        return reply[..payload.Length];
    }

    /// <summary>Sends [cmd][seq][payload], awaits the matching [cmd][seq][status][payload] reply,
    /// and returns the reply payload. Throws CuriosityProtocolException on a non-zero status,
    /// TimeoutException when no reply arrives within one second.</summary>
    async Task<byte[]> SendCommandAsync(byte cmd, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        byte seq = (byte)Interlocked.Increment(ref _seq);
        var tcs = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_pending.TryAdd(seq, tcs))
            throw new InvalidOperationException($"Sequence number 0x{seq:X2} already in flight.");

        try
        {
            HidOutputReport report = _device.CreateOutputReport();
            var buf = new byte[report.Data.Length];        // [0] = report ID (0)
            buf[1] = cmd;
            buf[2] = seq;
            payload.Span.CopyTo(buf.AsSpan(3));
            report.Data = buf.AsBuffer();
            await _device.SendOutputReportAsync(report).AsTask(ct);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(1));
            byte[] reply = await tcs.Task.WaitAsync(timeout.Token);

            // reply = [cmd][seq][status][payload...] (report ID already stripped)
            if (reply[0] != cmd)
                throw new CuriosityProtocolException(0xFF, cmd);
            if (reply[2] != 0)
                throw new CuriosityProtocolException(reply[2], cmd);
            return reply[3..];
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"No reply to command 0x{cmd:X2} (seq 0x{seq:X2}) within 1 s.");
        }
        finally
        {
            _pending.TryRemove(seq, out _);
        }
    }

    void OnInputReport(HidDevice sender, HidInputReportReceivedEventArgs e)
    {
        byte[] data = e.Report.Data.ToArray();             // [0] = report ID
        if (data.Length < 5) return;

        if (data[1] >= EvtBase)
        {
            if (data[1] == EvtInputsChanged)
                InputsChanged?.Invoke(data[4]);            // [cmd][ctr][status][inputs]
            return;
        }

        byte seq = data[2];
        if (_pending.TryGetValue(seq, out var tcs))
            tcs.TrySetResult(data[1..]);                   // strip report ID
    }

    public void Dispose()
    {
        _device.InputReportReceived -= OnInputReport;
        _device.Dispose();
        foreach (var tcs in _pending.Values)
            tcs.TrySetCanceled();
    }
}
