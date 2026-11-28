using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using FrameShift.Core;

namespace FrameShift;

internal sealed class WindowsAccessKeyStore(string target = "FrameShift.Unsplash.AccessKey") : IAccessKeyStore
{
    private const uint GenericCredential = 1;
    private const uint PersistOnThisComputer = 2;
    private const int NotFound = 1168;

    public string? Load()
    {
        if (!CredRead(target, GenericCredential, 0, out var pointer))
        {
            var error = Marshal.GetLastWin32Error();
            if (error == NotFound) return null;
            throw new Win32Exception(error, "Windows could not read the saved API key.");
        }
        try
        {
            var credential = Marshal.PtrToStructure<Credential>(pointer);
            if (credential.BlobSize == 0) return null;
            if (credential.Blob == IntPtr.Zero || credential.BlobSize % 2 != 0 || credential.BlobSize > 5120)
                throw new InvalidDataException("The saved API key is not valid.");
            return Marshal.PtrToStringUni(credential.Blob, checked((int)credential.BlobSize / 2));
        }
        finally { CredFree(pointer); }
    }

    public void Save(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        key = key.Trim();
        if (key.Length > 256 || key.Contains('\0')) throw new ArgumentException("The API key is not valid.");
        var secret = Marshal.StringToCoTaskMemUni(key);
        try
        {
            var credential = new Credential
            {
                Flags = 0,
                Type = GenericCredential,
                TargetName = target,
                Comment = "Frame Shift Unsplash access key",
                LastWritten = default,
                BlobSize = checked((uint)Encoding.Unicode.GetByteCount(key)),
                Blob = secret,
                Persist = PersistOnThisComputer,
                AttributeCount = 0,
                Attributes = IntPtr.Zero,
                TargetAlias = null,
                UserName = "FrameShift"
            };
            if (!CredWrite(ref credential, 0))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows could not save the API key.");
        }
        finally { Marshal.ZeroFreeCoTaskMemUnicode(secret); }
    }

    public void Delete()
    {
        if (!CredDelete(target, GenericCredential, 0))
        {
            var error = Marshal.GetLastWin32Error();
            if (error != NotFound) throw new Win32Exception(error, "Windows could not remove the saved API key.");
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public uint Flags;
        public uint Type;
        [MarshalAs(UnmanagedType.LPWStr)] public string? TargetName;
        [MarshalAs(UnmanagedType.LPWStr)] public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint BlobSize;
        public IntPtr Blob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        [MarshalAs(UnmanagedType.LPWStr)] public string? TargetAlias;
        [MarshalAs(UnmanagedType.LPWStr)] public string? UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);
    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredWrite(ref Credential credential, uint flags);
    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredDelete(string target, uint type, uint flags);
    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr credential);
}
