// Saved pairing data: the HTTPS certificate and the phones that may listen.
// The file is encrypted with Windows data protection, so only this Windows user can read it.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

class Pairing
{
    readonly string path;
    readonly object gate = new object();
    byte[] pfx;
    readonly List<string> phones = new List<string>();   // SHA-256 of each paired phone's token

    public X509Certificate2 Certificate;

    public Pairing(string folder)
    {
        Directory.CreateDirectory(folder);
        path = Path.Combine(folder, "settings.dat");
        Load();
        if (!UseCertificate()) { pfx = CreateCertificate(); UseCertificate(); }
        Save();
    }

    public int PhoneCount { get { lock (gate) return phones.Count; } }

    void Load()
    {
        if (!File.Exists(path)) return;
        try
        {
            string text = Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser));
            foreach (string line in text.Split('\n'))
            {
                int i = line.IndexOf('=');
                if (i < 0) continue;
                string key = line.Substring(0, i), value = line.Substring(i + 1);
                if (key == "pfx") pfx = Convert.FromBase64String(value);
                else if (key == "phone") phones.Add(value);
            }
        }
        catch (Exception ex) { Log.Write("Settings could not be read, starting fresh: " + ex.Message); }
    }

    public void Save()
    {
        lock (gate)
        {
            StringBuilder s = new StringBuilder();
            s.Append("pfx=" + Convert.ToBase64String(pfx) + "\n");
            foreach (string p in phones) s.Append("phone=" + p + "\n");
            byte[] data = ProtectedData.Protect(Encoding.UTF8.GetBytes(s.ToString()), null, DataProtectionScope.CurrentUser);
            try { File.WriteAllBytes(path, data); } catch (Exception ex) { Log.Write("Settings not saved: " + ex.Message); }
        }
    }

    public string AddPhone()
    {
        string token = NewSecret(32);
        lock (gate) phones.Add(Hash(token));
        Save();
        return token;
    }

    public bool IsPaired(string token)
    {
        if (string.IsNullOrEmpty(token)) return false;
        string hash = Hash(token);
        lock (gate) return phones.Any(p => Same(p, hash));
    }

    public void ForgetPhones()
    {
        lock (gate) phones.Clear();
        Save();
    }

    public static string NewSecret(int bytes)
    {
        byte[] b = new byte[bytes];
        using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
        return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    static string Hash(string token)
    {
        using (SHA256 sha = SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(token)));
    }

    // Compares without revealing, through timing, how much matched.
    public static bool Same(string a, string b)
    {
        if (a == null || b == null || a.Length != b.Length) return false;
        int diff = 0;
        for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
        return diff == 0;
    }

    bool UseCertificate()
    {
        if (pfx == null) return false;
        try
        {
            X509Certificate2 c = new X509Certificate2(pfx, "", X509KeyStorageFlags.UserKeySet);
            if (c.NotAfter < DateTime.Now.AddDays(14)) return false;
            Certificate = c;
            return true;
        }
        catch (Exception ex) { Log.Write("Certificate could not be loaded: " + ex.Message); return false; }
    }

    // Follows Apple's rules for certificates: SHA-256, 2048 bits, names listed, server purpose, under 825 days.
    static byte[] CreateCertificate()
    {
        using (RSACng key = new RSACng(2048))
        {
            CertificateRequest req = new CertificateRequest("CN=Phone Audio on " + Environment.MachineName.Replace(",", " "),
                key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            SubjectAlternativeNameBuilder names = new SubjectAlternativeNameBuilder();
            names.AddDnsName(Dns.GetHostName() + ".local");
            foreach (LocalAddress a in LocalAddress.All()) names.AddIpAddress(a.Address);
            names.AddIpAddress(IPAddress.Loopback);
            req.CertificateExtensions.Add(names.Build());
            req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
            req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false));
            using (X509Certificate2 c = req.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(800)))
                return c.Export(X509ContentType.Pfx, "");
        }
    }
}

class LocalAddress
{
    public IPAddress Address;
    public IPAddress Mask;
    public bool Bluetooth;
    public int Rank;      // lower is more likely the network the phone shares

    public static List<LocalAddress> All()
    {
        List<LocalAddress> list = new List<LocalAddress>();
        foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            try
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                IPInterfaceProperties props = nic.GetIPProperties();
                bool gateway = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                foreach (UnicastIPAddressInformation u in props.UnicastAddresses)
                {
                    if (u.Address.AddressFamily != AddressFamily.InterNetwork || !IsPrivate(u.Address)) continue;
                    bool wifi = nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
                    list.Add(new LocalAddress {
                        Address = u.Address, Mask = u.IPv4Mask,
                        Bluetooth = (nic.Description + " " + nic.Name).IndexOf("Bluetooth", StringComparison.OrdinalIgnoreCase) >= 0,
                        Rank = (gateway ? 0 : 2) + (wifi ? 0 : 1) });
                }
            }
            catch (NetworkInformationException) { }
        }
        return list.OrderBy(a => a.Rank).ToList();
    }

    // Home and office ranges, plus 192.0.0.x, which newer iPhones may use for Personal Hotspot.
    public static bool IsPrivate(IPAddress ip)
    {
        byte[] b = ip.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] < 32) || (b[0] == 192 && b[1] == 168) ||
               (b[0] == 192 && b[1] == 0 && b[2] == 0);
    }

    // True only for devices on the same network as this PC.
    public static bool IsNeighbour(IPAddress remote)
    {
        if (IPAddress.IsLoopback(remote)) return true;
        if (remote.AddressFamily != AddressFamily.InterNetwork) return false;
        byte[] r = remote.GetAddressBytes();
        foreach (LocalAddress a in All())
        {
            byte[] l = a.Address.GetAddressBytes(), m = a.Mask.GetAddressBytes();
            bool same = true;
            for (int i = 0; i < 4; i++) if ((l[i] & m[i]) != (r[i] & m[i])) same = false;
            if (same) return true;
        }
        return false;
    }
}
