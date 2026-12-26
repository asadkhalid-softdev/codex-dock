using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace CodexDock
{
    public sealed class DockWindow
    {
        public long Handle { get; set; }
        public int ProcessId { get; set; }
        public long ProcessStartedUtcTicks { get; set; }
        public string Title { get; set; }
        public string ClassName { get; set; }
        public bool Visible { get; set; }
    }

    internal static class Native
    {
        private delegate bool EnumCallback(IntPtr hwnd, IntPtr value);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumCallback callback, IntPtr value);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int length);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder text, int length);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hwnd, int command);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, [In] Input[] inputs, int inputSize);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SetWindowText(IntPtr hwnd, string title);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wparam, IntPtr lparam);
        [DllImport("user32.dll")] private static extern IntPtr GetMenu(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern IntPtr GetSubMenu(IntPtr menu, int position);
        [DllImport("user32.dll")] private static extern int GetMenuItemCount(IntPtr menu);
        [DllImport("user32.dll")] private static extern uint GetMenuItemID(IntPtr menu, int position);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetMenuString(IntPtr menu, uint position, StringBuilder text, int length, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern uint GetFinalPathNameByHandle(SafeFileHandle file, StringBuilder path, uint capacity, uint flags);
        [DllImport("kernel32.dll",SetLastError=true)] private static extern SafeProcessHandle OpenProcess(uint access,bool inherit,uint pid);
        [DllImport("kernel32.dll",SetLastError=true)] private static extern bool GetProcessTimes(SafeProcessHandle process,out long created,out long exited,out long kernel,out long user);

        [StructLayout(LayoutKind.Sequential)]
        private struct Input
        {
            public uint Type;
            public InputData Data;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputData
        {
            [FieldOffset(0)] public KeyboardInput Keyboard;
            // The mouse member determines the native INPUT union size.
            [FieldOffset(0)] public MouseInput Mouse;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KeyboardInput
        {
            public ushort Key, Scan;
            public uint Flags, Time;
            public IntPtr ExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MouseInput
        {
            public int X, Y;
            public uint MouseData, Flags, Time;
            public IntPtr ExtraInfo;
        }

        public static long ProcessStartedUtcTicks(int pid)
        {
            if(pid<=0) return 0;
            using(var process=OpenProcess(0x1000,false,(uint)pid))
            {
                long created,exited,kernel,user;
                if(process.IsInvalid || !GetProcessTimes(process,out created,out exited,out kernel,out user)) return 0;
                return DateTime.FromFileTimeUtc(created).Ticks;
            }
        }
        public static bool ProcessAlive(int pid,long expectedBirth)
        {
            if(pid<=0 || expectedBirth<=0) return false;
            using(var process=OpenProcess(0x1000,false,(uint)pid))
            {
                long created,exited,kernel,user;
                return !process.IsInvalid && GetProcessTimes(process,out created,out exited,out kernel,out user) &&
                    exited==0 && DateTime.FromFileTimeUtc(created).Ticks==expectedBirth;
            }
        }

        public static List<DockWindow> Windows(int pid)
        {
            var result = new List<DockWindow>();
            var births=new Dictionary<uint,long>();
            EnumWindows(delegate(IntPtr hwnd, IntPtr value)
            {
                uint owner;
                GetWindowThreadProcessId(hwnd, out owner);
                if (pid != 0 && owner != pid) return true;
                var title = new StringBuilder(2048);
                var klass = new StringBuilder(256);
                GetWindowText(hwnd, title, title.Capacity);
                GetClassName(hwnd, klass, klass.Capacity);
                long birth;
                if(!births.TryGetValue(owner,out birth)) {birth=ProcessStartedUtcTicks((int)owner);births[owner]=birth;}
                if (title.Length > 0) result.Add(new DockWindow { Handle = hwnd.ToInt64(), ProcessId = (int)owner, ProcessStartedUtcTicks=birth, Title = title.ToString(), ClassName = klass.ToString(), Visible = IsWindowVisible(hwnd) });
                return true;
            }, IntPtr.Zero);
            return result;
        }

        public static bool Show(DockWindow window, bool maximize = false)
        {
            if (!BelongsToProcess(window)) return false;
            var hwnd = new IntPtr(window.Handle);
            ShowWindowAsync(hwnd, maximize ? 3 : 9);
            return SetForegroundWindow(hwnd);
        }

        public static bool BelongsToProcess(DockWindow window)
        {
            if(window==null || window.ProcessId<=0 || window.ProcessStartedUtcTicks<=0) return false;
            uint owner;
            GetWindowThreadProcessId(new IntPtr(window.Handle), out owner);
            if(owner!=window.ProcessId || ProcessStartedUtcTicks(window.ProcessId)!=window.ProcessStartedUtcTicks) return false;
            GetWindowThreadProcessId(new IntPtr(window.Handle),out owner);
            return owner==window.ProcessId;
        }

        public static void Hide(DockWindow window) { if (BelongsToProcess(window)) ShowWindowAsync(new IntPtr(window.Handle), 0); }
        public static void Label(DockWindow window, string title) { if (BelongsToProcess(window)) SetWindowText(new IntPtr(window.Handle), title); }
        public static void Close(DockWindow window) { if (BelongsToProcess(window)) PostMessage(new IntPtr(window.Handle), 0x0010, IntPtr.Zero, IntPtr.Zero); }

        public static List<string> MenuItems(DockWindow window)
        {
            var result = new List<string>();
            if(!BelongsToProcess(window)) return result;
            ReadMenu(GetMenu(new IntPtr(window.Handle)), result, false, new IntPtr(window.Handle));
            return result;
        }

        public static bool Quit(DockWindow window)
        {
            if (!IsQuitWindow(window)) return false;
            var result = new List<string>();
            if (ReadMenu(GetMenu(new IntPtr(window.Handle)), result, true, new IntPtr(window.Handle))) return true;
            // Some Codex builds only expose the Ctrl+Q accelerator. Queue the
            // chord together, then let the caller observe shutdown separately.
            var input = new[] { KeyStroke(0xA2, false), KeyStroke(0x51, false), KeyStroke(0x51, true), KeyStroke(0xA2, true) };
            foreach (var key in new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C, 0x51 })
                if (GetAsyncKeyState(key) < 0) return false;
            if (!CanReceiveQuitShortcut(window)) return false;
            int size = Marshal.SizeOf(typeof(Input));
            uint sent = SendInput((uint)input.Length, input, size);
            if (sent == input.Length) return true;
            // A partial send may leave synthetic keys down. Release those
            // keys without issuing a second Quit request.
            if (sent == 2) SendInput(2, new[] { input[2], input[3] }, size);
            else if (sent == 1 || sent == 3) SendInput(1, new[] { input[3] }, size);
            return false;
        }

        private static Input KeyStroke(ushort key, bool release)
        {
            return new Input { Type = 1, Data = new InputData {
                Keyboard = new KeyboardInput { Key = key, Flags = release ? 2u : 0u }
            }};
        }

        private static bool IsQuitWindow(DockWindow window)
        {
            if (!BelongsToProcess(window)) return false;
            var hwnd = new IntPtr(window.Handle);
            return IsWindowVisible(hwnd) && !IsIconic(hwnd) && IsWindowEnabled(hwnd);
        }

        internal static bool CanReceiveQuitShortcut(DockWindow window)
        { return IsQuitWindow(window) && GetForegroundWindow() == new IntPtr(window.Handle); }

        private static bool ReadMenu(IntPtr menu, List<string> result, bool invokeQuit, IntPtr window)
        {
            if (menu == IntPtr.Zero) return false;
            for (var i = 0; i < GetMenuItemCount(menu); i++)
            {
                var text = new StringBuilder(512);
                GetMenuString(menu, (uint)i, text, text.Capacity, 0x400);
                var label = text.ToString().Replace("&", "");
                result.Add(label);
                if (invokeQuit && (label.StartsWith("Quit", StringComparison.OrdinalIgnoreCase) || label.StartsWith("Exit", StringComparison.OrdinalIgnoreCase) || label.StartsWith("Beenden", StringComparison.OrdinalIgnoreCase)))
                {
                    var id = GetMenuItemID(menu, i);
                    if (id != uint.MaxValue) return PostMessage(window, 0x0111, new IntPtr(id), IntPtr.Zero);
                }
                if (ReadMenu(GetSubMenu(menu, i), result, invokeQuit, window)) return true;
            }
            return false;
        }

        public static string CanonicalDirectory(string path)
        {
            var full = Path.GetFullPath(path);
            if (!Directory.Exists(full)) throw new DirectoryNotFoundException("Folder does not exist: " + full);
            using (var handle = CreateFile(full, 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero))
            {
                if (handle.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot establish folder identity.");
                var buffer = new StringBuilder(32768);
                var size = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Capacity, 0);
                if (size == 0 || size >= buffer.Capacity) throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot resolve folder identity.");
                var final = buffer.ToString();
                if (final.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) final = @"\\" + final.Substring(8);
                else if (final.StartsWith(@"\\?\", StringComparison.Ordinal)) final = final.Substring(4);
                return final.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            }
        }
    }
}
