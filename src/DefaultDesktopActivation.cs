using System;
using System.IO;
using System.Runtime.InteropServices;

namespace CodexDock
{
    internal static class DefaultDesktopActivation
    {
        private const string ApplicationId = "OpenAI.Codex_2p2nqsd0c76g0!App";

        [ComImport, Guid("2E941141-7F97-4756-BA1D-9DECDE894A3D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ApplicationActivationManager
        {
            [PreserveSig]
            int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string appId,
                [MarshalAs(UnmanagedType.LPWStr)] string arguments, uint options, out uint pid);
        }

        [DllImport("ole32.dll", ExactSpelling = true)]
        private static extern int CoCreateInstance(ref Guid classId, IntPtr outer, uint context,
            ref Guid interfaceId, [MarshalAs(UnmanagedType.Interface)] out ApplicationActivationManager manager);

        internal static void Open() { Open(null); }

        internal static void Open(string arguments)
        {
            var classId = new Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C");
            var interfaceId = typeof(ApplicationActivationManager).GUID;
            ApplicationActivationManager manager;
            // Use the local server so short-lived Dock shortcuts can exit
            // independently of the Windows app activation.
            int result = CoCreateInstance(ref classId, IntPtr.Zero, 4, ref interfaceId, out manager);
            if (result < 0)
                throw new IOException("Windows app activation is unavailable.", Marshal.GetExceptionForHR(result));
            try
            {
                uint pid;
                result = manager.ActivateApplication(ApplicationId, arguments, 2, out pid);
                if (result < 0)
                    throw new IOException("Windows could not open the registered Codex Desktop app (0x" +
                        result.ToString("X8") + "). Check that Codex Desktop opens from Start.", Marshal.GetExceptionForHR(result));
            }
            finally { Marshal.ReleaseComObject(manager); }
        }
    }
}
