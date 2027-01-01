// Reads, and with the user's permission adds, the one Windows Firewall rule this app needs.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Forms;

static class Firewall
{
    const int Inbound = 1, Allow = 1, Tcp = 6, AllProfiles = 0x7FFFFFFF;

    static dynamic Policy() { return Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2")); }

    static List<dynamic> OwnRules(dynamic policy)
    {
        List<dynamic> own = new List<dynamic>();
        foreach (dynamic rule in policy.Rules)
        {
            string app = rule.ApplicationName as string;
            if (app != null && rule.Direction == Inbound &&
                string.Equals(Environment.ExpandEnvironmentVariables(app), Application.ExecutablePath, StringComparison.OrdinalIgnoreCase)) own.Add(rule);
        }
        return own;
    }

    // Needs no administrator rights. Call from a background thread: it takes a moment.
    public static bool IsAllowed()
    {
        try
        {
            dynamic policy = Policy();
            int profiles = policy.CurrentProfileTypes;
            bool on = false;
            foreach (int p in new[] { 1, 2, 4 }) if ((profiles & p) != 0 && policy.FirewallEnabled[p]) on = true;
            if (!on) return true;
            bool allowed = false;
            foreach (dynamic rule in OwnRules(policy))
            {
                if (!rule.Enabled || (rule.Profiles & profiles) == 0) continue;
                if (rule.Action != Allow) return false;
                allowed = true;
            }
            return allowed;
        }
        catch (Exception ex) { Log.Write("Firewall check: " + ex.Message); return false; }
    }

    // Starts this app again as administrator, for the rule only. Windows asks the user first.
    public static bool Ask(bool add)
    {
        try
        {
            ProcessStartInfo info = new ProcessStartInfo(Application.ExecutablePath, add ? "--firewall-add" : "--firewall-remove");
            info.UseShellExecute = true;
            info.Verb = "runas";
            using (Process p = Process.Start(info)) { p.WaitForExit(); return p.ExitCode == 0; }
        }
        catch (Win32Exception) { return false; }    // the user chose No
    }

    public static int Apply(bool add)
    {
        try
        {
            dynamic policy = Policy();
            foreach (dynamic old in OwnRules(policy))
            {
                // Rules are removed by name, so give this one a unique name first.
                string unique = "PhoneAudio-" + Guid.NewGuid().ToString("N");
                old.Name = unique;
                policy.Rules.Remove(unique);
            }
            if (!add) return 0;
            dynamic rule = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule"));
            rule.Name = "Phone Audio";
            rule.Description = "Lets devices on the same local network reach Phone Audio. It only listens while Play on iPhone is on, and only answers phones you pair.";
            rule.ApplicationName = Application.ExecutablePath;
            rule.Protocol = Tcp;
            rule.RemoteAddresses = "LocalSubnet";
            rule.Direction = Inbound;
            rule.Profiles = AllProfiles;
            rule.Action = Allow;
            rule.Enabled = true;
            policy.Rules.Add(rule);
            return 0;
        }
        catch { return 1; }
    }
}
