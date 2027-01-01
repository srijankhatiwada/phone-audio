// Phone Audio: makes this PC act as a Bluetooth speaker for a phone.
// The phone's sound comes out of whatever the PC's default output is.
// Uses the Windows AudioPlaybackConnection API (Windows 10 2004 and later).
// Written for the C# 5 compiler that ships with Windows, so nothing needs installing.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;
using Windows.Foundation;
using Windows.Media.Audio;
using Windows.Media.Devices;

[assembly: AssemblyTitle("Phone Audio")]
[assembly: AssemblyProduct("Phone Audio")]
[assembly: AssemblyDescription("Hear your iPhone through the headphones plugged into your PC")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

static class Program
{
    [STAThread]
    static void Main()
    {
        bool first;
        using (new Mutex(true, "PhoneAudioReceiver.SingleInstance", out first))
        {
            if (!first)
            {
                MessageBox.Show("Phone Audio is already running. Look for it in the system tray.", "Phone Audio");
                return;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}

// Lets "await" work on Windows Runtime operations. The stock version of this lives in
// System.Runtime.WindowsRuntime.dll, which the built-in compiler can't bind to system winmd files.
static class WinRtAwait
{
    public static TaskAwaiter<T> GetAwaiter<T>(this IAsyncOperation<T> op)
    {
        TaskCompletionSource<T> done = new TaskCompletionSource<T>();
        op.Completed = delegate(IAsyncOperation<T> o, AsyncStatus status)
        {
            try
            {
                if (status == AsyncStatus.Completed) done.TrySetResult(o.GetResults());
                else if (status == AsyncStatus.Canceled) done.TrySetCanceled();
                else done.TrySetException(o.ErrorCode);
            }
            catch (Exception ex) { done.TrySetException(ex); }
        };
        return done.Task.GetAwaiter();
    }

    public static TaskAwaiter GetAwaiter(this IAsyncAction op)
    {
        TaskCompletionSource<bool> done = new TaskCompletionSource<bool>();
        op.Completed = delegate(IAsyncAction o, AsyncStatus status)
        {
            if (status == AsyncStatus.Completed) done.TrySetResult(true);
            else if (status == AsyncStatus.Canceled) done.TrySetCanceled();
            else done.TrySetException(o.ErrorCode);
        };
        return ((Task)done.Task).GetAwaiter();
    }
}

static class Log
{
    static readonly object Gate = new object();
    static readonly string FilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "PhoneAudio.log");

    public static void Reset()
    {
        try { File.WriteAllText(FilePath, ""); } catch { }
    }

    public static void Write(string text)
    {
        lock (Gate)
        {
            try { File.AppendAllText(FilePath, DateTime.Now.ToString("HH:mm:ss.fff") + "  " + text + Environment.NewLine); }
            catch { }
        }
    }
}

class PhoneItem
{
    public string Id;
    public string Name;
    public override string ToString() { return Name; }
}

class MainForm : Form
{
    enum View { Starting, NoAdapter, BluetoothOff, NoPhone, Ready, Connecting, Waiting, Connected }

    static readonly Color Back = Color.FromArgb(24, 26, 31);
    static readonly Color Panel = Color.FromArgb(35, 38, 45);
    static readonly Color Text1 = Color.FromArgb(240, 241, 244);
    static readonly Color Text2 = Color.FromArgb(168, 173, 184);
    static readonly Color Green = Color.FromArgb(74, 201, 126);
    static readonly Color Amber = Color.FromArgb(240, 180, 80);
    static readonly Color Grey = Color.FromArgb(110, 116, 128);

    readonly Label title = new Label();
    readonly Label detail = new Label();
    readonly Label outputName = new Label();
    readonly ComboBox phoneList = new ComboBox();
    readonly Button mainButton = new Button();
    readonly Button pairButton = new Button();
    readonly Button outputButton = new Button();
    readonly NotifyIcon tray = new NotifyIcon();

    readonly List<PhoneItem> phones = new List<PhoneItem>();
    DeviceWatcher watcher;
    Radio radio;
    AudioPlaybackConnection connection;
    PhoneItem current;
    View view = View.Starting;
    string problem = "";
    bool enumerated;
    bool userDisconnected;
    bool connecting;              // an attempt is under way, including the pauses between tries
    int attempt;
    DateTime lastDrop = DateTime.MinValue;
    bool closing;

    public MainForm()
    {
        Log.Reset();
        SuspendLayout();
        AutoScaleMode = AutoScaleMode.None;   // Place() scales every control instead
        ClientSize = new System.Drawing.Size(Px(420), Px(384));
        Text = "Phone Audio";
        BackColor = Back;
        ForeColor = Text1;
        Font = new Font("Segoe UI", 10F);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        DoubleBuffered = true;
        Icon = MakeIcon(Grey);

        title.Font = new Font("Segoe UI Semibold", 16F);
        Place(title, 48, 20, 352, 36);
        title.AutoEllipsis = true;

        detail.ForeColor = Text2;
        Place(detail, 24, 62, 372, 112);

        phoneList.DropDownStyle = ComboBoxStyle.DropDownList;
        phoneList.FlatStyle = FlatStyle.Flat;
        phoneList.BackColor = Panel;
        phoneList.ForeColor = Text1;
        Place(phoneList, 24, 182, 372, 28);
        phoneList.AccessibleName = "Phone";

        StyleButton(mainButton, true);
        Place(mainButton, 24, 222, 180, 42);
        mainButton.Click += OnMainButton;

        StyleButton(pairButton, false);
        pairButton.Text = "Pair a phone";
        Place(pairButton, 216, 222, 180, 42);
        pairButton.Click += delegate { OpenSettings("ms-settings:bluetooth"); };

        Label outputTitle = new Label();
        outputTitle.Text = "Sound plays through";
        outputTitle.ForeColor = Text2;
        Place(outputTitle, 24, 290, 260, 22);

        outputName.Text = "Checking...";
        outputName.AutoEllipsis = true;
        Place(outputName, 24, 312, 262, 24);

        StyleButton(outputButton, false);
        outputButton.Text = "Change";
        Place(outputButton, 296, 298, 100, 36);
        outputButton.Click += delegate { OpenSettings("ms-settings:sound"); };

        Label hint = new Label();
        hint.Text = "Keep this app running while you listen. Minimize to hide it in the tray.";
        hint.Font = new Font("Segoe UI", 8.25F);
        hint.ForeColor = Text2;
        Place(hint, 24, 350, 380, 20);

        Controls.AddRange(new Control[] { title, detail, phoneList, mainButton, pairButton,
                                          outputTitle, outputName, outputButton, hint });
        ResumeLayout(false);

        tray.Text = "Phone Audio";
        tray.Icon = Icon;
        tray.Visible = true;
        tray.ContextMenuStrip = new ContextMenuStrip();
        tray.ContextMenuStrip.Items.Add("Open", null, delegate { Restore(); });
        tray.ContextMenuStrip.Items.Add("Exit", null, delegate { Close(); });
        tray.DoubleClick += delegate { Restore(); };

        Resize += delegate { if (WindowState == FormWindowState.Minimized) Hide(); };
        Load += OnLoad;
        FormClosing += OnClosing;
        Render();
    }

    // ---------- start and stop ----------

    async void OnLoad(object sender, EventArgs e)
    {
        try
        {
            MediaDevice.DefaultAudioRenderDeviceChanged += OnDefaultOutputChanged;
            await ShowOutputAsync();
            await FindRadioAsync();
            StartWatcher();
        }
        catch (Exception ex)
        {
            Log.Write("Startup failed: " + ex);
            problem = "Startup failed: " + ex.Message;
            Refresh(View.NoPhone);
        }
    }

    void OnClosing(object sender, FormClosingEventArgs e)
    {
        closing = true;
        MediaDevice.DefaultAudioRenderDeviceChanged -= OnDefaultOutputChanged;
        if (radio != null) radio.StateChanged -= OnRadioChanged;
        if (watcher != null) { try { watcher.Stop(); } catch { } }
        DropConnection();
        tray.Visible = false;
        tray.Dispose();
    }

    // ---------- Bluetooth radio ----------

    async Task FindRadioAsync()
    {
        IReadOnlyList<Radio> radios = await Radio.GetRadiosAsync();
        radio = radios.FirstOrDefault(r => r.Kind == RadioKind.Bluetooth);
        Log.Write("Bluetooth radio: " + (radio == null ? "none" : radio.State.ToString()));
        if (radio != null) radio.StateChanged += OnRadioChanged;
    }

    void OnRadioChanged(Radio sender, object args)
    {
        OnUi(delegate
        {
            Log.Write("Bluetooth radio is now " + sender.State);
            if (sender.State != RadioState.On) DropConnection();
            problem = "";
            Settle();
        });
    }

    bool BluetoothOn { get { return radio != null && radio.State == RadioState.On; } }

    // ---------- finding paired phones ----------

    void StartWatcher()
    {
        watcher = DeviceInformation.CreateWatcher(AudioPlaybackConnection.GetDeviceSelector());
        watcher.Added += delegate(DeviceWatcher s, DeviceInformation info)
        {
            string id = info.Id, name = info.Name;
            OnUi(delegate
            {
                Log.Write("Phone found: " + name);
                if (phones.All(p => p.Id != id)) phones.Add(new PhoneItem { Id = id, Name = name });
                PhonesChanged();
            });
        };
        watcher.Removed += delegate(DeviceWatcher s, DeviceInformationUpdate info)
        {
            string id = info.Id;
            OnUi(delegate
            {
                Log.Write("Phone removed");
                phones.RemoveAll(p => p.Id == id);
                if (current != null && current.Id == id) DropConnection();
                PhonesChanged();
            });
        };
        // The watcher only reports live changes if Updated has a handler too.
        watcher.Updated += delegate { };
        watcher.EnumerationCompleted += delegate
        {
            OnUi(delegate
            {
                enumerated = true;
                Log.Write("Search finished, phones: " + phones.Count);
                PhonesChanged();
            });
        };
        watcher.Start();
    }

    void PhonesChanged()
    {
        PhoneItem selected = phoneList.SelectedItem as PhoneItem;
        phoneList.BeginUpdate();
        phoneList.Items.Clear();
        foreach (PhoneItem p in phones) phoneList.Items.Add(p);
        phoneList.EndUpdate();
        if (phones.Count > 0)
            phoneList.SelectedItem = selected != null && phones.Contains(selected) ? selected : phones[0];

        if (enumerated && phones.Count == 1 && connection == null && !connecting && !userDisconnected && BluetoothOn)
            Connect(phones[0]);
        else
            Settle();
    }

    // ---------- the audio connection ----------

    // The phone needs a moment to let go of an old connection. Opening a new one sooner fails
    // with "a device attached to the system is not functioning".
    static readonly TimeSpan Breather = TimeSpan.FromSeconds(2.5);
    const int MaxTries = 3;

    async void Connect(PhoneItem phone)
    {
        userDisconnected = false;
        problem = "";
        int mine = ++attempt;
        connecting = true;
        for (int tries = 1; ; tries++)
        {
            bool again = false;
            AudioPlaybackConnection c = connection;
            try
            {
                if (c == null || current != phone)
                {
                    DropConnection(true);
                    current = phone;
                    Refresh(View.Connecting);
                    TimeSpan wait = lastDrop + Breather - DateTime.UtcNow;
                    if (wait > TimeSpan.Zero) await Task.Delay(wait);
                    if (mine != attempt || closing) return;      // cancelled meanwhile
                    c = AudioPlaybackConnection.TryCreateFromId(phone.Id);
                    if (c == null) throw new InvalidOperationException("Windows could not open this phone for audio.");
                    connection = c;
                    c.StateChanged += OnConnectionChanged;
                    await c.StartAsync();
                    Log.Write("Receiver started for " + phone.Name);
                }
                else Refresh(View.Connecting);

                if (mine != attempt || closing) return;
                AudioPlaybackConnectionOpenResult result = await c.OpenAsync();
                if (mine != attempt || closing) return;
                Log.Write("Open result: " + result.Status +
                          (result.ExtendedError == null ? "" : " (" + result.ExtendedError.Message + ")"));

                switch (result.Status)
                {
                    case AudioPlaybackConnectionOpenResultStatus.Success: break;
                    case AudioPlaybackConnectionOpenResultStatus.RequestTimedOut:
                        problem = "The phone didn't answer."; break;
                    case AudioPlaybackConnectionOpenResultStatus.DeniedBySystem:
                        problem = "Windows refused the connection."; break;
                    default:
                        problem = "The connection didn't go through.";
                        again = tries < MaxTries; break;
                }
                if (c.State == AudioPlaybackConnectionState.Opened) { problem = ""; again = false; }
            }
            catch (Exception ex)
            {
                Log.Write("Connect failed: " + ex);
                if (mine != attempt) return;
                DropConnection(true);
                problem = ex.Message;
            }
            if (!again) break;
            Log.Write("Trying again");
            problem = "";
            DropConnection(true);
        }
        connecting = false;
        if (view == View.Connecting) view = View.Ready;
        Settle();
    }

    void OnConnectionChanged(AudioPlaybackConnection sender, object args)
    {
        OnUi(delegate
        {
            if (sender != connection) return;
            Log.Write("Connection is now " + sender.State);
            if (sender.State == AudioPlaybackConnectionState.Opened) problem = "";
            if (view != View.Connecting || sender.State == AudioPlaybackConnectionState.Opened)
            {
                view = View.Ready;
                Settle();
            }
        });
    }

    void DropConnection(bool keepTrying = false)
    {
        if (!keepTrying) { attempt++; connecting = false; }
        AudioPlaybackConnection c = connection;
        connection = null;
        current = null;
        if (c == null) return;
        lastDrop = DateTime.UtcNow;
        try { c.StateChanged -= OnConnectionChanged; c.Dispose(); }
        catch (Exception ex) { Log.Write("Dispose: " + ex.Message); }
    }

    // ---------- PC output device ----------

    void OnDefaultOutputChanged(object sender, DefaultAudioRenderDeviceChangedEventArgs args)
    {
        OnUi(async delegate { await ShowOutputAsync(); });
    }

    async Task ShowOutputAsync()
    {
        string name = "No output device";
        try
        {
            string id = MediaDevice.GetDefaultAudioRenderId(AudioDeviceRole.Default);
            if (!string.IsNullOrEmpty(id))
            {
                DeviceInformation info = await DeviceInformation.CreateFromIdAsync(id);
                name = info.Name;
            }
        }
        catch (Exception ex) { Log.Write("Output lookup: " + ex.Message); name = "Windows default output"; }
        outputName.Text = name;
        Log.Write("Output: " + name);
    }

    // ---------- screen ----------

    // Works out which view matches reality, unless a connection attempt is under way.
    void Settle()
    {
        if (radio == null) view = View.NoAdapter;
        else if (!BluetoothOn) view = View.BluetoothOff;
        else if (phones.Count == 0) view = enumerated ? View.NoPhone : View.Starting;
        else if (connection != null && connection.State == AudioPlaybackConnectionState.Opened) view = View.Connected;
        else if (connecting) view = View.Connecting;
        else if (connection == null) view = View.Ready;
        else if (view != View.Connecting) view = View.Waiting;
        Render();
    }

    void Refresh(View next) { view = next; Render(); }

    void Render()
    {
        Color dot = Grey;
        string button = "Connect";
        bool enabled = true;
        string name = current != null ? current.Name : "";

        switch (view)
        {
            case View.Starting:
                title.Text = "Starting";
                detail.Text = "Looking for paired phones.";
                enabled = false;
                break;
            case View.NoAdapter:
                title.Text = "No Bluetooth on this PC";
                detail.Text = "Windows doesn't report a Bluetooth adapter. Check that it's enabled, then restart this app.";
                enabled = false;
                break;
            case View.BluetoothOff:
                title.Text = "Bluetooth is off";
                detail.Text = "Turn on Bluetooth on this PC so your phone can connect to it.";
                button = "Turn on Bluetooth";
                break;
            case View.NoPhone:
                title.Text = "Pair your iPhone";
                detail.Text = "1.  On the iPhone, open Settings > Bluetooth and stay there.\n" +
                              "2.  Here, choose Pair a phone, then Add device > Bluetooth.\n" +
                              "3.  Pick your iPhone and accept the code on both.\n" +
                              "It connects by itself once paired.";
                button = "Pair a phone";
                break;
            case View.Ready:
                title.Text = "Ready to connect";
                detail.Text = phones.Count > 1 ? "Choose your phone and connect." : "Connect " + phones[0].Name + " to hear it on this PC.";
                break;
            case View.Connecting:
                title.Text = "Connecting";
                detail.Text = "Reaching " + name + ".";
                dot = Amber;
                enabled = false;
                break;
            case View.Waiting:
                title.Text = "Waiting for your phone";
                detail.Text = "On " + name + ", open Settings > Bluetooth and tap this PC (" +
                              Environment.MachineName + "), or try again here.";
                button = "Try again";
                dot = Amber;
                break;
            case View.Connected:
                title.Text = "Connected";
                detail.Text = "Play something on " + name + " and you'll hear it on this PC.\n" +
                              "No sound? On the iPhone, open Control Center, tap the AirPlay icon and pick " + Environment.MachineName + ".";
                button = "Disconnect";
                dot = Green;
                break;
        }

        if (problem.Length > 0) detail.Text = problem + "\n" + detail.Text;
        mainButton.Text = button;
        mainButton.Visible = enabled;
        pairButton.Visible = view != View.NoPhone && view != View.NoAdapter;
        phoneList.Visible = phones.Count > 1;
        phoneList.Enabled = view == View.Ready || view == View.Waiting;

        if (dotColor != dot)
        {
            dotColor = dot;
            Icon old = tray.Icon;
            Icon = MakeIcon(dot);
            tray.Icon = Icon;
            if (old != null) old.Dispose();
        }
        tray.Text = "Phone Audio: " + title.Text;
        Invalidate();
    }

    Color dotColor = Grey;

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        float s = e.Graphics.DpiX / 96F;
        using (SolidBrush b = new SolidBrush(dotColor))
            e.Graphics.FillEllipse(b, 26 * s, title.Top + (title.Height - 12 * s) / 2, 12 * s, 12 * s);
        using (Pen p = new Pen(Color.FromArgb(52, 56, 65)))
            e.Graphics.DrawLine(p, 24 * s, 278 * s, 396 * s, 278 * s);
    }

    async void OnMainButton(object sender, EventArgs e)
    {
        if (view == View.BluetoothOff)
        {
            try
            {
                RadioAccessStatus access = await Radio.RequestAccessAsync();
                if (access == RadioAccessStatus.Allowed) access = await radio.SetStateAsync(RadioState.On);
                Log.Write("Turn on Bluetooth: " + access);
                if (access != RadioAccessStatus.Allowed) OpenSettings("ms-settings:bluetooth");
            }
            catch (Exception ex) { Log.Write("Turn on failed: " + ex); OpenSettings("ms-settings:bluetooth"); }
        }
        else if (view == View.NoPhone) OpenSettings("ms-settings:bluetooth");
        else if (view == View.Connected)
        {
            userDisconnected = true;
            DropConnection();
            Log.Write("Disconnected by user");
            Settle();
        }
        else
        {
            PhoneItem phone = phoneList.SelectedItem as PhoneItem;
            if (phone != null) Connect(phone);
        }
    }

    // ---------- helpers ----------

    static readonly float DpiScale = GetDpiScale();
    static float GetDpiScale() { using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96F; }
    static int Px(int value) { return (int)Math.Round(value * DpiScale); }
    static void Place(Control c, int x, int y, int w, int h) { c.SetBounds(Px(x), Px(y), Px(w), Px(h)); }

    void OnUi(Action action)
    {
        if (closing || !IsHandleCreated) return;
        try { BeginInvoke(action); } catch (InvalidOperationException) { }
    }

    void Restore()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    static void OpenSettings(string uri)
    {
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Write("Open settings: " + ex.Message); }
    }

    static void StyleButton(Button b, bool primary)
    {
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderSize = primary ? 0 : 1;
        b.FlatAppearance.BorderColor = Color.FromArgb(70, 75, 86);
        b.Cursor = Cursors.Hand;
        b.ForeColor = Text1;
        b.BackColor = primary ? Color.FromArgb(46, 105, 214) : Panel;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr handle);

    static Icon MakeIcon(Color color)
    {
        using (Bitmap bmp = new Bitmap(32, 32))
        {
            using (Graphics g = Graphics.FromImage(bmp))
            using (Pen p = new Pen(color, 4F))
            using (SolidBrush b = new SolidBrush(color))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.DrawArc(p, 5, 4, 22, 24, 180, 180);   // headphones
                g.FillRectangle(b, 3, 16, 7, 12);
                g.FillRectangle(b, 22, 16, 7, 12);
            }
            IntPtr h = bmp.GetHicon();
            try { using (Icon temp = Icon.FromHandle(h)) return (Icon)temp.Clone(); }
            finally { DestroyIcon(h); }
        }
    }
}
