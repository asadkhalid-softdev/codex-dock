using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace CodexDock
{
    [StructLayout(LayoutKind.Sequential)] internal struct PropertyKey
    {
        public Guid Format;
        public uint Id;
        public PropertyKey(uint id) { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"); Id = id; }
    }
    [StructLayout(LayoutKind.Explicit, Size = 24)] internal struct PropertyValue
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public IntPtr Text;
    }
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IWindowPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropertyValue value);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropertyValue value);
        [PreserveSig] int Commit();
    }

    internal static class TaskbarIdentity
    {
        [DllImport("propsys.dll",CharSet=CharSet.Unicode)] private static extern int PSGetPropertyKeyFromName(string name,out PropertyKey key);
        [DllImport("shell32.dll")] private static extern int SHGetPropertyStoreForWindow(IntPtr hwnd, ref Guid iid, out IWindowPropertyStore store);
        [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropertyValue value);
        [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint message, IntPtr wparam, IntPtr lparam, uint flags, uint timeout, out IntPtr result);
        [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
        private static readonly Dictionary<long, Icon> Icons = new Dictionary<long, Icon>();
        private static readonly PropertyKey RelaunchCommand=Key("System.AppUserModel.RelaunchCommand");
        private static readonly PropertyKey RelaunchIcon=Key("System.AppUserModel.RelaunchIconResource");
        private static readonly PropertyKey RelaunchName=Key("System.AppUserModel.RelaunchDisplayNameResource");
        private static readonly PropertyKey AppId=Key("System.AppUserModel.ID");

        private static PropertyKey Key(string canonicalName)
        {
            PropertyKey key;Marshal.ThrowExceptionForHR(PSGetPropertyKeyFromName(canonicalName,out key));return key;
        }

        private static IWindowPropertyStore Store(DockWindow window)
        {
            if (!Native.BelongsToProcess(window)) throw new InvalidOperationException("The account window changed before its identity could be updated.");
            var iid = typeof(IWindowPropertyStore).GUID;
            IWindowPropertyStore store;
            Marshal.ThrowExceptionForHR(SHGetPropertyStoreForWindow(new IntPtr(window.Handle), ref iid, out store));
            return store;
        }

        private static void Set(IWindowPropertyStore store,PropertyKey key,string text)
        {
            var value = text==null ? new PropertyValue() : new PropertyValue { Type = 31, Text = Marshal.StringToCoTaskMemUni(text) };
            try { Marshal.ThrowExceptionForHR(store.SetValue(ref key, ref value)); }
            finally { PropVariantClear(ref value); }
        }

        public static string ReadAppId(DockWindow window)
        { return ReadProperty(window,"System.AppUserModel.ID"); }

        public static string ReadProperty(DockWindow window,string canonicalName)
        {
            var store = Store(window);
            try
            {
                var key = Key(canonicalName);
                PropertyValue value;
                Marshal.ThrowExceptionForHR(store.GetValue(ref key, out value));
                try { return value.Type == 31 ? Marshal.PtrToStringUni(value.Text) : null; }
                finally { PropVariantClear(ref value); }
            }
            finally { Marshal.ReleaseComObject(store); }
        }

        public static void Apply(DockWindow window, string profileId, string name, string iconPath, string relaunchCommand)
        {
            var store = Store(window);
            try
            {
                // Use canonical Windows property names instead of magic IDs.
                // RelaunchCommand=2, IconResource=3, DisplayNameResource=4, ID=5.
                Set(store,RelaunchIcon,iconPath+",0");
                Set(store,RelaunchCommand,String.IsNullOrEmpty(relaunchCommand) ? null : relaunchCommand);
                Set(store,RelaunchName,String.IsNullOrEmpty(relaunchCommand) ? null : "Codex Dock - "+name);
                Set(store,AppId,"CodexDock.Profile."+profileId);
                Marshal.ThrowExceptionForHR(store.Commit());
            }
            finally { Marshal.ReleaseComObject(store); }
            var icon = new Icon(iconPath, new Size(48, 48));
            IntPtr result;
            var hwnd = new IntPtr(window.Handle);
            if (SendMessageTimeout(hwnd, 0x0080, new IntPtr(1), icon.Handle, 2, 1000, out result) == IntPtr.Zero)
            { icon.Dispose(); throw new InvalidOperationException("The profile window did not accept its taskbar icon."); }
            SendMessageTimeout(hwnd, 0x0080, IntPtr.Zero, icon.Handle, 2, 1000, out result);
            Icon old;
            if (Icons.TryGetValue(window.Handle, out old)) old.Dispose();
            Icons[window.Handle] = icon;
            Native.Label(window, "ChatGPT - Codex Dock - " + name);
        }

        public static string CreateIcon(string directory, string profileId, string name, string avatarPath, Color color, string baseIconPath)
        {
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, profileId + ".ico");
            var sizes = new[] { 256, 64, 48, 32, 24, 16 };
            var frames = new List<byte[]>();
            Image avatar = null;
            Bitmap appImage = null;
            try
            {
                if (!String.IsNullOrEmpty(avatarPath) && File.Exists(avatarPath))
                    try { avatar = Image.FromFile(avatarPath); } catch { avatar = null; }
                if (!String.IsNullOrEmpty(baseIconPath) && File.Exists(baseIconPath)) appImage = ReadIconImage(baseIconPath);
                foreach (var size in sizes)
                {
                    using (var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb))
                    using (var graphics = Graphics.FromImage(bitmap))
                    {
                        graphics.SmoothingMode = SmoothingMode.AntiAlias;
                        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        graphics.ScaleTransform(size / 64f, size / 64f);
                        var appRect = new RectangleF(23, 8, 40, 40);
                        if (appImage != null)
                        {
                            graphics.DrawImage(appImage, appRect);
                        }
                        else
                        {
                            using (var brush = new SolidBrush(Color.FromArgb(32, 38, 48))) graphics.FillEllipse(brush, appRect);
                            using (var font = new Font("Consolas", 19, FontStyle.Bold, GraphicsUnit.Pixel))
                            using (var brush = new SolidBrush(Color.White)) graphics.DrawString(">_", font, brush, 26, 17);
                        }
                        var avatarRect = new RectangleF(1, 21, 33, 33);
                        using (var border = new SolidBrush(Color.White)) graphics.FillEllipse(border, 0, 20, 35, 35);
                        using (var brush = new SolidBrush(color)) graphics.FillEllipse(brush, avatarRect);
                        if (avatar != null)
                        {
                            var saved = graphics.Save();
                            using (var clip = new GraphicsPath())
                            {
                                clip.AddEllipse(avatarRect);
                                graphics.SetClip(clip);
                                var side = Math.Min(avatar.Width, avatar.Height);
                                graphics.DrawImage(avatar, avatarRect, new RectangleF((avatar.Width-side)/2f, (avatar.Height-side)/2f, side, side), GraphicsUnit.Pixel);
                            }
                            graphics.Restore(saved);
                        }
                        else
                        {
                            var initial = String.IsNullOrWhiteSpace(name) ? "?" : name.Trim().Substring(0, 1).ToUpperInvariant();
                            using (var font = new Font("Segoe UI", 23, FontStyle.Bold, GraphicsUnit.Pixel))
                            using (var brush = new SolidBrush(Color.White))
                            using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                                graphics.DrawString(initial, font, brush, avatarRect, format);
                        }
                        // .NET Framework Icon.ToBitmap mishandles PNG-compressed
                        // ICO frames. Use native 32-bit DIB frames for every size.
                        frames.Add(IconFrame(bitmap));
                    }
                }
                using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read))
                using (var writer = new BinaryWriter(stream))
                {
                    writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)sizes.Length);
                    var offset = 6 + 16 * sizes.Length;
                    for (var i = 0; i < sizes.Length; i++)
                    {
                        writer.Write((byte)(sizes[i] == 256 ? 0 : sizes[i])); writer.Write((byte)(sizes[i] == 256 ? 0 : sizes[i]));
                        writer.Write((byte)0); writer.Write((byte)0); writer.Write((ushort)1); writer.Write((ushort)32);
                        writer.Write(frames[i].Length); writer.Write(offset); offset += frames[i].Length;
                    }
                    foreach (var frame in frames) writer.Write(frame);
                }
            }
            finally { if (avatar != null) avatar.Dispose(); if (appImage != null) appImage.Dispose(); }
            return path;
        }

        private static Bitmap ReadIconImage(string path)
        {
            // Decode a PNG frame as an image directly. Framework Icon.ToBitmap
            // assumes a DIB for some PNG frame sizes and reads past the buffer.
            var data = File.ReadAllBytes(path);
            using (var reader = new BinaryReader(new MemoryStream(data)))
            {
                if (data.Length < 6 || reader.ReadUInt16()!=0 || reader.ReadUInt16()!=1) throw new IOException("Invalid app icon.");
                var count = reader.ReadUInt16();
                if(count==0 || count>256 || 6+count*16>data.Length) throw new IOException("Invalid app icon directory.");
                var bestSize = 0; var bestOffset = 0; var bestLength = 0;
                for(var i=0;i<count;i++)
                {
                    reader.BaseStream.Position = 6+i*16;
                    var width = reader.ReadByte(); var size = width==0 ? 256 : width;
                    reader.ReadBytes(7); var length = reader.ReadUInt32(); var offset = reader.ReadUInt32();
                    if(length<8 || offset>data.Length || length>data.Length-offset) throw new IOException("Invalid app icon frame.");
                    if(size>bestSize && data[offset]==137 && data[offset+1]==80 && data[offset+2]==78 && data[offset+3]==71)
                    { bestSize=size; bestOffset=(int)offset; bestLength=(int)length; }
                }
                if(bestSize>0)
                using(var stream = new MemoryStream(data,bestOffset,bestLength))
                using(var image = Image.FromStream(stream)) return new Bitmap(image);
            }
            using(var icon = new Icon(path,32,32)) return icon.ToBitmap();
        }

        private static byte[] IconFrame(Bitmap bitmap)
        {
            var size = bitmap.Width;
            var maskStride = ((size + 31) / 32) * 4;
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(40); writer.Write(size); writer.Write(size * 2);
                writer.Write((ushort)1); writer.Write((ushort)32); writer.Write(0);
                writer.Write(size * size * 4 + maskStride * size);
                writer.Write(0); writer.Write(0); writer.Write(0); writer.Write(0);
                for (var y = size - 1; y >= 0; y--)
                    for (var x = 0; x < size; x++)
                    {
                        var pixel = bitmap.GetPixel(x,y);
                        writer.Write(pixel.B); writer.Write(pixel.G); writer.Write(pixel.R); writer.Write(pixel.A);
                    }
                writer.Write(new byte[maskStride * size]);
                return stream.ToArray();
            }
        }
    }
}
