using System;
using System.IO;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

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
            if (key == null || key.Length != 32)
#if DEBUG
                throw new ArgumentException("ILRN requires a 32-byte metadata key");
#else
                throw new ArgumentException();
#endif
            return new IlcProtection(key);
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

        internal MemoryStream Verify(BinaryReader input)
        {
            var prefix = input.ReadBytes(16);
            if (prefix.Length < 16) throw new EndOfStreamException();
            if (BinaryPrimitives.ReadUInt32LittleEndian(prefix) != 0x4e524c49 ||
                BinaryPrimitives.ReadUInt16LittleEndian(prefix.AsSpan(4)) != 2 || (prefix[11] & 0x80) == 0)
#if DEBUG
                throw new NotSupportedException("Expected protected ILRN v2");
#else
                throw new NotSupportedException();
#endif
            var buffer = new MemoryStream();
            buffer.Write(prefix, 0, prefix.Length);
            input.BaseStream.CopyTo(buffer);
            int length = checked((int)buffer.Length) - TagSize;
            if (length < 32) throw new EndOfStreamException();
            var data = buffer.GetBuffer();
            if (!CryptographicOperations.FixedTimeEquals(Authenticate(data, length), data.AsSpan(length, TagSize)))
#if DEBUG
                throw new CryptographicException("ILRN authentication failed");
#else
                throw new CryptographicException();
#endif
            buffer.SetLength(length);
            buffer.Position = 0;
            return buffer;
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

        internal byte[] Decrypt(byte[] data) => Decrypt(encryption, data);

        static byte[] Decrypt(byte[] key, byte[] data)
        {
            if (data.Length < 32 || data.Length % 16 != 0)
#if DEBUG
                throw new InvalidDataException("Invalid CBC record");
#else
                throw new InvalidDataException();
#endif
            using var aes = Cipher(key);
            aes.IV = data.AsSpan(0, 16).ToArray();
            using var transform = aes.CreateDecryptor();
            return transform.TransformFinalBlock(data, 16, data.Length - 16);
        }

        readonly Dictionary<string, int> written = new Dictionary<string, int>(StringComparer.Ordinal);
        readonly List<Lazy<byte[]>> records = new List<Lazy<byte[]>>();

        internal void WriteString(BinaryWriter writer, string value) => WriteRecord(writer, Utf8.GetBytes(value));

        internal void WriteRecord(BinaryWriter writer, byte[] bytes)
        {
            string key = Convert.ToBase64String(bytes);
            if (written.TryGetValue(key, out var index))
            {
                writer.Write(~index);
                return;
            }
            written.Add(key, written.Count);
            var cipher = Encrypt(bytes, 0, bytes.Length);
            writer.Write(cipher.Length);
            writer.Write(cipher);
        }

        internal Lazy<byte[]> ReadRecord(BinaryReader reader)
        {
            int size = reader.ReadInt32();
            if (size < 0)
            {
                if (~size >= records.Count)
#if DEBUG
                    throw new InvalidDataException("Unknown encrypted record");
#else
                    throw new InvalidDataException();
#endif
                return records[~size];
            }
            if (size < 32 || size % 16 != 0 || size > reader.BaseStream.Length - reader.BaseStream.Position)
#if DEBUG
                throw new InvalidDataException("Invalid encrypted record");
#else
                throw new InvalidDataException();
#endif
            var bytes = reader.ReadBytes(size);
            var key = encryption;
            var record = new Lazy<byte[]>(() => Decrypt(key, bytes));
            records.Add(record);
            return record;
        }

        internal Lazy<string> ReadString(BinaryReader reader)
        {
            var record = ReadRecord(reader);
            return new Lazy<string>(() => Utf8.GetString(record.Value));
        }
    }
}
