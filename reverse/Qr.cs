// A small QR code generator: byte mode, error correction level M, versions 1 to 6 (up to 106 bytes).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;

static class Qr
{
    // For versions 1-6 at level M every block has the same size: { error bytes per block, blocks, data bytes }.
    static readonly int[][] Spec = {
        new[] { 10, 1, 16 }, new[] { 16, 1, 28 }, new[] { 26, 1, 44 },
        new[] { 18, 2, 64 }, new[] { 24, 2, 86 }, new[] { 16, 4, 108 } };

    public static bool[,] Encode(string text, int forceMask = -1)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        int version = 1;
        while (version <= 6 && bytes.Length + 2 > Spec[version - 1][2]) version++;
        if (version > 6) throw new ArgumentException("Text is too long for the QR code.");
        byte[] all = AddErrorCorrection(Pack(bytes, Spec[version - 1][2]), Spec[version - 1][0], Spec[version - 1][1]);

        bool[,] best = null;
        int bestScore = int.MaxValue;
        for (int mask = 0; mask < 8; mask++)
        {
            if (forceMask >= 0 && mask != forceMask) continue;
            bool[,] m = Draw(version, all, mask);
            int score = Penalty(m);
            if (score < bestScore) { best = m; bestScore = score; }
        }
        return best;
    }

    static byte[] Pack(byte[] bytes, int capacity)
    {
        List<bool> bits = new List<bool>();
        Action<int, int> put = delegate(int value, int count)
        {
            for (int i = count - 1; i >= 0; i--) bits.Add(((value >> i) & 1) == 1);
        };
        put(4, 4);               // byte mode
        put(bytes.Length, 8);
        foreach (byte b in bytes) put(b, 8);
        put(0, Math.Min(4, capacity * 8 - bits.Count));
        while (bits.Count % 8 != 0) bits.Add(false);
        for (int pad = 0xEC; bits.Count < capacity * 8; pad ^= 0xEC ^ 0x11) put(pad, 8);

        byte[] data = new byte[capacity];
        for (int i = 0; i < bits.Count; i++) if (bits[i]) data[i / 8] |= (byte)(128 >> (i % 8));
        return data;
    }

    static byte Mul(int a, int b)
    {
        int r = 0;
        for (int i = 7; i >= 0; i--)
        {
            r = (r << 1) ^ ((r >> 7) * 0x11D);
            r ^= ((b >> i) & 1) * a;
        }
        return (byte)r;
    }

    static byte[] AddErrorCorrection(byte[] data, int ecLen, int blocks)
    {
        byte[] gen = new byte[ecLen];
        gen[ecLen - 1] = 1;
        int root = 1;
        for (int i = 0; i < ecLen; i++)
        {
            for (int j = 0; j < ecLen; j++)
            {
                gen[j] = Mul(gen[j], root);
                if (j + 1 < ecLen) gen[j] ^= gen[j + 1];
            }
            root = Mul(root, 2);
        }

        int size = data.Length / blocks;
        byte[][] ec = new byte[blocks][];
        for (int b = 0; b < blocks; b++)
        {
            byte[] rem = new byte[ecLen];
            for (int i = 0; i < size; i++)
            {
                byte factor = (byte)(data[b * size + i] ^ rem[0]);
                Array.Copy(rem, 1, rem, 0, ecLen - 1);
                rem[ecLen - 1] = 0;
                for (int j = 0; j < ecLen; j++) rem[j] ^= Mul(gen[j], factor);
            }
            ec[b] = rem;
        }

        List<byte> result = new List<byte>();
        for (int i = 0; i < size; i++) for (int b = 0; b < blocks; b++) result.Add(data[b * size + i]);
        for (int i = 0; i < ecLen; i++) for (int b = 0; b < blocks; b++) result.Add(ec[b][i]);
        return result.ToArray();
    }

    static bool[,] Draw(int version, byte[] data, int mask)
    {
        int n = 17 + 4 * version;
        bool[,] m = new bool[n, n];      // [row, column], true = dark
        bool[,] used = new bool[n, n];
        Action<int, int, bool> set = delegate(int r, int c, bool dark)
        {
            if (r < 0 || c < 0 || r >= n || c >= n) return;
            m[r, c] = dark; used[r, c] = true;
        };

        for (int i = 0; i < n; i++) { set(6, i, i % 2 == 0); set(i, 6, i % 2 == 0); }
        foreach (Point p in new[] { new Point(3, 3), new Point(n - 4, 3), new Point(3, n - 4) })
            for (int r = -4; r <= 4; r++)
                for (int c = -4; c <= 4; c++)
                {
                    int d = Math.Max(Math.Abs(r), Math.Abs(c));
                    set(p.Y + r, p.X + c, d != 2 && d != 4);
                }
        if (version > 1)
        {
            int a = n - 7;
            for (int r = -2; r <= 2; r++)
                for (int c = -2; c <= 2; c++) set(a + r, a + c, Math.Max(Math.Abs(r), Math.Abs(c)) != 1);
        }

        // Format bits: level M is 00, so only the mask number matters.
        int rem = mask;
        for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
        int format = ((mask << 10) | rem) ^ 0x5412;
        for (int i = 0; i < 15; i++)
        {
            bool bit = ((format >> i) & 1) == 1;
            if (i < 6) set(i, 8, bit); else if (i < 8) set(i + 1, 8, bit);
            else if (i == 8) set(8, 7, bit); else set(8, 14 - i, bit);
            if (i < 8) set(8, n - 1 - i, bit); else set(n - 15 + i, 8, bit);
        }
        set(n - 8, 8, true);

        int k = 0;
        for (int right = n - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (int v = 0; v < n; v++)
                for (int j = 0; j < 2; j++)
                {
                    int c = right - j;
                    int r = ((right + 1) & 2) == 0 ? n - 1 - v : v;
                    if (used[r, c]) continue;
                    bool dark = k < data.Length * 8 && ((data[k / 8] >> (7 - k % 8)) & 1) == 1;
                    k++;
                    m[r, c] = dark ^ Masked(mask, r, c);
                }
        }
        return m;
    }

    static bool Masked(int mask, int r, int c)
    {
        switch (mask)
        {
            case 0: return (r + c) % 2 == 0;
            case 1: return r % 2 == 0;
            case 2: return c % 3 == 0;
            case 3: return (r + c) % 3 == 0;
            case 4: return (r / 2 + c / 3) % 2 == 0;
            case 5: return r * c % 2 + r * c % 3 == 0;
            case 6: return (r * c % 2 + r * c % 3) % 2 == 0;
            default: return ((r + c) % 2 + r * c % 3) % 2 == 0;
        }
    }

    static int Penalty(bool[,] m)
    {
        int n = m.GetLength(0), score = 0, dark = 0;
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < n; i++)
            {
                int run = 0, history = 0;
                bool last = false;
                for (int j = 0; j < n; j++)
                {
                    bool v = pass == 0 ? m[i, j] : m[j, i];
                    run = j > 0 && v == last ? run + 1 : 1;
                    last = v;
                    if (run == 5) score += 3; else if (run > 5) score++;
                    history = ((history << 1) | (v ? 1 : 0)) & 0x7FF;
                    if (j >= 10 && (history == 0x5D0 || history == 0x05D)) score += 40;
                    if (pass == 0 && v) dark++;
                }
            }
        for (int r = 0; r + 1 < n; r++)
            for (int c = 0; c + 1 < n; c++)
                if (m[r, c] == m[r + 1, c] && m[r, c] == m[r, c + 1] && m[r, c] == m[r + 1, c + 1]) score += 3;
        return score + Math.Abs(dark * 20 - n * n * 10) / (n * n) * 10;
    }

    public static void Paint(Graphics g, Rectangle area, bool[,] m)
    {
        int n = m.GetLength(0);
        int cell = Math.Min(area.Width, area.Height) / (n + 8);   // 4 modules of quiet zone per side
        int x0 = area.X + (area.Width - cell * n) / 2, y0 = area.Y + (area.Height - cell * n) / 2;
        g.FillRectangle(Brushes.White, area);
        for (int r = 0; r < n; r++)
            for (int c = 0; c < n; c++)
                if (m[r, c]) g.FillRectangle(Brushes.Black, x0 + c * cell, y0 + r * cell, cell, cell);
    }
}
