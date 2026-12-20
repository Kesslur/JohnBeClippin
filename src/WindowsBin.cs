using System;
using System.IO;
using System.Runtime.InteropServices;

namespace JohnBeClippin
{
    internal static class WindowsBin
    {
        [ComImport,Guid("3AD05575-8857-4850-9277-11B85BDB8E09")]
        class FileOperation { }

        [ComImport,Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileOperation
        {
            void Advise();
            void Unadvise();
            void SetOperationFlags(uint flags);
            void SetProgressMessage();
            void SetProgressDialog();
            void SetProperties();
            void SetOwnerWindow();
            void ApplyPropertiesToItem();
            void ApplyPropertiesToItems();
            void RenameItem();
            void RenameItems();
            void MoveItem();
            void MoveItems();
            void CopyItem();
            void CopyItems();
            void DeleteItem(IntPtr item, IRecycleEvents events);
            void DeleteItems();
            void NewItem();
            void PerformOperations();
            void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
        }

        [DllImport("shell32.dll",CharSet=CharSet.Unicode,PreserveSig=false,ExactSpelling=true)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid, out IntPtr item);

        internal static void Move(string folder)
        {
            Guid iid = new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE");
            const uint recycle = 0x80000, undo = 0x20000000, earlyFailure = 0x100000;
            const uint quiet = 4 | 0x10 | 0x400, warnPermanent = 0x4000;
            var sink = new RecycleEvents();
            var operation = (IFileOperation)new FileOperation();
            IntPtr item = IntPtr.Zero;
            try
            {
                SHCreateItemFromParsingName(folder,IntPtr.Zero,ref iid,out item);
                operation.SetOperationFlags(recycle | undo | earlyFailure | quiet | warnPermanent);
                operation.DeleteItem(item,sink);
                operation.PerformOperations();
                bool aborted;
                operation.GetAnyOperationsAborted(out aborted);
                if (aborted || !sink.Recycled || Directory.Exists(folder))
                    throw new IOException("Could not recycle the clip. Check for open files and Recycle Bin availability.");
            }
            catch (COMException e)
            {
                throw new IOException("Windows could not move this clip to the Recycle Bin. Close any open files and try again.",e);
            }
            finally
            {
                if (item != IntPtr.Zero) Marshal.Release(item);
                Marshal.ReleaseComObject(operation);
            }
        }
    }

    // The Windows shell can propose permanent removal on some volumes.
    // Abort that operation instead of silently falling back to a hard delete.
    [ComVisible(true),Guid("04B0F1A7-9490-44BC-96E1-4296A31252E2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IRecycleEvents
    {
        void StartOperations();
        void FinishOperations(int result);
        void PreRenameItem(uint flags, IntPtr item, IntPtr name);
        void PostRenameItem(uint flags, IntPtr item, IntPtr name, int result, IntPtr target);
        void PreMoveItem(uint flags, IntPtr item, IntPtr dest, IntPtr name);
        void PostMoveItem(uint flags, IntPtr item, IntPtr dest, IntPtr name, int result, IntPtr target);
        void PreCopyItem(uint flags, IntPtr item, IntPtr dest, IntPtr name);
        void PostCopyItem(uint flags, IntPtr item, IntPtr dest, IntPtr name, int result, IntPtr target);
        [PreserveSig] int PreDeleteItem(uint flags, IntPtr item);
        void PostDeleteItem(uint flags, IntPtr item, int result, IntPtr target);
        void PreNewItem(uint flags, IntPtr dest, IntPtr name);
        void PostNewItem(uint flags, IntPtr dest, IntPtr name, IntPtr template, uint attributes, int result, IntPtr target);
        void UpdateProgress(uint total, uint completed);
        void ResetTimer();
        void PauseTimer();
        void ResumeTimer();
    }

    [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
    public sealed class RecycleEvents : IRecycleEvents
    {
        internal bool Recycled;
        public int PreDeleteItem(uint flags, IntPtr item)
        {
            const uint recycleIfPossible = 0x80;
            return (flags & recycleIfPossible) != 0 ? 0 : unchecked((int)0x80004004);
        }

        public void PostDeleteItem(uint flags, IntPtr item, int result, IntPtr target)
        {
            Recycled = result >= 0 && target != IntPtr.Zero;
        }

        public void StartOperations() { }
        public void FinishOperations(int result) { }
        public void PreRenameItem(uint flags, IntPtr item, IntPtr name) { }
        public void PostRenameItem(uint flags, IntPtr item, IntPtr name, int result, IntPtr target) { }
        public void PreMoveItem(uint flags, IntPtr item, IntPtr dest, IntPtr name) { }
        public void PostMoveItem(uint flags, IntPtr item, IntPtr dest, IntPtr name, int result, IntPtr target) { }
        public void PreCopyItem(uint flags, IntPtr item, IntPtr dest, IntPtr name) { }
        public void PostCopyItem(uint flags, IntPtr item, IntPtr dest, IntPtr name, int result, IntPtr target) { }
        public void PreNewItem(uint flags, IntPtr dest, IntPtr name) { }
        public void PostNewItem(uint flags, IntPtr dest, IntPtr name, IntPtr template, uint attributes, int result, IntPtr target) { }
        public void UpdateProgress(uint total, uint completed) { }
        public void ResetTimer() { }
        public void PauseTimer() { }
        public void ResumeTimer() { }
    }
}
