using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;

namespace RemoteInput
{
    internal static class QrCode
    {
        private struct VersionSpec
        {
            internal int DataBytes;
            internal int EcPerBlock;
            internal int Group1Blocks;
            internal int Group1Data;
            internal int Group2Blocks;
            internal int Group2Data;
            internal int[] Alignments;

            internal VersionSpec(int dataBytes, int ecPerBlock, int g1Blocks, int g1Data, int g2Blocks, int g2Data, int[] alignments)
            {
                DataBytes = dataBytes;
                EcPerBlock = ecPerBlock;
                Group1Blocks = g1Blocks;
                Group1Data = g1Data;
                Group2Blocks = g2Blocks;
                Group2Data = g2Data;
                Alignments = alignments;
            }
        }

        private static readonly VersionSpec[] Specs =
        {
            new VersionSpec(0, 0, 0, 0, 0, 0, new int[0]),
            new VersionSpec(19, 7, 1, 19, 0, 0, new int[0]),
            new VersionSpec(34, 10, 1, 34, 0, 0, new[] { 6, 18 }),
            new VersionSpec(55, 15, 1, 55, 0, 0, new[] { 6, 22 }),
            new VersionSpec(80, 20, 1, 80, 0, 0, new[] { 6, 26 }),
            new VersionSpec(108, 26, 1, 108, 0, 0, new[] { 6, 30 }),
            new VersionSpec(136, 18, 2, 68, 0, 0, new[] { 6, 34 }),
            new VersionSpec(156, 20, 2, 78, 0, 0, new[] { 6, 22, 38 }),
            new VersionSpec(194, 24, 2, 97, 0, 0, new[] { 6, 24, 42 }),
            new VersionSpec(232, 30, 2, 116, 0, 0, new[] { 6, 26, 46 }),
            new VersionSpec(274, 18, 2, 68, 2, 69, new[] { 6, 28, 50 }),
            new VersionSpec(324, 20, 4, 81, 0, 0, new[] { 6, 30, 54 }),
            new VersionSpec(370, 24, 2, 92, 2, 93, new[] { 6, 32, 58 }),
            new VersionSpec(428, 26, 4, 107, 0, 0, new[] { 6, 34, 62 }),
            new VersionSpec(461, 30, 3, 115, 1, 116, new[] { 6, 26, 46, 66 }),
        };

        internal static Bitmap RenderBitmap(string text, int scale, int quietZone)
        {
            bool[,] modules = Encode(text);
            int size = modules.GetLength(0);
            int total = (size + quietZone * 2) * scale;
            var bmp = new Bitmap(total, total);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                using (var brush = new SolidBrush(Color.Black))
                {
                    for (int r = 0; r < size; r++)
                    {
                        for (int c = 0; c < size; c++)
                        {
                            if (modules[r, c])
                                g.FillRectangle(brush, (c + quietZone) * scale, (r + quietZone) * scale, scale, scale);
                        }
                    }
                }
            }
            return bmp;
        }

        internal static bool[,] Encode(string text)
        {
            byte[] data = Encoding.UTF8.GetBytes(text ?? "");
            int version = SelectVersion(data.Length);
            VersionSpec spec = Specs[version];
            byte[] codewords = BuildCodewords(data, version, spec);

            int size = version * 4 + 17;
            bool[,] isFunction = new bool[size, size];
            bool[,] baseModules = new bool[size, size];
            DrawFunctionPatterns(baseModules, isFunction, version, spec);
            PlaceDataBits(baseModules, isFunction, codewords);

            int bestPenalty = Int32.MaxValue;
            bool[,] bestMatrix = null;
            for (int mask = 0; mask < 8; mask++)
            {
                bool[,] candidate = (bool[,])baseModules.Clone();
                ApplyMask(candidate, isFunction, mask);
                DrawFormatInfo(candidate, mask);
                if (version >= 7)
                    DrawVersionInfo(candidate, version);
                int penalty = ComputePenalty(candidate);
                if (penalty < bestPenalty)
                {
                    bestPenalty = penalty;
                    bestMatrix = candidate;
                }
            }
            return bestMatrix ?? baseModules;
        }

        private static int SelectVersion(int byteLength)
        {
            for (int v = 1; v < Specs.Length; v++)
            {
                int countBits = v <= 9 ? 8 : 16;
                int capacityBits = Specs[v].DataBytes * 8;
                if (4 + countBits + byteLength * 8 <= capacityBits)
                    return v;
            }
            throw new InvalidOperationException("QR payload too long.");
        }

        private static byte[] BuildCodewords(byte[] data, int version, VersionSpec spec)
        {
            var bits = new List<bool>(spec.DataBytes * 8);
            AppendBits(bits, 0x4, 4); // Byte mode
            AppendBits(bits, data.Length, version <= 9 ? 8 : 16);
            for (int i = 0; i < data.Length; i++)
                AppendBits(bits, data[i], 8);
            int capacityBits = spec.DataBytes * 8;
            int terminator = Math.Min(4, capacityBits - bits.Count);
            AppendBits(bits, 0, terminator);
            while (bits.Count % 8 != 0)
                bits.Add(false);

            byte[] raw = new byte[spec.DataBytes];
            int idx = 0;
            for (int i = 0; i < bits.Count; i += 8)
            {
                int b = 0;
                for (int j = 0; j < 8; j++)
                    b = (b << 1) | (bits[i + j] ? 1 : 0);
                raw[idx++] = (byte)b;
            }
            byte pad = 0xEC;
            while (idx < raw.Length)
            {
                raw[idx++] = pad;
                pad = pad == 0xEC ? (byte)0x11 : (byte)0xEC;
            }

            int totalBlocks = spec.Group1Blocks + spec.Group2Blocks;
            var dataBlocks = new byte[totalBlocks][];
            var ecBlocks = new byte[totalBlocks][];
            byte[] gen = ReedSolomonGenerator(spec.EcPerBlock);
            int offset = 0;
            for (int b = 0; b < totalBlocks; b++)
            {
                int len = b < spec.Group1Blocks ? spec.Group1Data : spec.Group2Data;
                byte[] block = new byte[len];
                Buffer.BlockCopy(raw, offset, block, 0, len);
                offset += len;
                dataBlocks[b] = block;
                ecBlocks[b] = ReedSolomonRemainder(block, gen);
            }

            var result = new List<byte>(spec.DataBytes + totalBlocks * spec.EcPerBlock);
            int maxDataLen = Math.Max(spec.Group1Data, spec.Group2Data);
            for (int i = 0; i < maxDataLen; i++)
            {
                for (int b = 0; b < totalBlocks; b++)
                {
                    if (i < dataBlocks[b].Length)
                        result.Add(dataBlocks[b][i]);
                }
            }
            for (int i = 0; i < spec.EcPerBlock; i++)
            {
                for (int b = 0; b < totalBlocks; b++)
                    result.Add(ecBlocks[b][i]);
            }
            return result.ToArray();
        }

        private static void AppendBits(List<bool> bits, int value, int count)
        {
            for (int i = count - 1; i >= 0; i--)
                bits.Add(((value >> i) & 1) != 0);
        }

        private static byte GfMultiply(byte x, byte y)
        {
            int z = 0;
            for (int i = 7; i >= 0; i--)
            {
                z = (z << 1) ^ ((z >> 7) * 0x11D);
                z ^= ((y >> i) & 1) * x;
            }
            return (byte)z;
        }

        private static byte[] ReedSolomonGenerator(int degree)
        {
            byte[] poly = new byte[degree];
            poly[degree - 1] = 1;
            byte root = 1;
            for (int i = 0; i < degree; i++)
            {
                for (int j = 0; j < degree; j++)
                {
                    poly[j] = GfMultiply(poly[j], root);
                    if (j + 1 < degree)
                        poly[j] ^= poly[j + 1];
                }
                root = GfMultiply(root, 0x02);
            }
            return poly;
        }

        private static byte[] ReedSolomonRemainder(byte[] data, byte[] generator)
        {
            byte[] rem = new byte[generator.Length];
            for (int i = 0; i < data.Length; i++)
            {
                byte factor = (byte)(data[i] ^ rem[0]);
                Buffer.BlockCopy(rem, 1, rem, 0, rem.Length - 1);
                rem[rem.Length - 1] = 0;
                for (int j = 0; j < generator.Length; j++)
                    rem[j] ^= GfMultiply(generator[j], factor);
            }
            return rem;
        }

        private static void SetFunction(bool[,] m, bool[,] fn, int r, int c, bool dark)
        {
            m[r, c] = dark;
            fn[r, c] = true;
        }

        private static void DrawFunctionPatterns(bool[,] m, bool[,] fn, int version, VersionSpec spec)
        {
            int size = m.GetLength(0);
            for (int i = 0; i < size; i++)
            {
                SetFunction(m, fn, 6, i, i % 2 == 0);
                SetFunction(m, fn, i, 6, i % 2 == 0);
            }
            DrawFinder(m, fn, 3, 3);
            DrawFinder(m, fn, 3, size - 4);
            DrawFinder(m, fn, size - 4, 3);

            int[] align = spec.Alignments;
            for (int i = 0; i < align.Length; i++)
            {
                for (int j = 0; j < align.Length; j++)
                {
                    if ((i == 0 && j == 0) || (i == 0 && j == align.Length - 1) || (i == align.Length - 1 && j == 0))
                        continue;
                    DrawAlignment(m, fn, align[i], align[j]);
                }
            }

            // Reserve format info & dark module.
            for (int i = 0; i <= 8; i++)
            {
                if (i != 6)
                {
                    fn[8, i] = true;
                    fn[i, 8] = true;
                }
            }
            for (int i = 0; i < 8; i++)
            {
                fn[8, size - 1 - i] = true;
                fn[size - 1 - i, 8] = true;
            }
            SetFunction(m, fn, 4 * version + 9, 8, true);

            if (version >= 7)
            {
                for (int i = 0; i < 6; i++)
                {
                    for (int j = 0; j < 3; j++)
                    {
                        fn[i, size - 11 + j] = true;
                        fn[size - 11 + j, i] = true;
                    }
                }
            }
        }

        private static void DrawFinder(bool[,] m, bool[,] fn, int cr, int cc)
        {
            int size = m.GetLength(0);
            for (int dr = -4; dr <= 4; dr++)
            {
                for (int dc = -4; dc <= 4; dc++)
                {
                    int r = cr + dr;
                    int c = cc + dc;
                    if (r < 0 || r >= size || c < 0 || c >= size)
                        continue;
                    int dist = Math.Max(Math.Abs(dr), Math.Abs(dc));
                    SetFunction(m, fn, r, c, dist != 2 && dist != 4);
                }
            }
        }

        private static void DrawAlignment(bool[,] m, bool[,] fn, int cr, int cc)
        {
            for (int dr = -2; dr <= 2; dr++)
            {
                for (int dc = -2; dc <= 2; dc++)
                {
                    int dist = Math.Max(Math.Abs(dr), Math.Abs(dc));
                    SetFunction(m, fn, cr + dr, cc + dc, dist != 1);
                }
            }
        }

        private static void PlaceDataBits(bool[,] m, bool[,] fn, byte[] codewords)
        {
            int size = m.GetLength(0);
            int bitIndex = 0;
            int totalBits = codewords.Length * 8;
            bool upward = true;
            for (int right = size - 1; right >= 1; right -= 2)
            {
                if (right == 6)
                    right = 5;
                for (int vert = 0; vert < size; vert++)
                {
                    int r = upward ? (size - 1 - vert) : vert;
                    for (int j = 0; j < 2; j++)
                    {
                        int c = right - j;
                        if (fn[r, c])
                            continue;
                        bool dark = false;
                        if (bitIndex < totalBits)
                            dark = ((codewords[bitIndex >> 3] >> (7 - (bitIndex & 7))) & 1) != 0;
                        m[r, c] = dark;
                        bitIndex++;
                    }
                }
                upward = !upward;
            }
        }

        private static void ApplyMask(bool[,] m, bool[,] fn, int mask)
        {
            int size = m.GetLength(0);
            for (int r = 0; r < size; r++)
            {
                for (int c = 0; c < size; c++)
                {
                    if (fn[r, c])
                        continue;
                    bool invert = false;
                    switch (mask)
                    {
                        case 0: invert = (r + c) % 2 == 0; break;
                        case 1: invert = r % 2 == 0; break;
                        case 2: invert = c % 3 == 0; break;
                        case 3: invert = (r + c) % 3 == 0; break;
                        case 4: invert = (r / 2 + c / 3) % 2 == 0; break;
                        case 5: invert = (r * c) % 2 + (r * c) % 3 == 0; break;
                        case 6: invert = ((r * c) % 2 + (r * c) % 3) % 2 == 0; break;
                        case 7: invert = ((r + c) % 2 + (r * c) % 3) % 2 == 0; break;
                    }
                    if (invert)
                        m[r, c] = !m[r, c];
                }
            }
        }

        private static void DrawFormatInfo(bool[,] m, int mask)
        {
            int size = m.GetLength(0);
            int data = (1 << 3) | mask; // ECC Level L = 01
            int rem = data;
            for (int i = 0; i < 10; i++)
                rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            int bits = ((data << 10) | rem) ^ 0x5412;

            for (int i = 0; i <= 5; i++)
                m[8, i] = ((bits >> (14 - i)) & 1) != 0;
            m[8, 7] = ((bits >> 8) & 1) != 0;
            m[8, 8] = ((bits >> 7) & 1) != 0;
            m[7, 8] = ((bits >> 6) & 1) != 0;
            for (int i = 9; i < 15; i++)
                m[14 - i, 8] = ((bits >> (14 - i)) & 1) != 0;

            for (int i = 0; i < 7; i++)
                m[size - 1 - i, 8] = ((bits >> (14 - i)) & 1) != 0;
            for (int i = 7; i < 15; i++)
                m[8, size - 15 + i] = ((bits >> (14 - i)) & 1) != 0;
        }

        private static void DrawVersionInfo(bool[,] m, int version)
        {
            int size = m.GetLength(0);
            int rem = version;
            for (int i = 0; i < 12; i++)
                rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
            int bits = (version << 12) | rem;
            for (int i = 0; i < 18; i++)
            {
                bool dark = ((bits >> i) & 1) != 0;
                int a = size - 11 + (i % 3);
                int b = i / 3;
                m[a, b] = dark;
                m[b, a] = dark;
            }
        }

        private static int ComputePenalty(bool[,] m)
        {
            int size = m.GetLength(0);
            int penalty = 0;
            int darkCount = 0;
            for (int r = 0; r < size; r++)
            {
                bool prev = m[r, 0];
                int run = 1;
                if (prev) darkCount++;
                for (int c = 1; c < size; c++)
                {
                    if (m[r, c]) darkCount++;
                    if (m[r, c] == prev)
                    {
                        run++;
                        if (run == 5) penalty += 3;
                        else if (run > 5) penalty += 1;
                    }
                    else
                    {
                        prev = m[r, c];
                        run = 1;
                    }
                }
            }
            for (int c = 0; c < size; c++)
            {
                bool prev = m[0, c];
                int run = 1;
                for (int r = 1; r < size; r++)
                {
                    if (m[r, c] == prev)
                    {
                        run++;
                        if (run == 5) penalty += 3;
                        else if (run > 5) penalty += 1;
                    }
                    else
                    {
                        prev = m[r, c];
                        run = 1;
                    }
                }
            }
            for (int r = 0; r < size - 1; r++)
            {
                for (int c = 0; c < size - 1; c++)
                {
                    bool v = m[r, c];
                    if (v == m[r, c + 1] && v == m[r + 1, c] && v == m[r + 1, c + 1])
                        penalty += 3;
                }
            }
            int total = size * size;
            int k = Math.Abs(darkCount * 20 - total * 10) / total;
            penalty += k * 10;
            return penalty;
        }
    }
}
