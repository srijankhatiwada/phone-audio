// The small window that appears during a call.
using System;
using System.Drawing;
using System.Windows.Forms;
using Windows.ApplicationModel.Calls;

class CallWindow : Form
{
    public event Action Answer, Decline, End;
    public event Action<bool> Mute, MoveCall;
    readonly Label who = new Label(), what = new Label();
    readonly Button first = new Button(), second = new Button(), third = new Button(), mic = new Button();
    CallInfo shown;

    public CallWindow()
    {
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(MainForm.Px(380), MainForm.Px(248));
        Text = "Phone Audio call";
        BackColor = Color.FromArgb(24, 26, 31);
        ForeColor = Color.FromArgb(240, 241, 244);
        Font = new Font("Segoe UI", 10F);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = MinimizeBox = false;
        TopMost = true;
        ShowInTaskbar = true;
        StartPosition = FormStartPosition.Manual;
        Rectangle area = Screen.PrimaryScreen.WorkingArea;
        Location = new Point(area.Right - Width - MainForm.Px(16), area.Bottom - Height - MainForm.Px(16));
        who.Font = new Font("Segoe UI Semibold", 15F);
        who.AutoEllipsis = true;
        what.ForeColor = Color.FromArgb(168, 173, 184);
        MainForm.Place(who, 20, 14, 340, 34);
        MainForm.Place(what, 20, 50, 340, 24);
        MainForm.Place(first, 20, 86, 164, 42);
        MainForm.Place(second, 196, 86, 164, 42);
        MainForm.Place(third, 20, 138, 340, 42);
        MainForm.Place(mic, 20, 190, 340, 42);
        mic.Text = MicButton;
        mic.Click += delegate { ShowMicSteps(this); };
        foreach (Button b in new[] { first, second, third, mic }) MainForm.StyleButton(b, false);
        first.Click += delegate { if (Ringing) Fire(Answer); else Fire(End); };
        second.Click += delegate { if (Ringing) Fire(Decline); else if (Mute != null && shown != null) Mute(!shown.Muted); };
        third.Click += delegate { if (MoveCall != null && shown != null) MoveCall(!shown.OnPc); };
        Controls.AddRange(new Control[] { who, what, first, second, third, mic });
        FormClosing += delegate(object s, FormClosingEventArgs e) { if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); } };
    }

    // Only the iPhone can choose which microphone a call uses. A PC has no way to change it, so show where it is.
    public const string MicButton = "Use iPhone mic";
    public static void ShowMicSteps(IWin32Window owner)
    {
        MessageBox.Show(owner, "Your iPhone decides which microphone a call uses, so this step is done there. It needs iOS 26 or later.\n\n" +
            "During a call:\n" +
            "1.  On the iPhone, swipe down from the top right.\n" +
            "2.  Tap the call controls at the top.\n" +
            "3.  Next to Audio Input, choose iPhone Microphone.\n\n" +
            "The sound stays on this PC. Use headphones here, or the iPhone will pick up an echo.", "Use the iPhone's microphone");
    }

    bool Ringing { get { return shown != null && shown.Status == PhoneCallStatus.Incoming; } }
    static void Fire(Action a) { if (a != null) a(); }
    protected override bool ShowWithoutActivation { get { return true; } }      // don't take the keyboard from what the user is doing

    public void Render(CallInfo c)
    {
        bool fresh = c != null && (shown == null || shown.Id != c.Id);
        shown = c;
        if (c == null) { Hide(); return; }
        who.Text = c.Who;
        what.Text = c.Status == PhoneCallStatus.Incoming ? "Incoming call" : c.Status == PhoneCallStatus.Dialing ? "Calling" : c.Status == PhoneCallStatus.Held ? "On hold" :
                    c.OnPc ? "Playing on this PC" + (c.Muted ? ", your microphone is muted" : "") : "Playing on the iPhone";
        first.Text = Ringing ? "Answer" : "End call";
        first.BackColor = Ringing ? Color.FromArgb(28, 122, 70) : Color.FromArgb(178, 48, 48);
        second.Text = Ringing ? "Decline" : c.Muted ? "Unmute" : "Mute";
        third.Text = c.OnPc ? "Move call to iPhone" : "Move call to this PC";
        third.Visible = !Ringing;
        mic.Visible = !Ringing && c.OnPc;
        if (fresh) Show();
    }
}
