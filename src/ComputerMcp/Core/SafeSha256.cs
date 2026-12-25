using System.Buffers.Binary;
using System.Buffers;
using System.Numerics;
using System.Security.Cryptography;

namespace ComputerMcp.Core;

/// <summary>
/// Cross-platform SHA-256 and HMAC-SHA256 helper.
/// Uses OS/hardware-accelerated <see cref="SHA256"/> on Windows, Linux, and macOS,
/// and switches to a pure-managed FIPS 180-4 implementation on Android (linux-bionic),
/// where system <c>libssl.so</c> is BoringSSL and lacks OpenSSL symbols required by
/// <c>libSystem.Security.Cryptography.Native.OpenSsl.so</c>.
/// </summary>
public static class SafeSha256
{
    private static readonly bool PreferManaged =
        OperatingSystem.IsAndroid()
        || (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS() && File.Exists("/system/build.prop"));

    private static readonly uint[] K =
    [
        0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5,
        0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174,
        0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
        0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967,
        0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
        0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
        0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
        0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2,
    ];

    public static byte[] HashData(ReadOnlySpan<byte> source) =>
        PreferManaged ? ComputeManaged(source) : SHA256.HashData(source);

    public static byte[] HashData(byte[] source) =>
        PreferManaged ? ComputeManaged(source) : SHA256.HashData(source);

    public static byte[] HashData(Stream source) =>
        PreferManaged ? ComputeManaged(source) : SHA256.HashData(source);

    public static byte[] HmacHashData(ReadOnlySpan<byte> key, ReadOnlySpan<byte> source) =>
        PreferManaged ? ComputeManagedHmac(key, source) : HMACSHA256.HashData(key, source);

    internal static byte[] ComputeManaged(ReadOnlySpan<byte> source)
    {
        var state = new ManagedSha256State();
        state.Append(source);
        return state.Finish();
    }

    internal static byte[] ComputeManaged(Stream source)
    {
        var state = new ManagedSha256State();
        byte[] buffer = ArrayPool<byte>.Shared.Rent(65536);
        try
        {
            int read;
            while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
            {
                state.Append(buffer.AsSpan(0, read));
            }
            return state.Finish();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    internal static byte[] ComputeManagedHmac(ReadOnlySpan<byte> key, ReadOnlySpan<byte> source)
    {
        Span<byte> keyBlock = stackalloc byte[64];
        Span<byte> innerPad = stackalloc byte[64];
        Span<byte> outerPad = stackalloc byte[64];
        try
        {
            keyBlock.Clear();
            if (key.Length > 64)
            {
                ComputeManaged(key).CopyTo(keyBlock);
            }
            else
            {
                key.CopyTo(keyBlock);
            }

            for (int i = 0; i < 64; i++)
            {
                innerPad[i] = (byte)(keyBlock[i] ^ 0x36);
                outerPad[i] = (byte)(keyBlock[i] ^ 0x5c);
            }

            var inner = new ManagedSha256State();
            inner.Append(innerPad);
            inner.Append(source);
            byte[] innerHash = inner.Finish();

            var outer = new ManagedSha256State();
            outer.Append(outerPad);
            outer.Append(innerHash);
            return outer.Finish();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(keyBlock);
            CryptographicOperations.ZeroMemory(innerPad);
            CryptographicOperations.ZeroMemory(outerPad);
        }
    }

    private struct ManagedSha256State
    {
        private uint _h0, _h1, _h2, _h3, _h4, _h5, _h6, _h7;
        private readonly byte[] _block;
        private int _blockOffset;
        private ulong _totalBytes;

        public ManagedSha256State()
        {
            _h0 = 0x6a09e667;
            _h1 = 0xbb67ae85;
            _h2 = 0x3c6ef372;
            _h3 = 0xa54ff53a;
            _h4 = 0x510e527f;
            _h5 = 0x9b05688c;
            _h6 = 0x1f83d9ab;
            _h7 = 0x5be0cd19;
            _block = new byte[64];
            _blockOffset = 0;
            _totalBytes = 0;
        }

        public void Append(ReadOnlySpan<byte> data)
        {
            _totalBytes += (ulong)data.Length;
            int offset = 0;

            if (_blockOffset > 0)
            {
                int need = 64 - _blockOffset;
                int copy = Math.Min(need, data.Length);
                data.Slice(0, copy).CopyTo(_block.AsSpan(_blockOffset));
                _blockOffset += copy;
                offset += copy;
                if (_blockOffset == 64)
                {
                    Compress(_block);
                    _blockOffset = 0;
                }
            }

            while (data.Length - offset >= 64)
            {
                Compress(data.Slice(offset, 64));
                offset += 64;
            }

            int remaining = data.Length - offset;
            if (remaining > 0)
            {
                data.Slice(offset, remaining).CopyTo(_block.AsSpan(0));
                _blockOffset = remaining;
            }
        }

        public byte[] Finish()
        {
            ulong totalBits = _totalBytes * 8UL;
            _block[_blockOffset++] = 0x80;

            if (_blockOffset > 56)
            {
                _block.AsSpan(_blockOffset).Clear();
                Compress(_block);
                _blockOffset = 0;
            }

            _block.AsSpan(_blockOffset, 56 - _blockOffset).Clear();
            BinaryPrimitives.WriteUInt64BigEndian(_block.AsSpan(56, 8), totalBits);
            Compress(_block);

            byte[] result = new byte[32];
            BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(0, 4), _h0);
            BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(4, 4), _h1);
            BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(8, 4), _h2);
            BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(12, 4), _h3);
            BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(16, 4), _h4);
            BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(20, 4), _h5);
            BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(24, 4), _h6);
            BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(28, 4), _h7);
            return result;
        }

        private void Compress(ReadOnlySpan<byte> block)
        {
            unchecked
            {
                Span<uint> w = stackalloc uint[64];
                for (int i = 0; i < 16; i++)
                {
                    w[i] = BinaryPrimitives.ReadUInt32BigEndian(block.Slice(i * 4, 4));
                }
                for (int i = 16; i < 64; i++)
                {
                    uint s0 = BitOperations.RotateRight(w[i - 15], 7)
                            ^ BitOperations.RotateRight(w[i - 15], 18)
                            ^ (w[i - 15] >> 3);
                    uint s1 = BitOperations.RotateRight(w[i - 2], 17)
                            ^ BitOperations.RotateRight(w[i - 2], 19)
                            ^ (w[i - 2] >> 10);
                    w[i] = w[i - 16] + s0 + w[i - 7] + s1;
                }

                uint a = _h0, b = _h1, c = _h2, d = _h3, e = _h4, f = _h5, g = _h6, h = _h7;
                for (int i = 0; i < 64; i++)
                {
                    uint s1 = BitOperations.RotateRight(e, 6) ^ BitOperations.RotateRight(e, 11) ^ BitOperations.RotateRight(e, 25);
                    uint ch = (e & f) ^ ((~e) & g);
                    uint temp1 = h + s1 + ch + K[i] + w[i];
                    uint s0 = BitOperations.RotateRight(a, 2) ^ BitOperations.RotateRight(a, 13) ^ BitOperations.RotateRight(a, 22);
                    uint maj = (a & b) ^ (a & c) ^ (b & c);
                    uint temp2 = s0 + maj;

                    h = g;
                    g = f;
                    f = e;
                    e = d + temp1;
                    d = c;
                    c = b;
                    b = a;
                    a = temp1 + temp2;
                }

                _h0 += a;
                _h1 += b;
                _h2 += c;
                _h3 += d;
                _h4 += e;
                _h5 += f;
                _h6 += g;
                _h7 += h;
            }
        }
    }
}
