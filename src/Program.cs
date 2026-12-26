using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace CodexDock
{
    internal static class Program
    {
        public static ProfileStore Store;
        [STAThread]
        private static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                Store = new ProfileStore(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CodexDock"));
                if (args.Length == 2 && args[0] == "--open")
                {
                    var profile = Store.Read().SingleOrDefault(p => p.Id == args[1]);
                    if (profile == null) throw new ArgumentException("This profile is no longer registered in Codex Dock.");
                    LauncherApplication.Open(profile);
                    return 0;
                }
                if (args.Length > 0) throw new ArgumentException("Usage: CodexDock.exe [--open profile-id]");
                bool created;
                using (var single = new Mutex(true, "Local\\CodexDock.Launcher", out created))
                {
                    if (!created)
                    {
                        foreach (var other in Process.GetProcessesByName(Process.GetCurrentProcess().ProcessName))
                        using (other)
                            if (other.Id != Process.GetCurrentProcess().Id)
                                foreach (var window in Native.Windows(other.Id).Where(w => w.Title == "Codex Dock")) Native.Show(window, maximize: true);
                        return 0;
                    }
                    AdoptRunningProfiles();
                    Application.Run(LauncherApplication.CreateWindow(Store));
                }
                return 0;
            }
            catch (Exception error)
            {
                try { File.WriteAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CodexDock","startup-error.txt"),error.ToString()); } catch { }
                MessageBox.Show(error.Message, "Codex Dock", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        private static void AdoptRunningProfiles()
        {
            var instances = DesktopRuntime.Inventory();
            Store.Update(s =>
            {
                if (!s.Profiles.Any(p => p.IsDefault))
                {
                    if (s.Profiles.Count >= ProfileLimits.Maximum) throw new InvalidOperationException("The default account needs a profile slot. The existing registry was left intact.");
                    s.Profiles.Insert(0, new Profile { Id = "default", Name = "Default", IsDefault = true });
                }
                foreach (var instance in instances)
                {
                    if (s.Profiles.Any(p => DesktopRuntime.Matches(p, instance))) continue;
                    if (instance.IsDefault || s.Profiles.Count >= ProfileLimits.Maximum) continue;
                    var parent = Path.GetDirectoryName(instance.WebDirectory.TrimEnd('\\'));
                    // Adopt an existing isolated profile in place. Never copy auth.
                    if (!Directory.Exists(Path.Combine(parent, "codex"))) continue;
                    s.Profiles.Add(new Profile { Id = Guid.NewGuid().ToString("N"), Name = "Imported " + Path.GetFileName(parent), Root = parent, WebDirectory = instance.WebDirectory });
                }
                return true;
            });
        }
    }
}
