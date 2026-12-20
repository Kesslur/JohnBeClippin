using System;
using System.IO;
using System.Runtime.InteropServices;

namespace JohnBeClippin
{
    // Uses the Windows Media Foundation sink writer. Only started during export.
    internal static class Mp3
    {
        const int Rate = 44100;
        const int OutputBytesPerSecond = 160000 / 8;

        public static void Write(string path, short[] samples)
        {
            if (samples == null || samples.Length == 0 || samples.Length % 2 != 0)
                throw new ArgumentException("Expected interleaved stereo PCM.", "samples");
            path = Path.GetFullPath(path);
            if (!String.Equals(Path.GetExtension(path), ".mp3", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("The output filename must end in .mp3.", "path");
            try
            {
                MFStartup(0x20070, 1); // MFSTARTUP_LITE
                try { Encode(path, samples); }
                finally { MFShutdown(); }
            }
            catch (DllNotFoundException e)
            {
                throw new InvalidOperationException(
                    "Windows Media Foundation is missing. On Windows N, install the Media Feature Pack.", e);
            }
            catch (COMException e)
            {
                throw new InvalidOperationException(String.Format(
                    "Windows could not encode the MP3 (0x{0:X8}). Check the save folder and Windows media features.", e.ErrorCode), e);
            }
            if (new FileInfo(path).Length == 0)
                throw new IOException("The Windows encoder returned an empty MP3.");
        }

        static void Encode(string path, short[] samples)
        {
            IMFSinkWriter writer = null;
            IMFMediaType pcm = null, mp3 = null;
            try
            {
                MFCreateSinkWriterFromURL(path, IntPtr.Zero, IntPtr.Zero, out writer);
                mp3 = OutputFormat();
                int stream;
                writer.AddStream(mp3, out stream);
                var input = new WaveFormat {
                    Tag = 1, Channels = 2, SamplesPerSecond = Rate, BytesPerSecond = Rate * 4,
                    BlockAlign = 4, BitsPerSample = 16
                };
                MFCreateMediaType(out pcm);
                MFInitMediaTypeFromWaveFormatEx(pcm, ref input, 18);
                writer.SetInputMediaType(stream, pcm, IntPtr.Zero);
                writer.BeginWriting();
                for (int frame = 0; frame < samples.Length / 2; frame += Rate / 10)
                    Send(writer, stream, samples, frame, Math.Min(Rate / 10, samples.Length / 2 - frame));
                writer.Finish();
            }
            finally
            {
                if (writer != null) Marshal.ReleaseComObject(writer);
                if (pcm != null) Marshal.ReleaseComObject(pcm);
                if (mp3 != null) Marshal.ReleaseComObject(mp3);
            }
        }

        static void Send(IMFSinkWriter writer, int stream, short[] samples, int frame, int frames)
        {
            IMFMediaBuffer buffer = null;
            IMFSample sample = null;
            try
            {
                MFCreateMemoryBuffer(frames * 4, out buffer);
                IntPtr data;
                buffer.Lock(out data, IntPtr.Zero, IntPtr.Zero);
                try { Marshal.Copy(samples, frame * 2, data, frames * 2); }
                finally { buffer.Unlock(); }
                buffer.SetCurrentLength(frames * 4);
                MFCreateSample(out sample);
                sample.AddBuffer(buffer);
                long time = frame * 10000000L / Rate;
                sample.SetSampleTime(time);
                sample.SetSampleDuration((frame + frames) * 10000000L / Rate - time);
                writer.WriteSample(stream, sample);
            }
            finally
            {
                if (sample != null) Marshal.ReleaseComObject(sample);
                if (buffer != null) Marshal.ReleaseComObject(buffer);
            }
        }

        static IMFMediaType OutputFormat()
        {
            Guid mp3 = new Guid("00000055-0000-0010-8000-00AA00389B71");
            Guid channels = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a");
            Guid rate = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
            Guid bytes = new Guid("1aab75c8-cfef-451c-ab95-ac034b8e1731");
            IMFCollection types;
            MFTranscodeGetAudioOutputAvailableTypes(ref mp3, 0x3f, IntPtr.Zero, out types);
            try
            {
                int count;
                types.GetElementCount(out count);
                for (int i = 0; i < count; i++)
                {
                    object item;
                    types.GetElement(i, out item);
                    var type = (IMFMediaType)item;
                    int c, r, b;
                    type.GetUINT32(ref channels, out c);
                    type.GetUINT32(ref rate, out r);
                    type.GetUINT32(ref bytes, out b);
                    if (c == 2 && r == Rate && b == OutputBytesPerSecond) return type;
                    Marshal.ReleaseComObject(item);
                }
                throw new InvalidOperationException("No suitable Windows MP3 encoder was found.");
            }
            finally { Marshal.ReleaseComObject(types); }
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct WaveFormat
        {
            public ushort Tag, Channels;
            public int SamplesPerSecond, BytesPerSecond;
            public ushort BlockAlign, BitsPerSample, ExtraSize;
        }

        [DllImport("mf.dll", PreserveSig = false)]
        static extern void MFTranscodeGetAudioOutputAvailableTypes(ref Guid subtype, int flags, IntPtr attrs, out IMFCollection types);
        [DllImport("mfplat.dll", PreserveSig = false)]
        static extern void MFStartup(int version, int flags);
        [DllImport("mfplat.dll", PreserveSig = false)]
        static extern void MFShutdown();
        [DllImport("mfplat.dll", PreserveSig = false)]
        static extern void MFCreateMediaType(out IMFMediaType type);
        [DllImport("mfplat.dll", PreserveSig = false)]
        static extern void MFInitMediaTypeFromWaveFormatEx(IMFMediaType type, ref WaveFormat format, int size);
        [DllImport("mfplat.dll", PreserveSig = false)]
        static extern void MFCreateMemoryBuffer(int size, out IMFMediaBuffer buffer);
        [DllImport("mfplat.dll", PreserveSig = false)]
        static extern void MFCreateSample(out IMFSample sample);
        [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = false)]
        static extern void MFCreateSinkWriterFromURL(string url, IntPtr stream, IntPtr attrs, out IMFSinkWriter writer);

        [ComImport, Guid("44AE0FA8-EA31-4109-8D2E-4CAE4997C555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFMediaType
        {
            void GetItem(); void GetItemType(); void CompareItem(); void Compare();
            void GetUINT32(ref Guid name, out int value);
        }

        [ComImport, Guid("5BC8A76B-869A-46A3-9B03-FA218A66AEBE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFCollection
        {
            void GetElementCount(out int count);
            void GetElement(int index, [MarshalAs(UnmanagedType.IUnknown)] out object item);
        }

        [ComImport, Guid("3137F1CD-FE5E-4805-A5D8-FB477448CB3D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFSinkWriter
        {
            void AddStream(IMFMediaType type, out int index);
            void SetInputMediaType(int index, IMFMediaType type, IntPtr parameters);
            void BeginWriting();
            void WriteSample(int index, IMFSample sample);
            void SendStreamTick(); void PlaceMarker(); void NotifyEndOfSegment(); void Flush();
            void Finish(); // IMFSinkWriter::Finalize
        }

        [ComImport, Guid("045FA593-8799-42B8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFMediaBuffer
        {
            void Lock(out IntPtr data, IntPtr maxLength, IntPtr currentLength);
            void Unlock();
            void GetCurrentLength();
            void SetCurrentLength(int length);
        }

        [ComImport, Guid("C40A00F2-B93A-4D80-AE8C-5A1C634F58E4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFSample
        {
            // IMFAttributes (30 slots), preserved for vtable alignment only.
            void GetItem(); void GetItemType(); void CompareItem(); void Compare();
            void GetUINT32(); void GetUINT64(); void GetDouble(); void GetGUID();
            void GetStringLength(); void GetString(); void GetAllocatedString(); void GetBlobSize();
            void GetBlob(); void GetAllocatedBlob(); void GetUnknown(); void SetItem();
            void DeleteItem(); void DeleteAllItems(); void SetUINT32(); void SetUINT64();
            void SetDouble(); void SetGUID(); void SetString(); void SetBlob(); void SetUnknown();
            void LockStore(); void UnlockStore(); void GetCount(); void GetItemByIndex(); void CopyAllItems();
            void GetSampleFlags(); void SetSampleFlags(); void GetSampleTime();
            void SetSampleTime(long time);
            void GetSampleDuration();
            void SetSampleDuration(long duration);
            void GetBufferCount(); void GetBufferByIndex(); void ConvertToContiguousBuffer();
            void AddBuffer(IMFMediaBuffer buffer);
        }
    }
}
