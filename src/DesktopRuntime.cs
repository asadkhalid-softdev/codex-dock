using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace CodexDock
{
    internal sealed class DesktopInstance
    {
        public int Pid;
        public long Birth;
        public string Exe;
        public string WebDirectory;
        public bool IsDefault;
        public List<DockWindow> Windows;
    }

    internal static class DesktopRuntime
    {
        public const string ValidatedBundleHash = "36acca2d6950ab55fdd3bc3ece373d034cc931fb5ec219c0e454a41a9d9a1c27";

        // Windows command-line quoting, including a trailing backslash before a quote.
        public static string Quote(string value)
        {
            if (value == null || value.IndexOf('\0') >= 0) throw new ArgumentException("Invalid command-line argument.");
            var result = new StringBuilder("\"");
            var slashes = 0;
            foreach (var c in value)
            {
                if (c == '\\') { slashes++; continue; }
                if (c == '"') result.Append('\\', slashes * 2 + 1);
                else result.Append('\\', slashes);
                result.Append(c); slashes = 0;
            }
            result.Append('\\', slashes * 2); result.Append('"');
            return result.ToString();
        }

        public static List<DesktopInstance> Inventory()
        {
            // Electron helpers can exit while WMI is collecting their details.
            // Retry the whole snapshot; never omit an unresolved live process
            // when deciding whether another account can safely be launched.
            for(var attempt=0;;attempt++)
            {
                try { return InventoryOnce(); }
                catch(IOException) { if(attempt>=2) throw; Thread.Sleep(100); }
            }
        }

        private static List<DesktopInstance> InventoryOnce()
        {
            var result = new List<DesktopInstance>();
            using (var search = new ManagementObjectSearcher("SELECT ProcessId, ExecutablePath, CommandLine FROM Win32_Process WHERE Name='ChatGPT.exe'"))
            using (var processes = search.Get())
            foreach (ManagementObject item in processes)
            {
                using (item)
                {
                    var exe = Convert.ToString(item["ExecutablePath"]);
                    var command = Convert.ToString(item["CommandLine"]);
                    if (String.IsNullOrEmpty(exe) || String.IsNullOrEmpty(command)) throw new IOException("Cannot inspect a running ChatGPT process. Dock will not start another account until process discovery succeeds.");
                    if (!exe.Contains("OpenAI.Codex_") || !exe.EndsWith("\\app\\ChatGPT.exe", StringComparison.OrdinalIgnoreCase)) continue;
                    if (Regex.IsMatch(command, @"(?:^|\s)--type(?:=|\s)")) continue;
                    var match = Regex.Match(command, "--user-data-dir(?:=|\\s+)(?:\"([^\"]+)\"|([^\\s]+))");
                    var web = match.Success ? Path.GetFullPath(match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value) : null;
                    var pid = Convert.ToInt32(item["ProcessId"]);
                    var birth=Native.ProcessStartedUtcTicks(pid);
                    if(birth<=0) throw new IOException("A running account exited during discovery. Retry without starting a replacement.");
                    result.Add(new DesktopInstance { Pid = pid, Birth = birth, Exe = exe, WebDirectory = web, IsDefault = web == null,
                        Windows = Native.Windows(pid).Where(w => w.ClassName == "Chrome_WidgetWin_1").ToList() });
                }
            }
            return result;
        }

        public static bool Matches(Profile profile, DesktopInstance instance)
        {
            if (profile.IsDefault) return instance.IsDefault;
            return instance.WebDirectory != null && SamePath(profile.WebDirectory, instance.WebDirectory);
        }

        public static bool SamePath(string a, string b)
        {
            if (Directory.Exists(a) && Directory.Exists(b))
                return String.Equals(Native.CanonicalDirectory(a), Native.CanonicalDirectory(b), StringComparison.OrdinalIgnoreCase);
            return String.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        public static string FindExecutable(List<DesktopInstance> instances)
        { return FindRegisteredExecutable(false); }

        private static string FindRegisteredExecutable(bool launcherOnly)
        {
            // Ask Windows for the currently registered package, even when an older
            // process survived an update. Do not silently launch an obsolete copy.
            var query="$dockPackage = Get-AppxPackage -Name OpenAI.Codex | Sort-Object Version -Descending | Select-Object -First 1; "+
                "$dockPrimary = Get-AppxPackage -Name 'OpenAI.CodexPrimaryRuntime*' | Sort-Object Version -Descending | Select-Object -First 1; "+
                "[pscustomobject]@{InstallLocation=$dockPackage.InstallLocation;DesktopPackage=$dockPackage.PackageFullName;PrimaryRuntime=$dockPrimary.PackageFullName} | ConvertTo-Json -Compress";
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"), "-NoProfile -NonInteractive -Command "+Quote(query))
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var process = Process.Start(start))
            {
                var output = process.StandardOutput.ReadToEndAsync();
                var errors = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(15000)) {process.Kill();process.WaitForExit(2000);throw new IOException("Windows package discovery timed out. Existing account windows were left running.");}
                var response = output.GetAwaiter().GetResult().Trim();
                var error = errors.GetAwaiter().GetResult();
                if (process.ExitCode != 0 || !String.IsNullOrWhiteSpace(error) || String.IsNullOrWhiteSpace(response))
                    throw new IOException("Windows could not locate the installed Codex Desktop package.");
                var installation=new JavaScriptSerializer().Deserialize<DesktopInstallation>(response);
                if(installation==null || String.IsNullOrWhiteSpace(installation.InstallLocation)) throw new IOException("Windows did not report an installed Codex Desktop location.");
                if (launcherOnly)
                    RuntimeCompatibility.RequireLauncherPackages(installation.DesktopPackage, installation.PrimaryRuntime);
                else
                    RuntimeCompatibility.RequirePackages(installation.DesktopPackage, installation.PrimaryRuntime);
                var exe = Path.Combine(installation.InstallLocation, "app", "ChatGPT.exe");
                if (!File.Exists(exe)) throw new FileNotFoundException("The installed Codex Desktop executable was not found.");
                return exe;
            }
        }

        internal static string CheckInstalledLauncher()
        {
            var exe = FindRegisteredExecutable(true);
            string bundle, core;
            if (!RuntimeCompatibility.TryGetLauncherAssetHashes(exe, out bundle, out core))
                throw new IOException("Unknown Codex package.");
            RuntimeCompatibility.RequireAssets(exe, bundle, core);
            return exe;
        }

        public static void CheckCompatibility(string exe)
        {
            RuntimeCompatibility.RequireAssets(exe,ValidatedBundleHash,RuntimeCompatibility.CoreHash);
            RuntimeCompatibility.RequireCoreOverride(Environment.GetEnvironmentVariable("CODEX_CLI_PATH"),RuntimeCompatibility.CoreHash);
            RuntimeCompatibility.RequireCoreOverride(Environment.GetEnvironmentVariable("CODEX_APP_RUNTIME_CLI_PATH"),RuntimeCompatibility.CoreHash);
        }

        public static void Open(Profile profile,Action<Profile,string,List<DesktopInstance>> guardedStart=null)
        { Open(profile, guardedStart, null); }

        internal static void OpenThread(Profile profile, WorkspaceChat chat)
        {
            Guid id;
            if (!Guid.TryParseExact(chat.Id, "D", out id) || !WorkspaceIndex.StillVisible(profile, chat))
                throw new IOException("This chat is no longer available in its owning account.");
            Open(profile, null, "codex://threads/" + id.ToString("D"));
        }

        private static void Open(Profile profile, Action<Profile,string,List<DesktopInstance>> guardedStart, string threadUri)
        {
            using (var mutex = new Mutex(false, "Local\\CodexDock.DesktopLaunch"))
            {
                bool acquired = false;
                try
                {
                    try { acquired = mutex.WaitOne(20000); } catch (AbandonedMutexException) { acquired = true; }
                    if (!acquired) throw new IOException("Another account window is still opening. Try again shortly.");
                    var instances = Inventory();
                    Action openDefault = profile.IsDefault && guardedStart == null ? new Action(() => DefaultDesktopActivation.Open(threadUri)) : null;
                    bool launcherOnly = guardedStart == null;
                    if (OpenSelected(profile, instances, all => FindRegisteredExecutable(launcherOnly),
                        (p, exe, all) => { if (launcherOnly) Start(p, exe, all, threadUri); else guardedStart(p, exe, all); },
                        (p, instance) => RestoreExisting(p, instance, openDefault, launcherOnly, threadUri), openDefault)) return;
                    if (openDefault != null)
                    {
                        WaitForDefaultWindow(profile, null);
                        return;
                    }
                    var watch = Stopwatch.StartNew();
                    while (watch.ElapsedMilliseconds < 12000)
                    {
                        if (Inventory().Any(i => Matches(profile, i))) return;
                        Thread.Sleep(300);
                    }
                    throw new IOException("The account window did not appear in process discovery. Check Desktop before retrying.");
                }
                finally { if (acquired) mutex.ReleaseMutex(); }
            }
        }

        // Existing windows belong to the executable that created them, not a
        // newer registered package. Custom launches still use package validation.
        internal static bool OpenSelected(Profile profile,List<DesktopInstance> instances,Func<List<DesktopInstance>,string> find,
            Action<Profile,string,List<DesktopInstance>> launch,Action<Profile,DesktopInstance> restore, Action openDefault = null)
        {
            var matching=instances.Where(i=>Matches(profile,i)).ToList();
            if(matching.Count>1) throw new IOException("More than one native window process matches this account. No account was opened.");
            if(matching.Count==1) {restore(profile,matching[0]);return true;}
            CheckCapacity(profile,instances);
            if (profile.IsDefault && openDefault != null) { openDefault(); return false; }
            var exe=find(instances);launch(profile,exe,instances);return false;
        }

        internal static bool RestoreRunning(Profile profile)
        {
            using(var mutex=new Mutex(false,"Local\\CodexDock.DesktopLaunch"))
            {
                var acquired=false;
                try
                {
                    try {acquired=mutex.WaitOne(20000);}catch(AbandonedMutexException) {acquired=true;}
                    if(!acquired) throw new IOException("Another account window is still opening.");
                    var matches=Inventory().Where(i=>Matches(profile,i)).ToList();
                    if(matches.Count>1) throw new IOException("More than one window process matches this account.");
                    if(matches.Count==0) return false;
                    RestoreExisting(profile,matches[0]);return true;
                }
                finally {if(acquired) mutex.ReleaseMutex();}
            }
        }

        internal static void QuitRunning(Profile profile, bool launcherOnly)
        {
            using (var mutex = new Mutex(false, "Local\\CodexDock.DesktopLaunch"))
            {
                bool acquired = false;
                try
                {
                    try { acquired = mutex.WaitOne(20000); }
                    catch (AbandonedMutexException) { acquired = true; }
                    if (!acquired) throw new IOException("An account window is still opening. Try Quit again shortly.");

                    var matching = Inventory().Where(candidate => Matches(profile, candidate)).ToList();
                    if (matching.Count == 0) return;
                    if (matching.Count > 1) throw new IOException("More than one process matches this account. Dock could not pick a Quit target.");

                    var instance = matching[0];
                    using (var process = Process.GetProcessById(instance.Pid))
                    {
                        // Retain this process object while restoring and waiting.
                        var handle = process.Handle;
                        if (process.HasExited || process.StartTime.ToUniversalTime().Ticks != instance.Birth)
                            throw new IOException("The account process changed. Try Quit again.");
                        Action openDefault = profile.IsDefault && launcherOnly ? DefaultDesktopActivation.Open : (Action)null;
                        RestoreExisting(profile, instance, openDefault, launcherOnly);

                        var clock = Stopwatch.StartNew();
                        bool requestedFocus = false;
                        while (clock.ElapsedMilliseconds < 5000 && !process.HasExited)
                        {
                            var windows = Native.Windows(instance.Pid).Where(window =>
                                window.ClassName == "Chrome_WidgetWin_1" && window.ProcessStartedUtcTicks == instance.Birth).ToList();
                            var target = windows.FirstOrDefault(Native.CanReceiveQuitShortcut);
                            if (target != null)
                            {
                                if (!Native.Quit(target))
                                    throw new IOException("Dock could not deliver Quit. Use File > Quit in the account window.");
                                if (!process.WaitForExit(10000))
                                    throw new IOException("The account did not exit after Quit. You can reopen its window to check it.");
                                return;
                            }

                            // Native activation may show the window just before
                            // moving focus to it. Only focus a visible window.
                            var visible = windows.FirstOrDefault(window => window.Visible);
                            if (visible != null && !requestedFocus)
                            {
                                requestedFocus = true;
                                Native.Show(visible);
                            }
                            Thread.Sleep(100);
                        }

                        if (!process.HasExited)
                            throw new IOException("Dock could not focus the account window for Quit. Open it and use File > Quit.");
                    }
                }
                finally { if (acquired) mutex.ReleaseMutex(); }
            }
        }

        private static void RestoreExisting(Profile profile,DesktopInstance instance, Action openDefault = null, bool launcherOnly = false, string threadUri = null)
        {
            using(var process=Process.GetProcessById(instance.Pid))
            {
                if(instance.Birth<=0 || process.HasExited || process.StartTime.ToUniversalTime().Ticks!=instance.Birth ||
                    !String.Equals(process.MainModule.FileName,instance.Exe,StringComparison.OrdinalIgnoreCase) || !Matches(profile,instance))
                    throw new IOException("The account window changed identity. No replacement was launched.");
                var windows=Native.Windows(instance.Pid).Where(w=>w.ClassName=="Chrome_WidgetWin_1" && w.ProcessStartedUtcTicks==instance.Birth).ToList();
                // Focusing an already-visible window requires no new runtime
                // execution. Never use raw ShowWindow to unhide Electron:
                // that previously left its renderer in the hidden state.
                var visible=windows.FirstOrDefault(w=>w.Visible);
                if(threadUri == null && visible!=null && Native.Show(visible)) return;
                if (profile.IsDefault && openDefault != null)
                {
                    if (!Native.ProcessAlive(instance.Pid, instance.Birth))
                        throw new IOException("The default account exited before activation. Open it again from Dock.");
                    openDefault();
                    WaitForDefaultWindow(profile, instance);
                    return;
                }
                if(threadUri == null && windows.Count==0) throw new IOException("The account is running without a restorable window. No duplicate was launched.");
                string bundleHash, coreHash;
                if ((!launcherOnly && RuntimeCompatibility.PackageNameFromExecutable(instance.Exe) != RuntimeCompatibility.DesktopPackage) ||
                    !RuntimeCompatibility.TryGetLauncherAssetHashes(instance.Exe, out bundleHash, out coreHash))
                    throw new IOException("This account is running an unvalidated Desktop build. Its hidden window needs compatibility revalidation; existing work was left running.");
                var core=RuntimeCompatibility.ExistingActivationCore(instance.Exe,bundleHash,coreHash,
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"OpenAI","Codex","bin"));
                if(!Native.ProcessAlive(instance.Pid,instance.Birth)) throw new IOException("The existing account exited before activation. No retry was attempted.");
                try
                {
                    using(var activation=Process.Start(ActivationSettings(profile,instance.Exe,core,threadUri))) {}
                }
                catch (Win32Exception error)
                {
                    if (error.NativeErrorCode != 14001) throw;
                    if (!launcherOnly || profile.IsDefault) throw;
                    // The retired package may no longer have its side-by-side assembly.
                    // Send the activation through the verified replacement, using the
                    // original user-data directory for Electron's single-instance lock.
                    var replacement = CheckInstalledLauncher();
                    var activationInfo = ReplacementActivation(profile, instance, Inventory(), replacement, threadUri);
                    if (!Native.ProcessAlive(instance.Pid,instance.Birth))
                        throw new IOException("This profile exited during the update. Try opening it again.");
                    using (var hop = Process.Start(activationInfo))
                    {
                        if (!hop.WaitForExit(10000))
                            throw new IOException("Codex did not finish forwarding the request. Check the profile before retrying.");
                    }
                    var clock = Stopwatch.StartNew();
                    while (clock.ElapsedMilliseconds < 8000)
                    {
                        if (Native.Windows(instance.Pid).Any(w => w.ProcessStartedUtcTicks == instance.Birth &&
                            w.ClassName == "Chrome_WidgetWin_1" && w.Visible)) return;
                        Thread.Sleep(150);
                    }
                    throw new IOException("The older Codex window did not return after the update. No work was stopped.", error);
                }
                if(!Native.ProcessAlive(instance.Pid,instance.Birth)) throw new IOException("The original account ended during activation. Its managed startup source must be re-established before more work can start.");
            }
        }

        internal static ProcessStartInfo ReplacementActivation(Profile profile, DesktopInstance original,
            List<DesktopInstance> inventory, string replacement, string threadUri)
        {
            var matches = inventory.Where(i => Matches(profile,i)).ToList();
            if (profile.IsDefault || original.IsDefault || !Matches(profile,original) || matches.Count != 1 ||
                matches[0].IsDefault || matches[0].Pid != original.Pid || matches[0].Birth != original.Birth ||
                !String.Equals(matches[0].Exe,original.Exe,StringComparison.OrdinalIgnoreCase) ||
                String.Equals(original.Exe,replacement,StringComparison.OrdinalIgnoreCase))
                throw new IOException("Cannot verify a unique running profile and a replacement Codex installation.");
            return ActivationSettings(profile,replacement,Path.Combine(Path.GetDirectoryName(replacement),"resources","codex.exe"),threadUri);
        }

        private static void WaitForDefaultWindow(Profile profile, DesktopInstance original)
        {
            var watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < 12000)
            {
                var matching = Inventory().Where(instance => Matches(profile, instance)).ToList();
                if (matching.Count == 1)
                {
                    var instance = matching[0];
                    if (original != null && (instance.Pid != original.Pid || instance.Birth != original.Birth))
                        throw new IOException("The original default account changed during activation. Check its window before retrying.");
                    if (instance.Windows.Any(window => window.Visible && window.ProcessStartedUtcTicks == instance.Birth))
                        return;
                }
                Thread.Sleep(300);
            }
            throw new IOException("Windows did not show a single default account window. Check Codex Desktop before retrying.");
        }

        internal static ProcessStartInfo ActivationSettings(Profile profile,string exe,string core=null,string threadUri=null)
        {
            var start=LaunchSettings(profile,exe);
            if (threadUri != null) start.Arguments += " " + Quote(threadUri);
            // This hop targets an already-running, asset-verified instance.
            // A newer default account can supply incompatible ambient CLI
            // overrides; the activation hop uses this app's bundled CLI.
            foreach(var key in new[]{"CODEX_CLI_PATH","CODEX_APP_RUNTIME_CLI_PATH","CODEX_DOCK_DESKTOP_RELAY_REFERENCE","CODEX_DOCK_DESKTOP_RELAY_SHA256","CODEX_DOCK_DESKTOP_RELAY_SNAPSHOT"})
                start.EnvironmentVariables.Remove(key);
            if(core!=null) {start.EnvironmentVariables["CODEX_CLI_PATH"]=core;start.EnvironmentVariables["CODEX_APP_RUNTIME_CLI_PATH"]=core;}
            return start;
        }

        internal static void CheckCapacity(Profile profile,List<DesktopInstance> instances)
        {
            if (!instances.Any(i => Matches(profile, i)) && instances.Count >= ProfileLimits.Maximum)
                throw new InvalidOperationException(ProfileLimits.Maximum+" Codex account windows are already running. Quit one from the tray before opening another.");
        }

        private static void Start(Profile profile, string exe, List<DesktopInstance> instances, string threadUri)
        {
            CheckCapacity(profile,instances);
            string bundleHash, coreHash;
            if (!RuntimeCompatibility.TryGetLauncherAssetHashes(exe, out bundleHash, out coreHash))
                throw new IOException("The isolated profile needs a verified Codex Desktop installation.");
            RuntimeCompatibility.RequireAssets(exe, bundleHash, coreHash);
            var core = Path.Combine(Path.GetDirectoryName(exe), "resources", "codex.exe");
            using (var process = Process.Start(ActivationSettings(profile, exe, core, threadUri))) { }
        }

        internal static ProcessStartInfo LaunchSettings(Profile profile,string exe)
        {
            var start = new ProcessStartInfo(exe) { UseShellExecute = false, WindowStyle = ProcessWindowStyle.Normal };
            if (!profile.IsDefault)
            {
                Directory.CreateDirectory(profile.WebDirectory);
                Directory.CreateDirectory(Path.Combine(profile.Root, "codex"));
                start.Arguments = "--user-data-dir=" + Quote(profile.WebDirectory);
                start.EnvironmentVariables["CODEX_HOME"] = Path.Combine(profile.Root, "codex");
                start.EnvironmentVariables["CODEX_SQLITE_HOME"] = Path.Combine(profile.Root, "codex", "sqlite");
                start.EnvironmentVariables["CODEX_ELECTRON_USER_DATA_PATH"] = Path.Combine(profile.Root, "app");
            }
            else
            {
                // Dock itself can inherit another profile's environment. Default
                // launch must deliberately restore the user's default home.
                start.EnvironmentVariables["CODEX_HOME"] = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
                start.EnvironmentVariables.Remove("CODEX_SQLITE_HOME");
                start.EnvironmentVariables.Remove("CODEX_ELECTRON_USER_DATA_PATH");
            }
            return start;
        }
    }
}
