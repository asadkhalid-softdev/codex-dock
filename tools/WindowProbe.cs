using System;
using System.Linq;
using System.Drawing;
using System.IO;
using System.Web.Script.Serialization;
using CodexDock;
using System.Runtime.InteropServices;

internal static class WindowProbe
{
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window,uint message,IntPtr parameter,IntPtr value);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetSystemMenu(IntPtr window,bool revert);
    [DllImport("user32.dll")] private static extern uint GetMenuState(IntPtr menu,uint command,uint flags);
    private static void Main(string[] args)
    {
        int pid = args.Length > 1 ? int.Parse(args[1]) : 0;
        var windows = Native.Windows(pid).Where(w => w.ClassName == "Chrome_WidgetWin_1").ToList();
        if (args.Length > 2 && args[0] == "title") foreach (var w in windows) Native.Label(w, args[2]);
        if (args.Length > 2 && args[0] == "badge")
        {
            var path = TaskbarIdentity.CreateIcon(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CodexDock", "research", "icons"), "beta", args[2], null, Color.FromArgb(13, 135, 125), null);
            foreach (var w in windows) { TaskbarIdentity.Apply(w, "beta", args[2], path, null); Console.WriteLine("AppUserModelId=" + TaskbarIdentity.ReadAppId(w)); }
        }
        if (args.Length > 0 && args[0] == "show") foreach (var w in windows) Native.Show(w);
        if (args.Length > 0 && args[0] == "close") foreach (var w in windows) Native.Close(w);
        if (args.Length > 0 && args[0] == "minimize") foreach (var w in windows)
            if(Native.BelongsToProcess(w)) PostMessage(new IntPtr(w.Handle),0x0112,new IntPtr(0xf020),IntPtr.Zero);
        if (args.Length > 0 && args[0] == "state")
        {
            Console.WriteLine(new JavaScriptSerializer().Serialize(windows.Select(w=>new {window=w,
                enabled=IsWindowEnabled(new IntPtr(w.Handle)),minimized=IsIconic(new IntPtr(w.Handle)),
                closeMenuState=GetMenuState(GetSystemMenu(new IntPtr(w.Handle),false),0xf060,0),
                minimizeMenuState=GetMenuState(GetSystemMenu(new IntPtr(w.Handle),false),0xf020,0)})));
            return;
        }
        if (args.Length > 0 && args[0] == "quit") foreach (var w in windows) Native.Quit(w);
        if (args.Length > 0 && args[0] == "menu") foreach (var w in windows) Console.WriteLine(new JavaScriptSerializer().Serialize(Native.MenuItems(w)));
        Console.WriteLine(new JavaScriptSerializer().Serialize(windows));
    }
}
