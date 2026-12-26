using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using CodexDock;

internal static class LauncherOnlyTests
{
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr window);
    private static int checks;
    private static void Assert(bool value,string name) {if(!value) throw new Exception(name);checks++;}
    private static IEnumerable<Control> Descendants(Control parent)
    {foreach(Control control in parent.Controls) {yield return control;foreach(var child in Descendants(control)) yield return child;}}
    internal static int Run(string root)
    {
        checks=0;
        using (var hidden = new Form { Text = "Hidden account quit fixture" })
        {
            long handle = hidden.Handle.ToInt64();
            using (var self = Process.GetCurrentProcess())
            {
                var captured = Native.Windows(self.Id).Single(window => window.Handle == handle);
                Assert(!Native.Quit(captured) && !Native.Windows(self.Id).Single(window => window.Handle == handle).Visible,
                    "The native Quit helper never exposes a hidden window to send input.");
            }
        }
        var profiles=ProviderStateTests.Profiles(Path.Combine(root,"launcher-only"));
        var marker=Path.Combine(profiles.Root,"managed-mode.json");var ledger=Path.Combine(profiles.Root,"ownership.json");
        File.WriteAllText(marker,"intentionally invalid legacy marker");File.WriteAllText(ledger,"intentionally invalid legacy ledger");
        using(var window=LauncherApplication.CreateWindow(profiles))
        {
            var controls=Descendants(window).ToArray();
            Assert(controls.OfType<AccountRow>().Count()==2,"The launcher creates both profile rows without consulting checkout state.");
            Assert(!controls.Any(c=>c.Text=="Checkouts" || c.AccessibleName=="Manage checkout ownership"),"The normal launcher has no checkout button.");
            Assert(controls.Any(c=>c.Text=="Choose an account to open its window."),"The launcher shows normal account guidance instead of an unavailable guard warning.");
            Assert(!File.Exists(Path.Combine(profiles.Root,"command-broker.json")),"Normal startup creates no checkout broker descriptor.");
            Assert(File.ReadAllText(marker)=="intentionally invalid legacy marker" && File.ReadAllText(ledger)=="intentionally invalid legacy ledger","Unrelated legacy metadata is not read, reset or rewritten during launcher startup.");
            var tray=(NotifyIcon)typeof(DockForm).GetField("tray",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(window);
            Assert(!tray.ContextMenuStrip.Items.Cast<ToolStripItem>().Any(item=>item.Text.Contains("Checkout")),"The normal tray exposes no checkout ownership action.");
            Assert(tray.Icon.Size == SystemInformation.SmallIconSize, "The tray loads a Dock icon at the native small-icon size.");
            using (var icon = tray.Icon.ToBitmap())
            {
                var mint = 0;
                var ivory = 0;
                for (var y = 0; y < icon.Height; y++)
                    for (var x = 0; x < icon.Width; x++)
                    {
                        var pixel = icon.GetPixel(x, y);
                        if (pixel.A > 180 && pixel.G > 170 && pixel.G > pixel.R + 30) mint++;
                        if (pixel.A > 180 && pixel.R > 175 && pixel.G > 175 && pixel.B > 160) ivory++;
                    }
                Assert(mint >= 10 && ivory >= 10 && icon.GetPixel(0, 0).A == 0,
                    "The Dock knot keeps both ribbon colors and its transparent corners at tray size.");
            }
            window.ShowInTaskbar = false;
            window.Opacity = 0;
            window.Show();
            Assert(window.WindowState == FormWindowState.Maximized && IsZoomed(window.Handle), "Dock starts with a maximized Windows window.");
            window.WindowState = FormWindowState.Normal;
            window.Close();
            Assert(!window.IsDisposed && !window.Visible, "Closing Dock still hides it to the tray.");
            tray.ContextMenuStrip.Items.Cast<ToolStripItem>().Single(item => item.Text == "Open Codex Dock").PerformClick();
            Assert(window.Visible && IsZoomed(window.Handle), "Opening from the tray maximizes a previously restored Dock window.");
            window.WindowState = FormWindowState.Minimized;
            using (var self = Process.GetCurrentProcess())
            {
                var running = Native.Windows(self.Id).Single(item => item.Handle == window.Handle.ToInt64());
                Native.Show(running, maximize: true);
            }
            Application.DoEvents();
            Assert(window.Visible && IsZoomed(window.Handle), "Activating an already running Dock maximizes its minimized window.");
        }
        var executable=Path.Combine(Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location),"DockCleanup.exe");
        foreach(var option in new[]{"--prepare","--install","--verify"})
        using(var process=Process.Start(new ProcessStartInfo(executable,option+" nonexistent-profile") {UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true}))
        {
            var output=process.StandardOutput.ReadToEndAsync();var errors=process.StandardError.ReadToEndAsync();
            if(!process.WaitForExit(5000)) {process.Kill();throw new Exception("Owned cleanup fixture did not finish.");}
            Assert(process.ExitCode!=0 && errors.GetAwaiter().GetResult().Contains("only removes registered Dock hooks"),"Cleanup rejects "+option+" before inspecting any real profile.");output.GetAwaiter().GetResult();
        }
        return checks;
    }
}
