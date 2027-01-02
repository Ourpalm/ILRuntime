using System;
using System.IO;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Runtime.ExceptionServices;

namespace ILRuntime
{
    internal sealed class IlcProtection
    {
        internal const int TagSize = 32;
        readonly byte[] encryption;
        readonly byte[] authentication;
        static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        internal static IlcProtection Create(byte[] key)
        {
#if ILRUNTIME_HARDENED
            return CreateProtected(key);
#else
            if (key != null)
#if DEBUG
                throw new NotSupportedException("This build accepts only plain ILRN");
#else
                throw new NotSupportedException();
#endif
            return null;
#endif
        }

        internal static IlcProtection CreateProtected(byte[] key)
        {
            if (key == null || key.Length != 32)
#if DEBUG
                throw new ArgumentException("ILRN requires a 32-byte metadata key");
#else
                throw new ArgumentException();
#endif
            return new IlcProtection(key);
        }

        // HKDF-SHA256, one 32-byte block for each distinct purpose (RFC 5869).
        IlcProtection(byte[] key)
        {
            using var extract = new HMACSHA256(Encoding.ASCII.GetBytes("ILRN-v2"));
            using var expand = new HMACSHA256(extract.ComputeHash(key));
            encryption = expand.ComputeHash(Encoding.ASCII.GetBytes("AES-256-CBC\u0001"));
            authentication = expand.ComputeHash(Encoding.ASCII.GetBytes("HMAC-SHA256\u0001"));
        }

        internal byte[] Authenticate(byte[] data, int length)
        {
            using var mac = new HMACSHA256(authentication);
            return mac.ComputeHash(data, 0, length);
        }

        internal long Verify(BinaryReader input)
        {
            var stream = input.BaseStream;
            long start = stream.Position;
            long end = stream.Length - TagSize;
            if (end - start < 32) throw new EndOfStreamException();
            var prefix = input.ReadBytes(16);
            if (prefix.Length < 16) throw new EndOfStreamException();
            if (BinaryPrimitives.ReadUInt32LittleEndian(prefix) != 0x4e524c49 ||
                BinaryPrimitives.ReadUInt16LittleEndian(prefix.AsSpan(4)) != 2 || (prefix[11] & 0x80) == 0)
#if DEBUG
                throw new NotSupportedException("Expected protected ILRN v2");
#else
                throw new NotSupportedException();
#endif
            using var mac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, authentication);
            mac.AppendData(prefix);
            var buffer = new byte[16384];
            while (stream.Position < end)
            {
                int n = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, end - stream.Position));
                if (n == 0) throw new EndOfStreamException();
                mac.AppendData(buffer, 0, n);
            }
            if (!CryptographicOperations.FixedTimeEquals(mac.GetHashAndReset(), input.ReadBytes(TagSize)))
#if DEBUG
                throw new CryptographicException("ILRN authentication failed");
#else
                throw new CryptographicException();
#endif
            stream.Position = start;
            return end;
        }

        static Aes Cipher(byte[] key)
        {
            var aes = Aes.Create();
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            aes.Key = key;
            return aes;
        }

        internal byte[] Encrypt(byte[] data, int offset, int length)
        {
            using var aes = Cipher(encryption);
            aes.GenerateIV();
            using var transform = aes.CreateEncryptor();
            var cipher = transform.TransformFinalBlock(data, offset, length);
            var result = new byte[16 + cipher.Length];
            aes.IV.CopyTo(result, 0);
            cipher.CopyTo(result, 16);
            return result;
        }

        ICryptoTransform decryptor;
        SpinLock decodeLock = new SpinLock(false);
        byte[] scratch = Array.Empty<byte>();

        internal SectionStream DecryptSection(Stream source, int length, int decoded)
        {
            using var aes = Cipher(encryption);
            var section = new SectionStream(source, length);
            var iv = new byte[16];
            section.Read(iv, 0, iv.Length);
            var crypto = new CryptoStream(section, aes.CreateDecryptor(encryption, iv), CryptoStreamMode.Read);
            return new SectionStream(crypto, decoded, true);
        }

        int Decode(byte[] input, int offset, int length, byte[] output)
        {
            if (length < 32 || length % 16 != 0)
#if DEBUG
                throw new InvalidDataException("Invalid CBC record");
#else
                throw new InvalidDataException();
#endif
            if (decryptor == null)
            {
                using var aes = Cipher(encryption);
                aes.Padding = PaddingMode.None;
                decryptor = aes.CreateDecryptor(encryption, new byte[16]);
            }
            // Feed the record IV as the first CBC block. Its output is discarded:
            // the following block chains from this IV, independent of the previous record.
            if (decryptor.TransformBlock(input, offset, length, output, 0) != length)
                throw new CryptographicException();
            // Verify PKCS7 after file authentication, without allocating a final block.
            int padding = output[length - 1];
            if (padding < 1 || padding > 16) throw new CryptographicException();
            for (int i = length - padding; i < length; i++)
                if (output[i] != padding) throw new CryptographicException();
            return length - 16 - padding;
        }

        readonly Dictionary<string, int> written = new Dictionary<string, int>(StringComparer.Ordinal);
        // Only the parser grows these arrays, before the pool is published.
        struct Record
        {
            internal int Offset, Length;
            internal object Text, Blob;
        }
        Record[] records = Array.Empty<Record>();
        byte[] data = Array.Empty<byte>();
        int count, used;
        internal int[] Literals;

        internal void WriteString(BinaryWriter writer, string value) => WriteRecord(writer, Utf8.GetBytes(value));

        internal void WriteRecord(BinaryWriter writer, byte[] bytes)
        {
            string key = Convert.ToBase64String(bytes);
            if (written.TryGetValue(key, out var index))
            {
                writer.WriteNumber(checked(index * 2 + 1));
                return;
            }
            written.Add(key, written.Count);
            var cipher = Encrypt(bytes, 0, bytes.Length);
            // Even tags encode the ciphertext length in 16-byte blocks.
            writer.WriteNumber(cipher.Length / 8);
            writer.Write(cipher);
        }

        internal int ReadRecord(BinaryReader reader)
        {
            int tag = reader.ReadNumber();
            if ((tag & 1) != 0)
            {
                if ((tag >> 1) >= count)
#if DEBUG
                    throw new InvalidDataException("Unknown encrypted record");
#else
                    throw new InvalidDataException();
#endif
                return tag >> 1;
            }
            if (tag > int.MaxValue / 8) throw new InvalidDataException();
            int size = tag * 8;
            if (size < 32 || size > reader.BaseStream.Length - reader.BaseStream.Position)
#if DEBUG
                throw new InvalidDataException("Invalid encrypted record");
#else
                throw new InvalidDataException();
#endif
            int end = checked(used + size);
            if (end > data.Length)
                Array.Resize(ref data, Math.Max(end, checked(data.Length * 2)));
            if (reader.Read(data, used, size) != size) throw new EndOfStreamException();
            if (count == records.Length)
                Array.Resize(ref records, count == 0 ? 16 : checked(count * 2));
            records[count] = new Record { Offset = used, Length = size };
            used = end;
            return count++;
        }

        internal string GetString(int index)
        {
            ref var record = ref records[index];
            return Volatile.Read(ref record.Text) as string ??
                (string)Resolve(ref record, true);
        }

        internal byte[] GetBlob(int index)
        {
            ref var record = ref records[index];
            return Volatile.Read(ref record.Blob) as byte[] ??
                (byte[])Resolve(ref record, false);
        }

        // During module construction, before any templates are published.
        // Do not keep a plaintext copy of the entire declaration block in the literal pool.
        internal ArraySegment<byte> OpenDeclarations(int index)
        {
            var record = records[index];
            var bytes = new byte[record.Length];
            int size = Decode(data, record.Offset, record.Length, bytes);
            CryptographicOperations.ZeroMemory(bytes.AsSpan(0, 16));
            return new ArraySegment<byte>(bytes, 16, size);
        }

        object Resolve(ref Record record, bool text)
        {
            bool taken = false;
            try
            {
                decodeLock.Enter(ref taken);
                ref object slot = ref (text ? ref record.Text : ref record.Blob);
                if (slot is ExceptionDispatchInfo failure) failure.Throw();
                if (slot != null) return slot;
                try
                {
                    object result;
                    if (text && record.Blob is byte[] bytes)
                        result = Utf8.GetString(bytes);
                    else if (!text && record.Text is string value)
                        result = Utf8.GetBytes(value);
                    else
                        result = DecodeRecord(ref record, text);
                    Volatile.Write(ref slot, result);
                    return result;
                }
                catch (Exception error)
                {
                    Volatile.Write(ref slot, ExceptionDispatchInfo.Capture(error));
                    throw;
                }
            }
            finally
            {
                if (taken) decodeLock.Exit();
            }
        }

        object DecodeRecord(ref Record record, bool text)
        {
            if (scratch.Length < record.Length)
                scratch = new byte[Math.Max(record.Length, checked(scratch.Length * 2))];
            try
            {
                int size = Decode(data, record.Offset, record.Length, scratch);
                if (text) return Utf8.GetString(scratch, 16, size);
                return scratch.AsSpan(16, size).ToArray();
            }
            finally
            {
                CryptographicOperations.ZeroMemory(scratch.AsSpan(0, record.Length));
            }
        }
    }
}
