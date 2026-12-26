using System;
using System.Linq;
using System.Drawing;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using CodexDock;

internal static class TaskbarProbe
{
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] private static extern int SHDefExtractIcon(string file,int index,uint flags,out IntPtr large,out IntPtr small,uint sizes);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    private static int NativeIconColors(string resource)
    {
        if(String.IsNullOrEmpty(resource) || !resource.EndsWith(",0",StringComparison.Ordinal)) return 0;
        IntPtr large,small;
        var result=SHDefExtractIcon(resource.Substring(0,resource.Length-2),0,0,out large,out small,(16u<<16)|48u);
        try
        {
            Marshal.ThrowExceptionForHR(result);
            if(large==IntPtr.Zero) return 0;
            using(var borrowed=Icon.FromHandle(large))
            using(var bitmap=borrowed.ToBitmap())
            {
                var colors=new HashSet<int>();
                for(var y=0;y<bitmap.Height;y++) for(var x=0;x<bitmap.Width;x++) if(bitmap.GetPixel(x,y).A>0) colors.Add(bitmap.GetPixel(x,y).ToArgb());
                return colors.Count;
            }
        }
        finally {if(large!=IntPtr.Zero) DestroyIcon(large);if(small!=IntPtr.Zero) DestroyIcon(small);}
    }
    private static int Main(string[] args)
    {
        try
        {
            if(args.Length!=1) throw new ArgumentException("Supply the exact account app PID to inspect.");
            var windows=Native.Windows(Int32.Parse(args[0])).Where(w=>w.ClassName=="Chrome_WidgetWin_1");
            foreach(var window in windows)
            {
                var resource=TaskbarIdentity.ReadProperty(window,"System.AppUserModel.RelaunchIconResource");
                Console.WriteLine(new JavaScriptSerializer().Serialize(new {
                    pid=window.ProcessId,handle=window.Handle,
                    appId=TaskbarIdentity.ReadAppId(window),
                    icon=resource,nativeIconColors=NativeIconColors(resource),
                    command=TaskbarIdentity.ReadProperty(window,"System.AppUserModel.RelaunchCommand"),
                    name=TaskbarIdentity.ReadProperty(window,"System.AppUserModel.RelaunchDisplayNameResource")
                }));
            }
            return 0;
        }
        catch(Exception error) {Console.Error.WriteLine(error.Message);return 1;}
    }
}
