using System;
using System.IO;

namespace ILRuntime
{
    // BinaryReader uses the decoded position for count checks even when the
    // underlying decryptor reads ahead. Never cross the section on short reads.
    internal sealed class SectionStream : Stream
    {
        readonly Stream source;
        readonly bool ownsSource;
        long position;
        internal SectionStream(Stream source, int length, bool ownsSource = false)
        {
            this.source = source;
            this.ownsSource = ownsSource;
            Length = length;
        }
        public override long Length { get; }
        public override long Position { get => position; set => throw new NotSupportedException(); }
        public override bool CanRead => true;
        public override bool CanWrite => false;
        public override bool CanSeek => false;
        public override int Read(byte[] buffer, int offset, int count)
        {
            int size = (int)Math.Min(count, Length - position);
            int total = 0;
            while (total < size)
            {
                int n = source.Read(buffer, offset + total, size - total);
                if (n == 0) throw new EndOfStreamException();
                total += n;
                position += n;
            }
            return total;
        }
        public override int ReadByte()
        {
            if (position == Length) return -1;
            int value = source.ReadByte();
            if (value < 0) throw new EndOfStreamException();
            position++;
            return value;
        }
        internal void Finish()
        {
            if (position != Length || ownsSource && source.ReadByte() != -1) throw new InvalidDataException();
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing && ownsSource) source.Dispose();
            base.Dispose(disposing);
        }
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
