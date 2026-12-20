using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace JohnBeClippin
{
    // Read local files through a byte stream, not Media Foundation's URL resolver.
    // The source reader decodes, resamples and converts to the editor's stereo PCM.
    internal static class AudioFile
    {
        const int Rate = 44100;
        const int FirstAudio = -3, AllStreams = -2, Source = -1;
        const int Error = 1, End = 2, FormatChanged = 0x20;

        internal static short[] Decode(string path, int maxFrames, bool truncate, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            if (maxFrames < 1 || maxFrames > Int32.MaxValue / 4) throw new ArgumentOutOfRangeException("maxFrames");
            if (String.IsNullOrWhiteSpace(path)) throw new ArgumentException("Choose an audio file.");
            if (path.IndexOf("://", StringComparison.Ordinal) >= 0)
                throw new InvalidDataException("Choose a local audio file instead of a URL.");
            path = Path.GetFullPath(path);
            if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.IndexOf(':', 2) >= 0 ||
                new DriveInfo(Path.GetPathRoot(path)).DriveType == DriveType.Network)
                throw new InvalidDataException("Choose an audio file on a local drive.");
            string extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension != ".wav" && extension != ".mp3" && extension != ".flac" &&
                extension != ".m4a" && extension != ".aac" && extension != ".wma")
                throw new InvalidDataException("Choose a WAV, MP3, FLAC, M4A, AAC or WMA file.");

            // Retain a read lock while opening and decoding so a partial rewrite
            // cannot change the source mid-import.
            using (var input = File.OpenRead(path))
            {
                if (!AudioHeader(input)) throw new InvalidDataException("The audio file is empty, incomplete or unsupported.");
                try
                {
                    MFStartup(0x20070, 1);
                    try { return Read(path, maxFrames, truncate, cancel); }
                    finally { MFShutdown(); }
                }
                catch (DllNotFoundException e)
                {
                    throw new InvalidOperationException("Windows Media Foundation is unavailable. On Windows N, install the Media Feature Pack.", e);
                }
                catch (COMException e)
                {
                    throw new InvalidDataException(String.Format(
                        "Windows could not decode this audio (0x{0:X8}). Try a WAV or MP3 file.", e.ErrorCode), e);
                }
            }
        }

        // Reject renamed text playlists before handing data to a media handler.
        // The handler still validates the actual container and audio codec.
        static bool AudioHeader(Stream input)
        {
            var header = new byte[12];
            if (input.Read(header, 0, header.Length) != header.Length) return false;
            string data = System.Text.Encoding.ASCII.GetString(header);
            string first = data.Substring(0, 4);
            if (first == "RIFF" || first == "RF64") return data.Substring(8) == "WAVE";
            if (first == "fLaC" || first == "ADIF" || data.StartsWith("ID3", StringComparison.Ordinal)) return true;
            if (header[0] == 0xff && (header[1] & 0xe0) == 0xe0) return true; // MPEG or AAC sync
            if (BitConverter.ToUInt32(header, 0) == 0x75b22630) return true; // ASF
            string atom = data.Substring(4, 4);
            return atom == "ftyp" || atom == "moov" || atom == "mdat" || atom == "free";
        }

        static short[] Read(string path, int limit, bool truncate, CancellationToken cancel)
        {
            IntPtr stream = IntPtr.Zero;
            IMFSourceReader reader = null;
            IMFMediaType pcm = null;
            try
            {
                MFCreateFile(1, 0, 0, path, out stream); // Read only, fail if missing.
                MFCreateSourceReaderFromByteStream(stream, IntPtr.Zero, out reader);
                reader.SetStreamSelection(AllStreams, 0);
                reader.SetStreamSelection(FirstAudio, 1);
                MFCreateMediaType(out pcm);
                var format = new WaveFormat {
                    Tag = 1, Channels = 2, SamplesPerSecond = Rate, BytesPerSecond = 4 * Rate,
                    BlockAlign = 4, BitsPerSample = 16
                };
                MFInitMediaTypeFromWaveFormatEx(pcm, ref format, 18);
                reader.SetCurrentMediaType(FirstAudio, IntPtr.Zero, pcm);
                VerifyFormat(reader);
                cancel.ThrowIfCancellationRequested();
                var output = new Samples(Estimate(reader, limit), limit);
                int stalled = 0;
                for (;;)
                {
                    cancel.ThrowIfCancellationRequested();
                    IMFSample sample = null;
                    int flags;
                    int before = output.Frames;
                    try
                    {
                        reader.ReadSample(FirstAudio, 0, IntPtr.Zero, out flags, IntPtr.Zero, out sample);
                        if ((flags & Error) != 0) throw new InvalidDataException("Error reading the audio stream.");
                        if ((flags & FormatChanged) != 0) VerifyFormat(reader);
                        if (sample != null) output.Append(sample, truncate);
                    }
                    finally { if (sample != null) Marshal.ReleaseComObject(sample); }
                    if ((flags & End) != 0 || (truncate && output.Frames == limit)) break;
                    if (output.Frames != before) stalled = 0;
                    else if (++stalled > 128) throw new InvalidDataException("No audio data received from the decoder.");
                }
                cancel.ThrowIfCancellationRequested();
                return output.Finish();
            }
            finally
            {
                if (pcm != null) Marshal.ReleaseComObject(pcm);
                if (reader != null) Marshal.ReleaseComObject(reader);
                if (stream != IntPtr.Zero) Marshal.Release(stream);
            }
        }

        static void VerifyFormat(IMFSourceReader reader)
        {
            IMFMediaType type;
            reader.GetCurrentMediaType(FirstAudio, out type);
            try
            {
                Guid subtype = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
                Guid channels = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a");
                Guid rate = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
                Guid bits = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
                Guid codec;
                int c, r, b;
                type.GetGUID(ref subtype, out codec);
                type.GetUINT32(ref channels, out c);
                type.GetUINT32(ref rate, out r);
                type.GetUINT32(ref bits, out b);
                if (c != 2 || r != Rate || b != 16 || codec != new Guid("00000001-0000-0010-8000-00AA00389B71"))
                    throw new InvalidDataException("Windows could not convert this audio to stereo PCM.");
            }
            finally { Marshal.ReleaseComObject(type); }
        }

        // Use the duration only to size an initial buffer. Compressed formats
        // can over- or under-report their actual decoded duration.
        static int Estimate(IMFSourceReader reader, int limit)
        {
            Guid duration = new Guid("6c990d33-bb8e-477a-8598-0d5d96fcd88a");
            PropVariant value;
            if (reader.GetPresentationAttribute(Source, ref duration, out value) < 0) return 0;
            try
            {
                if (value.Type != 21 || value.Ticks <= 0) return 0; // VT_UI8
                return (int)Math.Min(limit, Math.Round(value.Ticks * (Rate / 10000000.0)));
            }
            finally { PropVariantClear(ref value); }
        }

        sealed class Samples
        {
            readonly List<short[]> blocks = new List<short[]>();
            readonly int limit;
            short[] block;
            int used;
            public int Frames { get; private set; }

            public Samples(int estimate, int limit)
            {
                this.limit = limit;
                if (estimate > 0) blocks.Add(block = new short[estimate * 2]);
            }

            public void Append(IMFSample sample, bool truncate)
            {
                IMFMediaBuffer buffer;
                sample.ConvertToContiguousBuffer(out buffer);
                try
                {
                    IntPtr data;
                    int bytes;
                    buffer.Lock(out data, IntPtr.Zero, out bytes);
                    try
                    {
                        if (bytes < 0 || bytes % 4 != 0) throw new InvalidDataException("Incomplete PCM sample.");
                        if (!truncate && bytes / 4 > limit - Frames)
                            throw new InvalidDataException(String.Format("Choose audio up to {0:0.##} seconds long.", limit / (double)Rate));
                        int remaining = Math.Min(bytes / 4, limit - Frames);
                        while (remaining > 0)
                        {
                            if (block == null || used == block.Length)
                            {
                                blocks.Add(block = new short[2 * Math.Min(Rate, limit - Frames)]);
                                used = 0;
                            }
                            int count = Math.Min(remaining, (block.Length - used) / 2);
                            Marshal.Copy(data, block, used, count * 2);
                            data += count * 4;
                            Frames += count;
                            used += count * 2;
                            remaining -= count;
                        }
                    }
                    finally { buffer.Unlock(); }
                }
                finally { Marshal.ReleaseComObject(buffer); }
            }

            public short[] Finish()
            {
                if (Frames == 0) throw new InvalidDataException("This file contains no playable audio.");
                if (blocks.Count == 1 && block.Length == Frames * 2) return block;
                var samples = new short[Frames * 2];
                int pos = 0;
                foreach (var part in blocks)
                {
                    int count = Math.Min(part.Length, samples.Length - pos);
                    Array.Copy(part, 0, samples, pos, count);
                    pos += count;
                }
                return samples;
            }
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct WaveFormat
        {
            public ushort Tag, Channels;
            public int SamplesPerSecond, BytesPerSecond;
            public ushort BlockAlign, BitsPerSample, ExtraSize;
        }

        [StructLayout(LayoutKind.Explicit, Size = 24)]
        struct PropVariant
        {
            [FieldOffset(0)] public ushort Type;
            [FieldOffset(8)] public long Ticks;
        }

        [DllImport("ole32.dll")]
        static extern int PropVariantClear(ref PropVariant value);
        [DllImport("mfplat.dll", PreserveSig = false)]
        static extern void MFStartup(int version, int flags);
        [DllImport("mfplat.dll", PreserveSig = false)]
        static extern void MFShutdown();
        [DllImport("mfplat.dll", CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = false)]
        static extern void MFCreateFile(int access, int mode, int flags, string path, out IntPtr stream);
        [DllImport("mfreadwrite.dll", PreserveSig = false)]
        static extern void MFCreateSourceReaderFromByteStream(IntPtr stream, IntPtr attributes, out IMFSourceReader reader);
        [DllImport("mfplat.dll", PreserveSig = false)]
        static extern void MFCreateMediaType(out IMFMediaType type);
        [DllImport("mfplat.dll", PreserveSig = false)]
        static extern void MFInitMediaTypeFromWaveFormatEx(IMFMediaType type, ref WaveFormat format, int size);

        [ComImport, Guid("70AE66F2-C809-4E4F-8915-BDCB406B7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFSourceReader
        {
            void GetStreamSelection();
            void SetStreamSelection(int stream, int selected);
            void GetNativeMediaType();
            void GetCurrentMediaType(int stream, out IMFMediaType type);
            void SetCurrentMediaType(int stream, IntPtr reserved, IMFMediaType type);
            void SetCurrentPosition();
            void ReadSample(int stream, int controls, IntPtr actualStream, out int flags, IntPtr timestamp, out IMFSample sample);
            void Flush(); void GetServiceForStream();
            [PreserveSig] int GetPresentationAttribute(int stream, ref Guid attribute, out PropVariant value);
        }

        [ComImport, Guid("44AE0FA8-EA31-4109-8D2E-4CAE4997C555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFMediaType
        {
            void GetItem(); void GetItemType(); void CompareItem(); void Compare();
            void GetUINT32(ref Guid name, out int value);
            void GetUINT64(); void GetDouble(); void GetGUID(ref Guid name, out Guid value);
        }

        [ComImport, Guid("045FA593-8799-42B8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFMediaBuffer
        {
            void Lock(out IntPtr data, IntPtr capacity, out int size);
            void Unlock();
        }

        [ComImport, Guid("C40A00F2-B93A-4D80-AE8C-5A1C634F58E4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFSample
        {
            void GetItem(); void GetItemType(); void CompareItem(); void Compare();
            void GetUINT32(); void GetUINT64(); void GetDouble(); void GetGUID();
            void GetStringLength(); void GetString(); void GetAllocatedString(); void GetBlobSize();
            void GetBlob(); void GetAllocatedBlob(); void GetUnknown(); void SetItem();
            void DeleteItem(); void DeleteAllItems(); void SetUINT32(); void SetUINT64();
            void SetDouble(); void SetGUID(); void SetString(); void SetBlob(); void SetUnknown();
            void LockStore(); void UnlockStore(); void GetCount(); void GetItemByIndex(); void CopyAllItems();
            void GetSampleFlags(); void SetSampleFlags(); void GetSampleTime(); void SetSampleTime();
            void GetSampleDuration(); void SetSampleDuration();
            void GetBufferCount(); void GetBufferByIndex(); void ConvertToContiguousBuffer(out IMFMediaBuffer buffer);
        }
    }
}
