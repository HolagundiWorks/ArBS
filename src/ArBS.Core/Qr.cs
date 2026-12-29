using System.Text;

namespace ArBS.Core;

/// <summary>QR code (ISO 18004): byte mode, error correction level M, versions 1 to 40.</summary>
public static class Qr
{
    private static readonly int[] EccPerBlock = [10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26,
        26, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28];
    private static readonly int[] Blocks = [1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16,
        17, 17, 18, 20, 21, 23, 25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49];

    private static int RawCodewords(int v)
    {
        var bits = (16 * v + 128) * v + 64;
        if (v >= 2)
        {
            var a = v / 7 + 2;
            bits -= (25 * a - 10) * a - 55;
            if (v >= 7) bits -= 36;
        }
        return bits / 8;
    }

    private static byte Multiply(int x, int y)
    {
        var z = 0;
        for (var i = 7; i >= 0; i--)
        {
            z = (z << 1) ^ ((z >> 7) * 0x11D);
            z ^= ((y >> i) & 1) * x;
        }
        return (byte)z;
    }

    public static byte[] Ecc(byte[] data, int degree)
    {
        var divisor = new byte[degree];
        divisor[degree - 1] = 1;
        var root = 1;
        for (var i = 0; i < degree; i++)
        {
            for (var j = 0; j < degree; j++)
            {
                divisor[j] = Multiply(divisor[j], root);
                if (j + 1 < degree) divisor[j] ^= divisor[j + 1];
            }
            root = Multiply(root, 2);
        }
        var result = new byte[degree];
        foreach (var b in data)
        {
            var factor = b ^ result[0];
            Array.Copy(result, 1, result, 0, degree - 1);
            result[degree - 1] = 0;
            for (var i = 0; i < degree; i++) result[i] ^= Multiply(divisor[i], factor);
        }
        return result;
    }

    /// <summary>The modules, [row, column], true where dark. No quiet zone.</summary>
    public static bool[,] Encode(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var version = 1;
        for (; ; version++)
        {
            if (version > 40) throw new ArgumentException("Too long for a QR code.");
            var room = RawCodewords(version) - EccPerBlock[version - 1] * Blocks[version - 1];
            if (4 + (version < 10 ? 8 : 16) + bytes.Length * 8 <= room * 8) break;
        }
        var raw = RawCodewords(version);
        var ecc = EccPerBlock[version - 1];
        var blocks = Blocks[version - 1];
        var capacity = raw - ecc * blocks;

        var bits = new List<bool>();
        void Put(int value, int length) { for (var i = length - 1; i >= 0; i--) bits.Add(((value >> i) & 1) != 0); }
        Put(4, 4);
        Put(bytes.Length, version < 10 ? 8 : 16);
        foreach (var b in bytes) Put(b, 8);
        Put(0, Math.Min(4, capacity * 8 - bits.Count));
        Put(0, (8 - bits.Count % 8) % 8);
        for (var pad = 0xEC; bits.Count < capacity * 8; pad ^= 0xEC ^ 0x11) Put(pad, 8);
        var data = new byte[capacity];
        for (var i = 0; i < bits.Count; i++) if (bits[i]) data[i / 8] |= (byte)(0x80 >> (i % 8));

        // Split into blocks, then interleave.
        var shortBlocks = blocks - raw % blocks;
        var shortData = raw / blocks - ecc;
        var parts = new List<byte[]>();
        for (int i = 0, at = 0; i < blocks; i++)
        {
            var length = shortData + (i < shortBlocks ? 0 : 1);
            parts.Add(data[at..(at + length)]);
            at += length;
        }
        var checks = parts.Select(p => Ecc(p, ecc)).ToList();
        var stream = new List<byte>();
        for (var i = 0; i <= shortData; i++) stream.AddRange(parts.Where(p => i < p.Length).Select(p => p[i]));
        for (var i = 0; i < ecc; i++) stream.AddRange(checks.Select(c => c[i]));

        var size = version * 4 + 17;
        var dark = new bool[size, size];
        var reserved = Reserved(version);
        void Set(int x, int y, bool on) => dark[y, x] = on;

        for (var i = 0; i < size; i++) { Set(6, i, i % 2 == 0); Set(i, 6, i % 2 == 0); }
        foreach (var (cx, cy) in new[] { (3, 3), (size - 4, 3), (3, size - 4) })
            for (var dy = -4; dy <= 4; dy++)
                for (var dx = -4; dx <= 4; dx++)
                {
                    var d = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    if (cx + dx >= 0 && cx + dx < size && cy + dy >= 0 && cy + dy < size) Set(cx + dx, cy + dy, d is not (2 or 4));
                }
        foreach (var (cx, cy) in Alignments(version))
            for (var dy = -2; dy <= 2; dy++)
                for (var dx = -2; dx <= 2; dx++) Set(cx + dx, cy + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
        if (version >= 7)
        {
            var rem = version;
            for (var i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
            var word = version << 12 | rem;
            for (var i = 0; i < 18; i++)
            {
                var on = ((word >> i) & 1) != 0;
                Set(size - 11 + i % 3, i / 3, on);
                Set(i / 3, size - 11 + i % 3, on);
            }
        }

        var index = 0;
        foreach (var (x, y) in DataModules(size, reserved))
        {
            if (index < stream.Count * 8) Set(x, y, ((stream[index / 8] >> (7 - index % 8)) & 1) != 0);
            index++;
        }

        // Try the eight masks and keep the one a camera reads most easily.
        bool[,]? best = null;
        var bestScore = int.MaxValue;
        for (var mask = 0; mask < 8; mask++)
        {
            var trial = (bool[,])dark.Clone();
            for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                    if (!reserved[y, x] && Masked(mask, x, y)) trial[y, x] = !trial[y, x];
            var format = FormatBits(mask);
            bool Bit(int i) => ((format >> i) & 1) != 0;
            for (var i = 0; i <= 5; i++) trial[i, 8] = Bit(i);
            trial[7, 8] = Bit(6);
            trial[8, 8] = Bit(7);
            trial[8, 7] = Bit(8);
            for (var i = 9; i < 15; i++) trial[8, 14 - i] = Bit(i);
            for (var i = 0; i < 8; i++) trial[8, size - 1 - i] = Bit(i);
            for (var i = 8; i < 15; i++) trial[size - 15 + i, 8] = Bit(i);
            trial[size - 8, 8] = true;
            var score = Penalty(trial);
            if (score < bestScore) (best, bestScore) = (trial, score);
        }
        return best!;
    }

    /// <summary>Format word for level M, which is coded as 00.</summary>
    public static int FormatBits(int mask)
    {
        var rem = mask;
        for (var i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
        return (mask << 10 | rem) ^ 0x5412;
    }

    public static bool Masked(int mask, int x, int y) => mask switch
    {
        0 => (x + y) % 2 == 0, 1 => y % 2 == 0, 2 => x % 3 == 0, 3 => (x + y) % 3 == 0,
        4 => (x / 3 + y / 2) % 2 == 0, 5 => x * y % 2 + x * y % 3 == 0,
        6 => (x * y % 2 + x * y % 3) % 2 == 0, _ => ((x + y) % 2 + x * y % 3) % 2 == 0,
    };

    private static IEnumerable<(int, int)> Alignments(int version)
    {
        if (version < 2) yield break;
        var count = version / 7 + 2;
        var step = (version * 8 + count * 3 + 5) / (count * 4 - 4) * 2;
        var at = new int[count];
        at[0] = 6;
        for (int i = count - 1, pos = version * 4 + 10; i >= 1; i--, pos -= step) at[i] = pos;
        for (var i = 0; i < count; i++)
            for (var j = 0; j < count; j++)
                if (!(i == 0 && j == 0 || i == 0 && j == count - 1 || i == count - 1 && j == 0))
                    yield return (at[i], at[j]);
    }

    /// <summary>Modules that carry patterns and format words, not data.</summary>
    public static bool[,] Reserved(int version)
    {
        var size = version * 4 + 17;
        var r = new bool[size, size];
        void Block(int x, int y, int w, int h)
        {
            for (var dy = 0; dy < h; dy++)
                for (var dx = 0; dx < w; dx++) r[y + dy, x + dx] = true;
        }
        Block(6, 0, 1, size);
        Block(0, 6, size, 1);
        Block(0, 0, 9, 9);
        Block(size - 8, 0, 8, 9);
        Block(0, size - 8, 9, 8);
        foreach (var (x, y) in Alignments(version)) Block(x - 2, y - 2, 5, 5);
        if (version >= 7) { Block(size - 11, 0, 3, 6); Block(0, size - 11, 6, 3); }
        return r;
    }

    /// <summary>Data modules in the order they are filled: two-column strips from the right, up and down.</summary>
    public static IEnumerable<(int X, int Y)> DataModules(int size, bool[,] reserved)
    {
        for (var right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (var v = 0; v < size; v++)
                for (var j = 0; j < 2; j++)
                {
                    var x = right - j;
                    var y = ((right + 1) & 2) == 0 ? size - 1 - v : v;
                    if (!reserved[y, x]) yield return (x, y);
                }
        }
    }

    private static int Penalty(bool[,] m)
    {
        var size = m.GetLength(0);
        var score = 0;
        var dark = 0;
        for (var line = 0; line < size * 2; line++)
        {
            var text = new char[size];
            for (var i = 0; i < size; i++) text[i] = (line < size ? m[line, i] : m[i, line - size]) ? '1' : '0';
            var run = 1;
            for (var i = 1; i <= size; i++)
            {
                if (i < size && text[i] == text[i - 1]) { run++; continue; }
                if (run >= 5) score += run - 2;
                run = 1;
            }
            // Shapes that look like a finder pattern.
            var s = "0000" + new string(text) + "0000";
            for (var i = 0; i + 11 <= s.Length; i++)
                if (s.Substring(i, 11) is "10111010000" or "00001011101") score += 40;
        }
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                if (m[y, x]) dark++;
                if (x + 1 < size && y + 1 < size && m[y, x] == m[y, x + 1] && m[y, x] == m[y + 1, x] && m[y, x] == m[y + 1, x + 1]) score += 3;
            }
        return score + Math.Abs(dark * 20 - size * size * 10) / (size * size) * 10;
    }
}
