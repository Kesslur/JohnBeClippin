using System;
using System.IO;

namespace JohnBeClippin
{
    // Read directly from the existing stereo sample array. A ten-minute
    // import can be over 100 MB, so do not build a second WAV for playback.
    internal sealed class PcmStream : Stream
    {
        readonly short[] data;
        int offset;

        internal PcmStream(short[] samples) { data = samples; }

        public override bool CanRead { get { return true; } }
        public override bool CanWrite { get { return false; } }
        public override bool CanSeek { get { return false; } }
        public override long Length { get { return data.Length * 2L; } }
        public override long Position
        {
            get { return offset; }
            set { throw new NotSupportedException(); }
        }

        public override int Read(byte[] output, int index, int count)
        {
            int bytes = Math.Min(count,(int)Length-offset);
            Buffer.BlockCopy(data,offset,output,index,bytes);
            offset += bytes;
            return bytes;
        }

        public override void Flush() { }
        public override long Seek(long position, SeekOrigin origin) { throw new NotSupportedException(); }
        public override void SetLength(long length) { throw new NotSupportedException(); }
        public override void Write(byte[] input, int index, int count) { throw new NotSupportedException(); }
    }
}
