// The small HTTPS server behind "Play on iPhone". It runs only while that is switched on.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Authentication;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

class ListenServer
{
    const int MaxConnections = 32, MaxListeners = 4;
    readonly Pairing pairing;
    readonly PcSound sound;
    readonly Action changed;
    readonly object gate = new object();
    readonly object soundGate = new object();      // keeps one phone leaving from stopping the sound of one arriving
    readonly List<Listener> listeners = new List<Listener>();
    readonly List<TcpClient> clients = new List<TcpClient>();
    TcpListener socket;
    string pairCode;
    DateTime pairExpires;
    bool running;

    public int Port { get; private set; }
    public int Listening { get { lock (gate) return listeners.Count; } }

    // One phone that is playing. Holds sound only until it is sent.
    class Listener
    {
        readonly Queue<byte[]> queue = new Queue<byte[]>();
        readonly SemaphoreSlim ready = new SemaphoreSlim(0);
        int bytes;
        bool ended;

        public void Add(byte[] piece, int rate)
        {
            lock (queue)
            {
                // A slow network must not build up delay, so the oldest sound goes first.
                while (queue.Count > 0 && bytes > rate) bytes -= queue.Dequeue().Length;      // about a quarter of a second
                queue.Enqueue(piece);
                bytes += piece.Length;
            }
            ready.Release();
        }

        public void End() { ended = true; ready.Release(); }

        // Everything waiting, joined together. Null when the stream is over.
        public async Task<byte[]> Next()
        {
            while (true)
            {
                if (!await ready.WaitAsync(5000) || ended) return null;
                lock (queue)
                {
                    if (queue.Count == 0) continue;
                    byte[] all = new byte[bytes];
                    int at = 0;
                    foreach (byte[] p in queue) { Buffer.BlockCopy(p, 0, all, at, p.Length); at += p.Length; }
                    queue.Clear();
                    bytes = 0;
                    return all;
                }
            }
        }
    }

    public ListenServer(Pairing pairing, PcSound sound, Action changed)
    {
        this.pairing = pairing;
        this.sound = sound;
        this.changed = changed;
        sound.Piece += delegate(byte[] piece) { lock (gate) foreach (Listener l in listeners) l.Add(piece, sound.Rate); };
        sound.FormatChanged += EndStreams;      // the page reconnects at the new rate by itself
    }

    public void ForgetPhones() { pairing.ForgetPhones(); EndStreams(); }
    public int Phones { get { return pairing.PhoneCount; } }

    void EndStreams() { lock (gate) foreach (Listener l in listeners) l.End(); }

    public void Start(IPAddress address, int firstPort)
    {
        for (int p = firstPort; ; p++)
        {
            try
            {
                socket = new TcpListener(address, p) { ExclusiveAddressUse = true };
                socket.Start(16);
                Port = p;
                break;
            }
            catch (SocketException) { if (p >= firstPort + 9) throw; }
        }
        running = true;
        Log.Write("Play on iPhone: ready on port " + Port);
        TcpListener mine = socket;
        Task.Run(() => AcceptLoop(mine));
    }

    public void Stop()
    {
        running = false;
        if (socket != null) try { socket.Stop(); } catch { }
        EndStreams();
        TcpClient[] open;
        lock (gate) { open = clients.ToArray(); pairCode = null; }
        foreach (TcpClient c in open) try { c.Close(); } catch { }
        lock (soundGate) sound.Stop();
        Log.Write("Play on iPhone: off");
    }

    // The code in the QR. It works once and is replaced after 10 minutes.
    public string PairCode()
    {
        lock (gate)
        {
            if (pairCode == null || DateTime.UtcNow > pairExpires) { pairCode = Pairing.NewSecret(16); pairExpires = DateTime.UtcNow.AddMinutes(10); }
            return pairCode;
        }
    }

    bool UsePairCode(string code)
    {
        lock (gate)
        {
            if (pairCode == null || DateTime.UtcNow > pairExpires || !Pairing.Same(code, pairCode)) return false;
            pairCode = null;
            return true;
        }
    }

    async Task AcceptLoop(TcpListener from)
    {
        while (running)
        {
            TcpClient client;
            try { client = await from.AcceptTcpClientAsync(); }
            catch (Exception) { if (!running || from != socket) return; continue; }
            bool full;
            lock (gate) { full = clients.Count >= MaxConnections; if (!full) clients.Add(client); }
            if (full || !LocalAddress.IsNeighbour(((IPEndPoint)client.Client.RemoteEndPoint).Address)) { client.Close(); lock (gate) clients.Remove(client); continue; }
            Task ignored = Task.Run(async delegate
            {
                try { await Serve(client); }
                catch (Exception ex)
                {
                    if (!(ex is IOException || ex is ObjectDisposedException || ex is AuthenticationException || ex is SocketException)) Log.Write("Connection error: " + ex);
                }
                finally { client.Close(); lock (gate) clients.Remove(client); }
            });
        }
    }

    async Task Serve(TcpClient client)
    {
        client.NoDelay = true;
        client.SendBufferSize = 32768;
        using (Timer limit = new Timer(delegate { client.Close(); }))
        using (SslStream stream = new SslStream(client.GetStream(), false))
        {
            limit.Change(15000, -1);
            await stream.AuthenticateAsServerAsync(pairing.Certificate, false, SslProtocols.Tls12 | (SslProtocols)12288, false);
            byte[] buffer = new byte[8192];
            int have = 0;
            while (true)
            {
                limit.Change(30000, -1);
                int end;
                while ((end = HeadEnd(buffer, have)) < 0)
                {
                    if (have == buffer.Length) return;
                    int n = await stream.ReadAsync(buffer, have, buffer.Length - have);
                    if (n == 0) return;
                    have += n;
                }
                string[] lines = Encoding.ASCII.GetString(buffer, 0, end).Split(new[] { "\r\n" }, StringSplitOptions.None);
                string[] first = lines[0].Split(' ');
                if (first.Length != 3) return;
                Dictionary<string, string> headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string line in lines.Skip(1)) { int i = line.IndexOf(':'); if (i > 0) headers[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim(); }
                int length = 0, used = end + 4;
                if (headers.ContainsKey("content-length") && (!int.TryParse(headers["content-length"], out length) || length < 0 || length > 200)) return;
                if (headers.ContainsKey("transfer-encoding")) return;
                while (have < used + length)
                {
                    if (used + length > buffer.Length) return;
                    int n = await stream.ReadAsync(buffer, have, buffer.Length - have);
                    if (n == 0) return;
                    have += n;
                }
                string body = Encoding.UTF8.GetString(buffer, used, length);
                have -= used + length;
                Buffer.BlockCopy(buffer, used + length, buffer, 0, have);
                if (!await Handle(stream, first[0], first[1].Split('?')[0], headers, body, limit)) return;
            }
        }
    }

    static int HeadEnd(byte[] b, int have)
    {
        for (int i = 0; i + 3 < have; i++) if (b[i] == 13 && b[i + 1] == 10 && b[i + 2] == 13 && b[i + 3] == 10) return i;
        return -1;
    }

    // Returns false when the connection should close.
    async Task<bool> Handle(Stream s, string method, string path, Dictionary<string, string> headers, string body, Timer limit)
    {
        if (method == "GET" && (path == "/" || path.StartsWith("/p/")))
        {
            string nonce = Pairing.NewSecret(12);
            return await Reply(s, 200, "text/html; charset=utf-8", Resource("listen.html").Replace("{{NONCE}}", nonce),
                "Content-Security-Policy: default-src 'none'; script-src 'self' 'nonce-" + nonce + "'; style-src 'nonce-" + nonce +
                "'; connect-src 'self'; img-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'\r\n");
        }
        if (method == "GET" && path == "/player.js") return await Reply(s, 200, "text/javascript; charset=utf-8", Resource("player.js"), "");

        string mark;
        // Other websites cannot send this header, so they cannot use the phone's pairing.
        if (!headers.TryGetValue("x-listen", out mark) || mark != "1") return await Reply(s, 403, "text/plain", "Not allowed.", "");
        if (method == "POST" && path == "/api/pair")
        {
            if (!UsePairCode(body)) return await Reply(s, 403, "text/plain", "This QR code was already used or is too old. Scan the one on the PC now.", "");
            string token = pairing.AddPhone();
            Log.Write("Play on iPhone: a phone was paired");
            changed();
            return await Reply(s, 200, "application/json", "{\"ok\":true}", "Set-Cookie: listen=" + token + "; Path=/; Max-Age=34560000; HttpOnly; Secure; SameSite=Strict\r\n");
        }
        string cookies;
        headers.TryGetValue("cookie", out cookies);
        string mine = (cookies ?? "").Split(';').Select(c => c.Trim()).Where(c => c.StartsWith("listen=", StringComparison.Ordinal)).Select(c => c.Substring(7)).FirstOrDefault();
        if (!pairing.IsPaired(mine)) return await Reply(s, 401, "text/plain", "This phone isn't paired. Scan the QR code on the PC.", "");
        if (method == "GET" && path == "/api/hello") return await Reply(s, 200, "application/json", "{\"ok\":true}", "X-Pc: " + Uri.EscapeDataString(Environment.MachineName) + "\r\n");
        if (method == "GET" && path == "/api/sound") { await SendSound(s, limit); return false; }
        return await Reply(s, 404, "text/plain", "Not found.", "");
    }

    async Task SendSound(Stream s, Timer limit)
    {
        Listener me = new Listener();
        bool full;
        lock (gate) { full = listeners.Count >= MaxListeners; if (!full) listeners.Add(me); }
        if (full) { await Reply(s, 503, "text/plain", "Too many phones are listening.", ""); return; }
        try
        {
            lock (soundGate) sound.Start();
            changed();
            byte[] first = await me.Next();      // by now the sample rate is known
            if (first == null) { await Reply(s, 503, "text/plain", "The PC's sound couldn't be read.", ""); return; }
            await Write(s, "HTTP/1.1 200 OK\r\nContent-Type: application/octet-stream\r\nX-Rate: " + sound.Rate +
                           "\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nTransfer-Encoding: chunked\r\nConnection: close\r\n\r\n");
            for (byte[] piece = first; piece != null; piece = await me.Next())
            {
                limit.Change(8000, -1);
                byte[] size = Encoding.ASCII.GetBytes(piece.Length.ToString("x") + "\r\n");
                byte[] chunk = new byte[size.Length + piece.Length + 2];
                Buffer.BlockCopy(size, 0, chunk, 0, size.Length);
                Buffer.BlockCopy(piece, 0, chunk, size.Length, piece.Length);
                chunk[chunk.Length - 2] = 13; chunk[chunk.Length - 1] = 10;
                await s.WriteAsync(chunk, 0, chunk.Length);
            }
            await Write(s, "0\r\n\r\n");
        }
        finally
        {
            lock (gate) listeners.Remove(me);
            lock (soundGate) if (Listening == 0) sound.Stop();      // nobody is listening, so stop reading the PC's sound
            changed();
        }
    }

    static Task Write(Stream s, string text) { byte[] b = Encoding.ASCII.GetBytes(text); return s.WriteAsync(b, 0, b.Length); }

    static async Task<bool> Reply(Stream s, int status, string type, string text, string extra)
    {
        byte[] body = Encoding.UTF8.GetBytes(text);
        await Write(s, "HTTP/1.1 " + status + (status == 200 ? " OK" : " Error") + "\r\nContent-Type: " + type + "\r\nContent-Length: " + body.Length +
            "\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\nX-Frame-Options: DENY\r\n" + extra + "\r\n");
        await s.WriteAsync(body, 0, body.Length);
        return true;
    }

    static string Resource(string name)
    {
        using (StreamReader r = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(name), Encoding.UTF8)) return r.ReadToEnd();
    }
}
