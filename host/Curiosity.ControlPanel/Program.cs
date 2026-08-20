using Curiosity.Hid;

namespace Curiosity.ControlPanel;

static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}

sealed class MainForm : Form
{
    static readonly (CuriosityPin Pin, string Label, Color Color)[] DigitalPins =
    [
        (CuriosityPin.Led1, "LED1 (red)", Color.IndianRed),
        (CuriosityPin.Led2, "LED2 (yellow)", Color.Goldenrod),
        (CuriosityPin.Led3, "LED3 (green)", Color.SeaGreen),
    ];

    static readonly (CuriosityPin Pin, string Label, Color Color)[] RgbChannels =
    [
        (CuriosityPin.RgbRed, "R", Color.Red),
        (CuriosityPin.RgbGreen, "G", Color.Green),
        (CuriosityPin.RgbBlue, "B", Color.DodgerBlue),
    ];

    readonly CuriosityBoardWatcher _watcher = new();
    readonly Label _status;
    readonly Label _button;
    readonly CheckBox[] _toggles;
    readonly TrackBar[] _sliders;
    readonly Panel _swatch;
    readonly Button _allOff;
    ComboBox _headerPin = null!;
    ComboBox _headerMode = null!;
    CheckBox _headerHigh = null!;
    Button _headerRead = null!;
    Label _headerValue = null!;
    CuriosityBoard? _board;

    public MainForm()
    {
        Text = "Curiosity PIC32MX470";
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        ClientSize = new Size(300, 560);

        _status = new Label
        {
            Text = "Waiting for board...",
            Dock = DockStyle.Top,
            Height = 32,
            TextAlign = ContentAlignment.MiddleCenter,
            BackColor = Color.LightGray,
        };

        _button = new Label
        {
            Text = "S1",
            Dock = DockStyle.Bottom,
            Height = 48,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font(Font.FontFamily, 14, FontStyle.Bold),
            BackColor = Color.LightGray,
        };

        var panel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(16, 12, 16, 0),
        };

        _toggles = new CheckBox[DigitalPins.Length];
        for (int i = 0; i < DigitalPins.Length; i++)
        {
            var (pin, label, color) = DigitalPins[i];
            var cb = new CheckBox
            {
                Text = label,
                ForeColor = color,
                AutoSize = true,
                Margin = new Padding(3, 6, 3, 0),
                Enabled = false,
            };
            cb.CheckedChanged += async (s, e) =>
            {
                if (_board is { } b)
                {
                    try { await b.SetPinAsync(pin, cb.Checked ? PinAction.On : PinAction.Off); }
                    catch { /* surfaced via the watcher's Disconnected */ }
                }
            };
            _toggles[i] = cb;
            panel.Controls.Add(cb);
        }

        panel.Controls.Add(new Label
        {
            Text = "RGB LED",
            AutoSize = true,
            Margin = new Padding(3, 16, 3, 0),
            Font = new Font(Font, FontStyle.Bold),
        });

        _sliders = new TrackBar[RgbChannels.Length];
        for (int i = 0; i < RgbChannels.Length; i++)
        {
            var (pin, label, color) = RgbChannels[i];
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            row.Controls.Add(new Label
            {
                Text = label,
                ForeColor = color,
                Width = 20,
                TextAlign = ContentAlignment.MiddleCenter,
                Anchor = AnchorStyles.Left,
                Font = new Font(Font, FontStyle.Bold),
            });
            var tb = new TrackBar
            {
                Minimum = 0,
                Maximum = 255,
                TickFrequency = 32,
                Width = 210,
                Enabled = false,
            };
            tb.ValueChanged += (s, e) => { SendPwmCoalesced(pin, (byte)tb.Value); UpdateSwatch(); };
            _sliders[i] = tb;
            row.Controls.Add(tb);
            panel.Controls.Add(row);
        }

        _swatch = new Panel
        {
            Size = new Size(240, 24),
            Margin = new Padding(24, 4, 3, 0),
            BackColor = Color.Black,
            BorderStyle = BorderStyle.FixedSingle,
        };
        panel.Controls.Add(_swatch);

        panel.Controls.Add(new Label
        {
            Text = "Header pins (J17 / mikroBUS)",
            AutoSize = true,
            Margin = new Padding(3, 16, 3, 0),
            Font = new Font(Font, FontStyle.Bold),
        });

        _headerPin = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110, Enabled = false };
        foreach (CuriosityPin p in Enum.GetValues<CuriosityPin>())
            if ((byte)p >= 16) _headerPin.Items.Add(p);
        _headerPin.SelectedIndex = 0;

        _headerMode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 100, Enabled = false };
        _headerMode.Items.AddRange([.. Enum.GetValues<PinMode>().Cast<object>()]);
        _headerMode.SelectedIndex = 0;
        _headerMode.SelectedIndexChanged += async (s, e) =>
        {
            if (_board is { } b && _headerPin.SelectedItem is CuriosityPin pin && _headerMode.SelectedItem is PinMode mode)
            {
                try
                {
                    await b.ConfigurePinAsync(pin, mode);
                    _headerHigh.Enabled = mode == PinMode.Output;
                    _headerHigh.Checked = false;
                }
                catch { }
            }
        };
        _headerPin.SelectedIndexChanged += (s, e) => { _headerMode.SelectedIndex = 0; _headerHigh.Enabled = false; _headerValue.Text = "?"; };

        _headerHigh = new CheckBox { Text = "High", AutoSize = true, Enabled = false, Margin = new Padding(6, 4, 3, 0) };
        _headerHigh.CheckedChanged += async (s, e) =>
        {
            if (_board is { } b && _headerPin.SelectedItem is CuriosityPin pin)
            {
                try { await b.SetPinAsync(pin, _headerHigh.Checked ? PinAction.On : PinAction.Off); }
                catch { }
            }
        };

        _headerRead = new Button { Text = "Read", AutoSize = true, Enabled = false, Margin = new Padding(6, 0, 0, 0) };
        _headerValue = new Label { Text = "?", AutoSize = true, Margin = new Padding(4, 6, 3, 0), Font = new Font(Font, FontStyle.Bold) };
        _headerRead.Click += async (s, e) =>
        {
            if (_board is { } b && _headerPin.SelectedItem is CuriosityPin pin)
            {
                try { _headerValue.Text = await b.ReadPinAsync(pin) ? "1" : "0"; }
                catch { _headerValue.Text = "?"; }
            }
        };

        var headerRow1 = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 0) };
        headerRow1.Controls.Add(_headerPin);
        headerRow1.Controls.Add(_headerMode);
        panel.Controls.Add(headerRow1);
        var headerRow2 = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        headerRow2.Controls.Add(_headerHigh);
        headerRow2.Controls.Add(_headerRead);
        headerRow2.Controls.Add(_headerValue);
        panel.Controls.Add(headerRow2);

        _allOff = new Button { Text = "All off", AutoSize = true, Margin = new Padding(3, 16, 3, 3), Enabled = false };
        _allOff.Click += async (s, e) =>
        {
            if (_board is { } b)
            {
                try
                {
                    await b.SetPinsAsync(0, 0b0011_1111);
                    foreach (var cb in _toggles) cb.Checked = false;
                    foreach (var tb in _sliders) tb.Value = 0;
                }
                catch { }
            }
        };
        panel.Controls.Add(_allOff);

        Controls.Add(panel);
        Controls.Add(_status);
        Controls.Add(_button);

        _watcher.Connected += board => BeginInvoke(() => OnBoardConnected(board));
        _watcher.Disconnected += () => BeginInvoke(OnBoardDisconnected);
        _watcher.Start();

        FormClosed += (s, e) => { _board?.Dispose(); _watcher.Dispose(); };
    }

    // Coalesced PWM sending: at most one command in flight per channel; while it
    // is in flight the latest slider value is remembered and sent afterwards, so
    // dragging never floods the pipe and always converges on the final position.
    readonly Dictionary<CuriosityPin, byte?> _pendingPwm = [];
    readonly HashSet<CuriosityPin> _pwmBusy = [];

    async void SendPwmCoalesced(CuriosityPin pin, byte duty)
    {
        if (_board is not { } b) return;
        if (!_pwmBusy.Add(pin)) { _pendingPwm[pin] = duty; return; }
        try
        {
            byte? next = duty;
            while (next is { } d)
            {
                _pendingPwm[pin] = null;
                await b.SetPwmAsync(pin, d);
                next = _pendingPwm[pin];
            }
        }
        catch { /* disconnect handled by watcher */ }
        finally { _pwmBusy.Remove(pin); }
    }

    void UpdateSwatch()
        => _swatch.BackColor = Color.FromArgb(_sliders[0].Value, _sliders[1].Value, _sliders[2].Value);

    async void OnBoardConnected(CuriosityBoard board)
    {
        _board = board;
        board.InputsChanged += inputs => BeginInvoke(() => ShowButton((inputs & 1) != 0));

        DeviceInfo info = await board.GetInfoAsync();
        _status.Text = $"Connected — fw {info.FirmwareMajor}.{info.FirmwareMinor}";
        _status.BackColor = Color.PaleGreen;

        ShowButton(await board.IsButtonPressedAsync());
        foreach (var cb in _toggles) cb.Enabled = true;
        foreach (var tb in _sliders) tb.Enabled = true;
        _headerPin.Enabled = _headerMode.Enabled = _headerRead.Enabled = true;
        _allOff.Enabled = true;
    }

    void OnBoardDisconnected()
    {
        _board?.Dispose();
        _board = null;
        _status.Text = "Board disconnected";
        _status.BackColor = Color.MistyRose;
        _button.BackColor = Color.LightGray;
        foreach (var cb in _toggles) cb.Enabled = false;
        foreach (var tb in _sliders) tb.Enabled = false;
        _headerPin.Enabled = _headerMode.Enabled = _headerRead.Enabled = _headerHigh.Enabled = false;
        _allOff.Enabled = false;
    }

    void ShowButton(bool pressed)
    {
        _button.Text = pressed ? "S1 PRESSED" : "S1";
        _button.BackColor = pressed ? Color.SeaGreen : Color.LightGray;
        _button.ForeColor = pressed ? Color.White : Color.Black;
    }
}
