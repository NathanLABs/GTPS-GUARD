using System.Buffers;
using System.Numerics;

namespace GtpsGuard.Storage;

// kode 9 sampai 16 bit. lebarnya dihitung dari jumlah kode sejak reset, jadi dua sisi pasti sama
internal static class Lzw
{
    private const int Reset = 256;
    private const int End = 257;
    private const int LargestCode = ushort.MaxValue;

    public static byte[] Compress(ReadOnlySpan<byte> data)
    {
        var output = new BitWriter();
        var codes = new Dictionary<int, int>();
        var written = 0;
        var current = -1;
        foreach (var value in data)
        {
            if (current < 0)
            {
                current = value;
                continue;
            }

            if (codes.TryGetValue(current << 8 | value, out var longer))
            {
                current = longer;
                continue;
            }

            output.Write(current, WidthAfter(written++));
            codes[current << 8 | value] = End + written;
            current = value;
            if (End + written < LargestCode)
                continue;

            output.Write(Reset, WidthAfter(written));
            codes.Clear();
            written = 0;
        }

        if (current >= 0)
            output.Write(current, WidthAfter(written++));
        output.Write(End, WidthAfter(written));
        return output.ToArray();
    }

    public static byte[] Decompress(ReadOnlySpan<byte> data, int limit)
    {
        var input = new BitReader(data);
        var output = new ArrayBufferWriter<byte>();
        var parents = new int[LargestCode + 1];
        var endings = new byte[LargestCode + 1];
        var reversed = new byte[LargestCode + 1];
        var read = 0;
        var before = -1;
        while (true)
        {
            var code = input.Read(WidthAfter(read));
            if (code == End)
                return output.WrittenSpan.ToArray();

            if (code == Reset)
            {
                read = 0;
                before = -1;
                continue;
            }

            // kode yang paling baru belum lengkap, huruf terakhirnya sama dengan huruf pertamanya
            var newest = End + read;
            if (code > newest || newest > LargestCode || (code == newest && before < 0))
                throw new InvalidDataException("Data LZW rusak");

            var length = 0;
            for (var c = code == newest && code > End ? before : code; ; c = parents[c])
            {
                if (c < Reset)
                {
                    reversed[length++] = (byte)c;
                    break;
                }

                reversed[length++] = endings[c];
            }

            var first = reversed[length - 1];
            var total = length + (code == newest && code > End ? 1 : 0);
            if (output.WrittenCount + total > limit)
                throw new InvalidDataException("Hasilnya lebih besar dari batas");

            var target = output.GetSpan(total);
            for (var i = 0; i < length; i++)
                target[i] = reversed[length - 1 - i];
            if (total > length)
                target[length] = first;
            output.Advance(total);

            if (before >= 0)
                (parents[newest], endings[newest]) = (before, first);
            before = code;
            read++;
        }
    }

    private static int WidthAfter(int codes) => BitOperations.Log2((uint)(End + codes)) + 1;

    private sealed class BitWriter
    {
        private readonly ArrayBufferWriter<byte> _bytes = new();
        private ulong _bits;
        private int _count;

        public void Write(int code, int width)
        {
            _bits |= (ulong)code << _count;
            _count += width;
            for (; _count >= 8; _count -= 8, _bits >>= 8)
                Append((byte)_bits);
        }

        public byte[] ToArray()
        {
            if (_count > 0)
                Append((byte)_bits);
            return _bytes.WrittenSpan.ToArray();
        }

        private void Append(byte value)
        {
            _bytes.GetSpan(1)[0] = value;
            _bytes.Advance(1);
        }
    }

    private ref struct BitReader(ReadOnlySpan<byte> bytes)
    {
        private readonly ReadOnlySpan<byte> _bytes = bytes;
        private ulong _bits;
        private int _count;
        private int _next;

        public int Read(int width)
        {
            for (; _count < width; _count += 8)
            {
                if (_next == _bytes.Length)
                    throw new InvalidDataException("Data LZW terpotong");
                _bits |= (ulong)_bytes[_next++] << _count;
            }

            var code = (int)(_bits & ((1UL << width) - 1));
            _bits >>= width;
            _count -= width;
            return code;
        }
    }
}
