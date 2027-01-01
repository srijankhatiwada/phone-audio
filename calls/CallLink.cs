// Takes the iPhone's calls on this PC through Windows' hands-free calling service.
// Windows only allows this for apps with a registered identity: see calls\enable-calls.ps1.
// Names and numbers are shown in the call window, and never written to the log.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.Calls;
using Windows.Devices.Enumeration;
using Windows.Foundation;

static class AppIdentity
{
    public const string Family = "PhoneAudio.App_g3t4bfe32658j";
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetCurrentPackageFullName(ref int length, StringBuilder name);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetPackagesByPackageFamily(string family, ref int count, IntPtr names, ref int length, IntPtr buffer);

    public static bool Present { get { int n = 0; return GetCurrentPackageFullName(ref n, null) != 15700; } }

    // Opening the exe directly gives it no identity, so start it again through Windows when it has been registered.
    public static bool Relaunch()
    {
        try
        {
            if (Present) return false;
            int count = 0, length = 0;
            GetPackagesByPackageFamily(Family, ref count, IntPtr.Zero, ref length, IntPtr.Zero);
            if (count == 0) return false;
            string stamp = Path.Combine(Options.Data, "relaunch");
            if (File.Exists(stamp) && DateTime.UtcNow - File.GetLastWriteTimeUtc(stamp) < TimeSpan.FromSeconds(8)) return false;     // never go round in circles
            Directory.CreateDirectory(Options.Data);
            File.WriteAllText(stamp, "");
            System.Diagnostics.Process.Start("explorer.exe", "shell:AppsFolder\\" + Family + "!App");
            return true;
        }
        catch { return false; }
    }
}

// What the call window shows.
class CallInfo
{
    public string Id, Who;
    public PhoneCallStatus Status;
    public bool OnPc, Muted;
}

class CallLink
{
    public event Action Changed;             // may come from any thread
    public volatile string State = "Off";    // for people
    public volatile bool Connected;
    readonly object gate = new object();
    readonly Dictionary<Guid, PhoneLine> lines = new Dictionary<Guid, PhoneLine>();
    readonly HashSet<string> moved = new HashSet<string>();
    PhoneLineTransportDevice device;
    PhoneLineWatcher watcher;
    PhoneCall call;
    CallInfo info;
    volatile bool stop = true;
    volatile int pause;              // seconds until the next try to connect
    int quiet;                       // looks in a row without a call
    Task loop;

    public CallInfo Current { get { lock (gate) return info; } }
    public bool On { get { return !stop; } }

    static T Wait<T>(IAsyncOperation<T> op, int ms)
    {
        for (int t = 0; op.Status == AsyncStatus.Started; t += 20) { if (t > ms) { op.Cancel(); throw new TimeoutException("Windows didn't answer."); } Thread.Sleep(20); }
        if (op.Status == AsyncStatus.Error) throw op.ErrorCode;
        return op.GetResults();
    }

    void Say(string state) { if (State == state) return; State = state; Log.Write("Calls: " + state); Raise(); }
    void Raise() { Action c = Changed; if (c != null) c(); }

    public void Start()
    {
        if (!stop) return;
        stop = false;
        Task before = loop;
        loop = Task.Run(delegate { if (before != null) before.Wait(5000); Run(); });
    }

    // Gives the calls back to the iPhone.
    public void Stop()
    {
        stop = true;
        Task t = loop;
        if (t != null) try { t.Wait(4000); } catch { }
    }

    void Run()
    {
        try
        {
            pause = 0;
            while (!stop)
            {
                if (!Connected && pause-- <= 0)
                {
                    pause = 12;
                    try { Connect(); } catch (Exception ex) { Log.Write("Calls: " + ex.GetType().Name + " " + ex.Message.Trim()); Say("Couldn't connect. Trying again."); }
                }
                if (Connected) try { Look(); } catch (Exception ex) { Log.Write("Calls: " + ex.GetType().Name + " " + ex.Message.Trim()); }
                for (int i = 0; i < 10 && !stop; i++) Thread.Sleep(100);
            }
        }
        finally
        {
            try { if (watcher != null) watcher.Stop(); } catch { }
            try { if (device != null && device.IsRegistered()) device.UnregisterApp(); } catch (Exception ex) { Log.Write("Calls: " + ex.Message.Trim()); }
            watcher = null; device = null; Connected = false;
            lock (gate) { lines.Clear(); call = null; info = null; moved.Clear(); }
            Say("Off");
        }
    }

    void Connect()
    {
        if (device == null)
        {
            DeviceInformation found = Wait(DeviceInformation.FindAllAsync(PhoneLineTransportDevice.GetDeviceSelector(PhoneLineTransport.Bluetooth)), 8000).FirstOrDefault();
            if (found == null) { Say("No paired phone found."); return; }
            PhoneLineTransportDevice d = PhoneLineTransportDevice.FromId(found.Id);
            DeviceAccessStatus access = Wait(d.RequestAccessAsync(), 30000);
            if (access != DeviceAccessStatus.Allowed) { Say("Windows didn't allow calls (" + access + ")."); return; }
            device = d;
        }
        if (!device.IsRegistered())
        {
            device.RegisterApp();
            for (int i = 0; i < 30 && !device.IsRegistered(); i++) Thread.Sleep(100);
            if (!device.IsRegistered()) { Say("Windows didn't accept Phone Audio for calls."); return; }
        }
        if (!Wait(device.ConnectAsync(), 20000)) { Say("Waiting for your iPhone."); return; }
        if (watcher == null)
        {
            PhoneLineWatcher w = Wait(PhoneCallManager.RequestStoreAsync(), 8000).RequestLineWatcher();
            w.LineAdded += delegate(PhoneLineWatcher s, PhoneLineWatcherEventArgs a) { AddLine(a.LineId); };
            w.LineUpdated += delegate(PhoneLineWatcher s, PhoneLineWatcherEventArgs a) { AddLine(a.LineId); };
            w.LineRemoved += delegate(PhoneLineWatcher s, PhoneLineWatcherEventArgs a) { lock (gate) lines.Remove(a.LineId); pause = 1; Connected = false; Say("Waiting for your iPhone."); };
            w.Start();
            watcher = w;
        }
        Connected = true;
        Say("On");
    }

    void AddLine(Guid id)
    {
        try
        {
            PhoneLine line = Wait(PhoneLine.FromIdAsync(id), 5000);
            if (line == null || line.Transport != PhoneLineTransport.Bluetooth) return;
            bool added;
            lock (gate) { added = !lines.ContainsKey(id); lines[id] = line; }
            if (added) Log.Write("Calls: phone line ready");
        }
        catch (Exception ex) { Log.Write("Calls: line " + ex.Message.Trim()); }
    }

    // Reads the call in progress, once a second.
    void Look()
    {
        PhoneLine[] all;
        lock (gate) all = lines.Values.ToArray();
        if (all.Length == 0) return;        // the line is still coming back, so this says nothing about the call
        PhoneCall best = null;
        foreach (PhoneLine line in all)
        {
            PhoneCallsResult r = Wait(line.GetAllActivePhoneCallsAsync(), 3000);
            if (r.OperationStatus != PhoneLineOperationStatus.Succeeded || r.AllActivePhoneCalls == null) continue;
            foreach (PhoneCall c in r.AllActivePhoneCalls)
                if (c.Status != PhoneCallStatus.Ended && c.Status != PhoneCallStatus.Lost && (best == null || c.Status == PhoneCallStatus.Incoming)) best = c;
        }
        CallInfo now = null;
        if (best != null)
        {
            PhoneCallInfo i = best.GetPhoneCallInfo();
            string who = i == null ? "" : !string.IsNullOrEmpty(i.DisplayName) ? i.DisplayName : i.PhoneNumber;
            now = new CallInfo { Id = best.CallId, Who = string.IsNullOrEmpty(who) ? "iPhone call" : who, Status = best.Status,
                                 OnPc = best.AudioDevice == PhoneCallAudioDevice.LocalDevice, Muted = best.IsMuted };
        }
        CallInfo old;
        lock (gate) { old = info; info = now; call = best; }
        if (now != null && (old == null || old.Status != now.Status || old.OnPc != now.OnPc))
            Log.Write("Calls: call is " + now.Status + ", sound on " + (now.OnPc ? "PC" : "iPhone") + ", routing " + device.AudioRoutingStatus);
        else if (now == null && old != null) { Log.Write("Calls: call ended"); }
        // Forget the user's choice only once the call is really over, not when the line blinks.
        quiet = now == null ? quiet + 1 : 0;
        if (quiet == 5) moved.Clear();
        // The switch means "calls on this PC", so bring the sound here once. After that, the user's choice stands.
        if (now != null && now.Status == PhoneCallStatus.Talking && moved.Add(now.Id) && !now.OnPc) Move(true);
        if (now != null || old != null) Raise();
    }

    void Do(string what, Func<PhoneCall, object> action)
    {
        PhoneCall c;
        lock (gate) c = call;
        if (c == null) return;
        Task.Run(delegate
        {
            try { Log.Write("Calls: " + what + ": " + action(c)); } catch (Exception ex) { Log.Write("Calls: " + what + " failed: " + ex.Message.Trim()); }
        });
    }

    public void Answer() { Do("answer", c => c.AcceptIncoming()); }
    public void Decline() { Do("decline", c => c.RejectIncoming()); }
    public void End() { Do("end", c => c.End()); }
    public void Mute(bool on) { Do(on ? "mute" : "unmute", c => on ? c.Mute() : c.Unmute()); }
    public void Move(bool toPc) { Do(toPc ? "move to PC" : "move to iPhone", c => c.ChangeAudioDevice(toPc ? PhoneCallAudioDevice.LocalDevice : PhoneCallAudioDevice.RemoteDevice)); }
}
