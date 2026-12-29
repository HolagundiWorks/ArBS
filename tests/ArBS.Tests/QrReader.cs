using System.Text;
using ArBS.Core;

/// <summary>Reads a clean module matrix back: format word, mask, interleaving, error check, byte data.</summary>
internal static class QrReader
{
    public static string Read(bool[,] m)
    {
        var size = m.GetLength(0);
        var version = (size - 17) / 4;
        var format = 0;
        for (var i = 0; i < 15; i++)
        {
            var bit = i <= 5 ? m[i, 8] : i == 6 ? m[7, 8] : i == 7 ? m[8, 8] : i == 8 ? m[8, 7] : m[8, 14 - i];
            if (bit) format |= 1 << i;
        }
        var mask = Enumerable.Range(0, 8).Single(k => Qr.FormatBits(k) == format);
        var bits = Qr.DataModules(size, Qr.Reserved(version)).Select(p => m[p.Y, p.X] ^ Qr.Masked(mask, p.X, p.Y)).ToList();
        var stream = new byte[bits.Count / 8];
        for (var i = 0; i < stream.Length * 8; i++) if (bits[i]) stream[i / 8] |= (byte)(0x80 >> (i % 8));

        int[] eccs = [10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26, 26, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28],
            counts = [1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16, 17, 17, 18, 20, 21, 23, 25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49];
        int ecc = eccs[version - 1], blocks = counts[version - 1];
        var shortBlocks = blocks - stream.Length % blocks;
        var shortData = stream.Length / blocks - ecc;
        var data = Enumerable.Range(0, blocks).Select(_ => new List<byte>()).ToArray();
        var at = 0;
        for (var i = 0; i <= shortData; i++)
            for (var b = 0; b < blocks; b++)
                if (i < shortData || b >= shortBlocks) data[b].Add(stream[at++]);
        for (var i = 0; i < ecc; i++)
            for (var b = 0; b < blocks; b++)
                if (Qr.Ecc([.. data[b].Take(shortData + (b < shortBlocks ? 0 : 1))], ecc)[i] != stream[at++]) return "(error check failed)";

        var all = data.SelectMany(d => d).ToArray();
        int Take(ref int from, int count)
        {
            var v = 0;
            for (var i = 0; i < count; i++, from++) v = v << 1 | ((all[from / 8] >> (7 - from % 8)) & 1);
            return v;
        }
        var pos = 0;
        if (Take(ref pos, 4) != 4) return "(not byte mode)";
        var length = Take(ref pos, version < 10 ? 8 : 16);
        var bytes = new byte[length];
        for (var i = 0; i < length; i++) bytes[i] = (byte)Take(ref pos, 8);
        return Encoding.UTF8.GetString(bytes);
    }
}
