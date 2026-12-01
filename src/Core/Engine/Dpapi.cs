using System;
using System.Runtime.InteropServices;

namespace System.Security.Cryptography
{
    public enum DataProtectionScope { CurrentUser = 0, LocalMachine = 1 }

    /// <summary>Windows DPAPI (CryptProtectData) without the extra NuGet package.</summary>
    public static class ProtectedData
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Blob { public int Size; public IntPtr Data; }

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptProtectData(ref Blob input, string desc, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, ref Blob output);

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CryptUnprotectData(ref Blob input, IntPtr desc, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, ref Blob output);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr mem);

        public static byte[] Protect(byte[] data, byte[] entropy, DataProtectionScope scope) => Run(data, scope, true);
        public static byte[] Unprotect(byte[] data, byte[] entropy, DataProtectionScope scope) => Run(data, scope, false);

        private static byte[] Run(byte[] data, DataProtectionScope scope, bool protect)
        {
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("DPAPI needs Windows");
            var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                var input = new Blob { Size = data.Length, Data = handle.AddrOfPinnedObject() };
                var output = new Blob();
                var flags = 0x1 | (scope == DataProtectionScope.LocalMachine ? 0x4 : 0); // UI_FORBIDDEN
                var ok = protect ? CryptProtectData(ref input, "ED Toolbox", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, flags, ref output)
                                 : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, flags, ref output);
                if (!ok) throw new CryptographicException(Marshal.GetLastWin32Error());
                var result = new byte[output.Size];
                Marshal.Copy(output.Data, result, 0, output.Size);
                LocalFree(output.Data);
                return result;
            }
            finally { handle.Free(); }
        }
    }
}
