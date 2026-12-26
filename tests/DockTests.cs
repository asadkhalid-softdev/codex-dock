using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Threading;
using System.Diagnostics;
using CodexDock;
using System.Windows.Forms;

internal static class DockTests
{
    [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,SetLastError=true,EntryPoint="RemoveDirectoryW")]
    private static extern bool UnlinkTestJunction(string path);
    private static int checks;
    private static void Assert(bool value,string name) { if (!value) throw new Exception(name); checks++; }
    private static void Throws(Action action,string name)
    { bool threw = false; try { action(); } catch { threw = true; } Assert(threw,name); }

    [STAThread]
    private static int Main(string[] args)
    {
        // Framework Process.StandardInput inherits Console.InputEncoding. Under
        // code page 65001 the default preamble corrupts the first JSON line.
        if (Console.InputEncoding.CodePage == 65001)
            Console.InputEncoding = new System.Text.UTF8Encoding(false);
        if(args.Length==2 && args[0]=="--native-broker-root") return NativeBrokerIntegrationTests.Fixture(args[1]);
        if(args.Length==3 && args[0]=="--hook-readiness-server") return ManagedHookTests.Server(args[1],args[2]);
        if(args.Length==2 && args[0]=="--native-session-root") return NativeProfileSessionsTests.Fixture(args[1]);
        if(args.Length==1 && args[0]=="--provider-metadata-fixture") return ProviderProcessMetadataTests.Fixture();
        if(args.Length==2 && args[0]=="--native-history-root") return NativeHistoryTests.Fixture(args[1],false);
        if(args.Length==2 && args[0]=="--native-history-child") return NativeHistoryTests.Fixture(args[1],true);
        if(args.Length==2 && args[0]=="--native-fence-root") return NativeExecutionFenceTests.Fixture(args[1]);
        if(args.Length==3 && args[0]=="--creation-fixture") return JobProcessTests.Fixture(args);
        if(args.Length==1 && args[0]=="--relay-backend") return HarnessRelayTests.Backend();
        if(args.Length==1 && args[0]=="--inspect-runtime-compatibility") {var clock=Stopwatch.StartNew();var exe=DesktopRuntime.FindExecutable(new System.Collections.Generic.List<DesktopInstance>());DesktopRuntime.CheckCompatibility(exe);Console.WriteLine("Registered app/runtime and bundled core match the pinned baseline; elapsedMs="+clock.ElapsedMilliseconds+". Checkout protection remains separately gated.");return 0;}
        if(args.Length==1 && args[0]=="--inspect-machine-lifetime") {var value=NativeMachineLifetime.Read();Console.WriteLine("Windows restart source="+value.Source+"; bootSequence="+value.BootSequence+"; uptimeMilliseconds="+value.UptimeMilliseconds+"; installation fingerprint valid="+MachineLifetimeWitness.ValidObservation(value));return 0;}
        if(args.Length==3 && args[0]=="--inspect-hook-readiness")
        {
            var store=new ProfileStore(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CodexDock"));
            var profile=store.Read().Single(p=>p.Id==args[1]);var exe=DesktopRuntime.FindExecutable(new List<DesktopInstance>());DesktopRuntime.CheckCompatibility(exe);
            var snapshot=new HookTrustReader(Path.Combine(Path.GetDirectoryName(exe),"resources","codex.exe"),profile,args[2]).Read(args[2],CancellationToken.None);
            var data=(System.Collections.IList)snapshot.Hooks["data"];
            Console.WriteLine("Native read-only hook metadata: featureEnabled="+snapshot.FeatureEnabled+", workspaceEntries="+data.Count+". No definitions, trust, permissions, model turns or commands changed.");return 0;
        }
        if(args.Length==2 && args[0]=="--metadata-server") return TurnReconciliationTests.Server(args[1]);
        if(args.Length>0 && args[0]=="--echo-hook-args") {Console.WriteLine(HookDispatcher.AsciiJson(args.Skip(1).ToArray()));return 0;}
        if(args.Length==3 && args[0]=="--envelope-payload") {Console.WriteLine(args[1]);return Int32.Parse(args[2]);}
        if(args.Length>0 && args[0]=="--monitor-child") {Console.In.ReadLine();return 0;}
        if(args.Length==2 && args[0]=="--enrollment-descendant") {var ms=Int32.Parse(args[1]);if(ms<1 || ms>10000) return 1;Thread.Sleep(ms);return 0;}
        if(args.Length==2 && args[0]=="--validate-registry") {Console.WriteLine("Validated profile registry; count="+new ProfileStore(args[1]).Read().Count);return 0;}
        var root = Path.Combine(Path.GetTempPath(),"CodexDockTests-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            if(args.Length==1 && args[0]=="--test-managed-hooks") {Console.WriteLine("Passed "+ManagedHookTests.Run(root)+" managed hook setup/trust checks.");return 0;}
            if(args.Length==1 && args[0]=="--test-native-sessions") {Console.WriteLine("Passed "+NativeProfileSessionsTests.Run(root)+" native profile startup/recovery checks.");return 0;}
            if(args.Length==1 && args[0]=="--test-native-history") {Console.WriteLine("Passed "+NativeHistoryTests.Run(root)+" historical native lifetime checks.");return 0;}
            if(args.Length==1 && args[0]=="--test-stopped-account") {Console.WriteLine("Passed "+NativeStoppedAccountTests.Run(root)+" stopped-account handoff checks.");return 0;}
            if(args.Length==1 && args[0]=="--test-machine-lifetime") {Console.WriteLine("Passed "+MachineLifetimeTests.Run(root)+" machine lifetime/recovery checks.");return 0;}
            if(args.Length==1 && args[0]=="--test-native-lifecycle") {Application.EnableVisualStyles();Console.WriteLine("Passed "+(JobProcessTests.Run(root)+NativeExecutionFenceTests.Run(root)+NativeBrokerIntegrationTests.Run(root))+" native lifecycle checks.");return 0;}
            if(args.Length==1 && args[0]=="--test-native-broker") {Console.WriteLine("Passed "+NativeBrokerIntegrationTests.Run(root)+" native broker/fence integration checks.");return 0;}
            if(args.Length==1 && args[0]=="--test-native-fence") {Console.WriteLine("Passed "+NativeExecutionFenceTests.Run(root)+" native execution fence checks.");return 0;}
            if(args.Length==1 && args[0]=="--test-job-start") {Console.WriteLine("Passed "+JobProcessTests.Run(root)+" creation-time tracking checks.");return 0;}
            if(args.Length==1 && args[0]=="--test-desktop-harness") {Console.WriteLine("Passed "+DesktopHarnessReaderTests.Run()+" native Desktop connection checks.");return 0;}
            if(args.Length==1 && args[0]=="--test-relay") {Console.WriteLine("Passed "+(HarnessRelayTests.Run()+HarnessProviderTests.Run())+" harness relay/provider checks.");return 0;}
            if(args.Length==1 && args[0]=="--test-harness-admission") {Console.WriteLine("Passed "+HarnessAdmissionTests.Run(root)+" persistent harness admission checks.");return 0;}
            if(args.Length==1 && args[0]=="--test-frontend-gate") {Console.WriteLine("Passed "+HarnessFrontendGateTests.Run()+" frontend admission framing checks.");return 0;}
            if(args.Length==1 && args[0]=="--test-gated-relay") {Console.WriteLine("Passed "+(HarnessFrontendGateTests.Run()+HarnessOutputMuxTests.Run())+" gated relay checks.");return 0;}
            if(args.Length==1 && args[0]=="--test-workspaces") {Console.WriteLine("Passed "+HarnessWorkspaceTests.Run(root)+" current workspace admission checks.");return 0;}
            if(args.Length==1 && args[0]=="--test-thread-creation") {Console.WriteLine("Passed "+HarnessThreadCreationTests.Run(root)+" provisional new-chat admission checks.");return 0;}
            if(args.Length==1 && args[0]=="--test-active-turns") {Console.WriteLine("Passed "+HarnessActiveTurnTests.Run(root)+" active-turn admission checks.");return 0;}
            if(args.Length==1 && args[0]=="--test-provider-metadata") {Console.WriteLine("Passed "+ProviderProcessMetadataTests.Run(root)+" read-only provider metadata checks.");return 0;}
            if(args.Length==1 && args[0]=="--test-provider-state") {Console.WriteLine("Passed "+ProviderStateTests.Run(root)+" provider state/namespace checks.");return 0;}
            if(args.Length==1 && args[0]=="--test-turn-binding") {Console.WriteLine("Passed "+HarnessTurnBinderTests.Run(root)+" native turn correlation checks.");return 0;}
            if(args.Length==1 && args[0]=="--test-compatibility") {Console.WriteLine("Passed "+RuntimeCompatibilityTests.Run(root)+" runtime compatibility checks.");return 0;}
            if(args.Length==1 && args[0]=="--test-desktop-restore") {Console.WriteLine("Passed "+DesktopRestoreTests.Run(root)+" existing-account restore checks.");return 0;}
            if(args.Length==1 && args[0]=="--test-unavailable-broker") {Console.WriteLine("Passed "+UnavailableBrokerTests.Run(root)+" unavailable broker checks.");return 0;}
            if(args.Length==1 && args[0]=="--test-launcher-only") {Application.EnableVisualStyles();Console.WriteLine("Passed "+LauncherOnlyTests.Run(root)+" launcher-only checks.");return 0;}
            if(args.Length==1 && args[0]=="--test-harness") {Console.WriteLine("Passed "+HarnessBrokerTests.Run(root)+" native harness integration checks.");return 0;}
            if(args.Length==1 && args[0]=="--test-completed-tools") {Console.WriteLine("Passed "+CommandReconciliationTests.Run(root)+" command completion checks.");return 0;}
            if(args.Length==1 && args[0]=="--test-turns") {Console.WriteLine("Passed "+TurnReconciliationTests.Run(root)+" turn reconciliation checks.");return 0;}
            if(args.Length==1 && args[0]=="--test-envelope") {Console.WriteLine("Passed "+CommandEnvelopeTests.Run()+" command envelope checks.");return 0;}
            if(args.Length==1 && args[0]=="--test-enrollment") {Console.WriteLine("Passed "+CommandEnrollmentTests.Run(root)+" command enrollment checks.");return 0;}
            if(args.Length==1 && args[0]=="--test-broker") {Console.WriteLine("Passed "+CommandBrokerTests.Run(root)+" command broker checks.");return 0;}
            if(args.Length==1 && args[0]=="--test-reservations") {var reservationFolder=Path.Combine(root,"workspace");Directory.CreateDirectory(reservationFolder);Console.WriteLine("Passed "+CommandTaskTests.Run(root,reservationFolder)+" command reservation checks.");return 0;}
            if(args.Length==1 && args[0]=="--test-checkouts") {Application.EnableVisualStyles();Console.WriteLine("Passed "+CheckoutIntegrationTests.Run(root)+" checkout integration checks.");return 0;}
            Application.EnableVisualStyles();
            foreach(var dark in new[]{false,true})
            using(var host=new Panel())
            {
                var theme=new CodexTheme(dark);host.BackColor=theme.Surface;host.Size=new Size(600,110);
                var opens=0;
                using(var row=new AccountRow(new Profile {Name="Test"},new AccountView {DisplayName="Account & long display name",Email="a.long.account.address@example.test"},theme,()=>opens++,()=>{},()=>{}))
                {
                    host.Controls.Add(row);
                    foreach(var width in new[]{320,580})
                    {
                        row.SetRowWidth(width);
                        Assert(row.Controls.Count==1 && row.Controls[0].Right<=row.Width,"Options fit inside the account row at width "+width);
                        typeof(AccountRow).GetMethod("OnMouseEnter",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(row,new object[]{EventArgs.Empty});
                        using(var bitmap=new Bitmap(row.Width,row.Height))
                        {
                            row.DrawToBitmap(bitmap,row.ClientRectangle);
                            var button=row.Controls[0];
                            Assert(bitmap.GetPixel(button.Left+button.Width/2,button.Top+5).ToArgb()==theme.Hover.ToArgb(),"Hover background stays uniform behind account options, dark="+dark);
                        }
                    }
                    typeof(AccountRow).GetMethod("OnMouseClick",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(row,new object[]{new MouseEventArgs(MouseButtons.Right,1,100,30,0)});
                    Assert(opens==0,"Right click never opens an account");
                    var systemKey=new KeyEventArgs(Keys.Alt|Keys.Space);
                    typeof(AccountRow).GetMethod("OnKeyDown",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(row,new object[]{systemKey});
                    Assert(opens==0 && !systemKey.Handled,"Alt+Space remains a system shortcut instead of opening the account");
                    row.AccessibilityObject.DoDefaultAction();
                    Assert(opens==1,"Accessible account action opens once");
                    row.SetState("Opening window…",false,false);
                    row.AccessibilityObject.DoDefaultAction();
                    Assert(opens==1,"Busy account ignores repeated activation");
                }
            }
            using(var button=new CodexButton())
            {
                var clicks=0;button.Click+=(s,e)=>clicks++;
                typeof(CodexButton).GetMethod("OnKeyDown",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(button,new object[]{new KeyEventArgs(Keys.Alt|Keys.Space)});
                Assert(clicks==0,"Alt+Space never triggers Add account or an options button");
            }
            Assert(ProfileLimits.Maximum==2,"Current product limit is two accounts");
            for(var accountCount=1;accountCount<=ProfileLimits.Maximum;accountCount++)
            {
                var uiStore=new ProfileStore(Path.Combine(root,"ui-"+accountCount));
                for(var i=0;i<accountCount;i++) uiStore.Add("Test account "+i);
                using(var form=new DockForm(uiStore))
                {
                    form.WindowState=FormWindowState.Normal;
                    var handle=form.Handle; form.PerformLayout();
                    var body=form.Controls.Find("AccountRows",true).OfType<FlowLayoutPanel>().Single();
                    body.PerformLayout();
                    Assert(body.Controls.OfType<AccountRow>().Count()==accountCount,"All account rows load at count "+accountCount);
                    Assert(body.Controls.Cast<Control>().All(c=>c.Bottom<=body.ClientSize.Height),"Initial window shows every account without clipping at count "+accountCount);
                    Assert(!body.HorizontalScroll.Visible,"Initial account list never scrolls horizontally at count "+accountCount);
                    var addButton=form.Controls.Find("AddAccount",true).OfType<CodexButton>().Single();
                    Assert(addButton.Enabled==(accountCount<ProfileLimits.Maximum),"Add account is disabled when both slots are occupied");
                    form.Size=form.MinimumSize; form.PerformLayout(); body.PerformLayout();
                    Assert(body.Controls.Cast<Control>().All(c=>c.Right<=body.ClientSize.Width),"Account options remain in view at the minimum window width");
                }
            }
            var store = new ProfileStore(root);
            store.Add("Default");
            var errors = new List<Exception>();
            var workers = Enumerable.Range(0,8).Select(i=>new Thread(()=>
            { try { store.Add("Profile " + i); } catch (InvalidOperationException) { } catch(Exception error) { lock(errors) errors.Add(error); } })).ToList();
            foreach(var worker in workers) worker.Start(); foreach(var worker in workers) worker.Join();
            Assert(errors.Count==0,"Concurrent registry writes must remain valid");
            Assert(store.Read().Count==2,"Concurrent adds cannot exceed the profile cap");
            Assert(store.Read().Select(p=>p.Id).Distinct().Count()==2,"Profiles have unique identities");
            Throws(()=>store.Add("Third"),"Third profile rejected");
            File.WriteAllText(Path.Combine(root,"profiles.json"),"{invalid");
            Throws(()=>store.Read(),"Corrupt registry must not silently reset");
            Assert(File.ReadAllText(Path.Combine(root,"profiles.json"))=="{invalid","Corrupt registry preserved for recovery");
            File.Delete(Path.Combine(root,"profiles.json"));
            Throws(()=>store.Read(),"Missing registry with a backup is not silently reset");
            var isolationStore=new ProfileStore(Path.Combine(root,"isolation"));
            isolationStore.Add("First");isolationStore.Add("Second");
            var registry=Path.Combine(isolationStore.Root,"profiles.json");
            var intact=File.ReadAllText(registry);
            Throws(()=>isolationStore.Update(s=>{s.Profiles[1].WebDirectory=s.Profiles[0].WebDirectory;return true;}),"Two profiles cannot share a Chromium directory");
            Throws(()=>isolationStore.Update(s=>{s.Profiles[1].Root=Path.Combine(s.Profiles[0].Root,"codex","nested");return true;}),"Nested account data cannot overlap another backend home");
            Throws(()=>isolationStore.Update(s=>{s.Profiles[1].WebDirectory=Path.Combine(s.Profiles[1].Root,"app");return true;}),"An isolated profile cannot merge frontend data stores");
            Throws(()=>isolationStore.Update(s=>{s.Profiles[1].WebDirectory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex");return true;}),"Default backend data remains reserved before default adoption");
            Throws(()=>isolationStore.Update(s=>{s.Profiles[1].WebDirectory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"Codex");return true;}),"Default frontend data remains reserved");
            Throws(()=>isolationStore.Update(s=>{s.Profiles[1].Id=s.Profiles[0].Id;return true;}),"Registry mutation cannot duplicate profile IDs");
            Throws(()=>isolationStore.Update(s=>{s.Profiles[1].Id="../escape";return true;}),"Registry IDs cannot redirect local cache paths");
            Throws(()=>isolationStore.Update(s=>{s.Profiles[1].WebDirectory="\\relative-to-drive";return true;}),"Drive-relative data paths are not treated as absolute");
            Throws(()=>isolationStore.Update(s=>{s.Profiles[1].WebDirectory=s.Profiles[0].WebDirectory+".";return true;}),"Ambiguous Win32 suffixes cannot create separate future identities");
            Assert(File.ReadAllText(registry)==intact,"Rejected isolation changes preserve the entire registry");
            var altered=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<DockSettings>(intact);
            altered.Profiles[1].Id=altered.Profiles[0].Id;
            var tampered=new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(altered);File.WriteAllText(registry,tampered);
            Throws(()=>isolationStore.Read(),"A schema-valid but invalid existing registry is rejected on read");
            Assert(File.ReadAllText(registry)==tampered,"Invalid existing profile data is preserved for recovery");
            File.WriteAllText(registry,intact);
            var alias=Path.Combine(root,"isolation-alias");
            var target=isolationStore.Read()[0].Root;
            var junctionCommand="New-Item -ItemType Junction -Path '"+alias.Replace("'","''")+"' -Target '"+target.Replace("'","''")+"' | Out-Null";
            using(var junction=Process.Start(new ProcessStartInfo("powershell.exe","-NoProfile -NonInteractive -Command "+DesktopRuntime.Quote(junctionCommand)) {UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true}))
            {
                var error=junction.StandardError.ReadToEndAsync();
                if(!junction.WaitForExit(10000)) {junction.Kill();throw new Exception("Junction fixture creation timed out.");}
                Assert(junction.ExitCode==0 && String.IsNullOrWhiteSpace(error.GetAwaiter().GetResult()),"Junction fixture created without elevation");
            }
            Assert(ProfileIsolation.PlannedDirectory(Path.Combine(alias,"web","not-created"))==ProfileIsolation.PlannedDirectory(Path.Combine(target,"web","not-created")),"Missing descendants through a junction retain their physical identity");
            Assert(new ProfileStore(alias).Root==Native.CanonicalDirectory(target).TrimEnd('\\'),"Registry aliases resolve to one physical mutex identity");
            Throws(()=>isolationStore.Update(s=>{s.Profiles[1].WebDirectory=Path.Combine(alias,"web");return true;}),"A junction alias cannot bypass frontend isolation");
            using(var window=new Form {Text="Codex Dock identity regression"})
            {
                var handle=window.Handle.ToInt64();
                var captured=Native.Windows(Process.GetCurrentProcess().Id).Single(w=>w.Handle==handle);
                Assert(captured.ProcessStartedUtcTicks==Process.GetCurrentProcess().StartTime.ToUniversalTime().Ticks && Native.BelongsToProcess(captured),"Window captures the kernel process creation identity");
                captured.ProcessStartedUtcTicks--;
                Assert(!Native.BelongsToProcess(captured) && !Native.Quit(captured),"A matching PID with a different creation time cannot receive Quit");
                captured.ProcessStartedUtcTicks=0;
                Assert(!Native.BelongsToProcess(captured),"A legacy window snapshot without creation identity cannot receive actions");
            }
            var folder = Path.Combine(root,"checkout"); var sibling = Path.Combine(root,"checkout-other");
            Directory.CreateDirectory(folder); Directory.CreateDirectory(sibling);
            Assert(DesktopRuntime.SamePath(folder,folder.ToUpperInvariant()+"\\"),"Case and trailing separator normalize");
            Assert(!DesktopRuntime.SamePath(folder,sibling),"Sibling prefix does not alias");
            var profile = new Profile { WebDirectory = folder };
            Assert(DesktopRuntime.Matches(profile,new DesktopInstance { WebDirectory = folder.ToUpperInvariant() }),"Recover isolated process by directory");
            Assert(!DesktopRuntime.Matches(profile,new DesktopInstance { IsDefault = true }),"Default cannot match an isolated account");
            Assert(DesktopRuntime.Matches(new Profile { IsDefault=true },new DesktopInstance { IsDefault=true }),"Default recovery identity");
            var full=new List<DesktopInstance> {new DesktopInstance {IsDefault=true},new DesktopInstance {WebDirectory=folder}};
            Throws(()=>DesktopRuntime.CheckCapacity(new Profile {WebDirectory=sibling},full),"A third running account is refused even when opened outside Dock");
            DesktopRuntime.CheckCapacity(profile,full);
            Assert(true,"An already-running profile can reopen at the two-account limit");
            Assert(DesktopRuntime.Quote("C:\\space dir\\")=="\"C:\\space dir\\\\\"","Quote trailing backslash");
            Assert(DesktopRuntime.Quote("a\"b")=="\"a\\\"b\"","Quote embedded quote");
            Throws(()=>DesktopRuntime.Quote("bad\0value"),"NUL argument rejected");
            var iconPath = TaskbarIdentity.CreateIcon(root,"sample","Sample",null,Color.Teal,null);
            using (var icon = new Icon(iconPath)) Assert(icon.Width>0,"Generated icon loads at default size");
            foreach(var size in new[] {16,24,32,48,64,256})
            using (var icon = new Icon(iconPath,size,size))
            using (var bitmap = icon.ToBitmap()) Assert(bitmap.Width==icon.Width && bitmap.Width >= Math.Min(size,64),"Generated icon converts to bitmap at size "+size);
            using(var window=new Form {Text="Taskbar property regression"})
            {
                var handle=window.Handle.ToInt64();
                var captured=Native.Windows(Process.GetCurrentProcess().Id).Single(w=>w.Handle==handle);
                var taskbarCommand="\"C:\\Example\\CodexDock.exe\" --open sample";
                TaskbarIdentity.Apply(captured,"sample","Sample",iconPath,taskbarCommand);
                Assert(TaskbarIdentity.ReadProperty(captured,"System.AppUserModel.RelaunchIconResource")==iconPath+",0","Windows icon property contains a real icon resource");
                Assert(TaskbarIdentity.ReadProperty(captured,"System.AppUserModel.RelaunchCommand")==taskbarCommand,"Windows relaunch property contains the account command");
                Assert(TaskbarIdentity.ReadProperty(captured,"System.AppUserModel.RelaunchDisplayNameResource")=="Codex Dock - Sample","Windows display-name property contains the account label");
                Assert(TaskbarIdentity.ReadAppId(captured)=="CodexDock.Profile.sample","Taskbar group retains its profile identity");
                TaskbarIdentity.Apply(captured,"sample","Sample",iconPath,null);
                Assert(TaskbarIdentity.ReadProperty(captured,"System.AppUserModel.RelaunchCommand")==null && TaskbarIdentity.ReadProperty(captured,"System.AppUserModel.RelaunchDisplayNameResource")==null,"Optional relaunch command and name are cleared together");
            }
            var installedInstances = DesktopRuntime.Inventory();
            if (installedInstances.Count>0)
            {
                var vendorIcon = Path.Combine(Path.GetDirectoryName(installedInstances[0].Exe),"resources","chatgpt-app-dark.ico");
                var composite = TaskbarIdentity.CreateIcon(root,"vendor","Sample",null,Color.Teal,vendorIcon);
                using(var icon = new Icon(composite,48,48))
                using(var bitmap = icon.ToBitmap()) Assert(bitmap.Width==48,"Installed app glyph composes into readable icon");
            }
            var leases = new List<CheckoutLease>();
            var physical = Native.CanonicalDirectory(folder);
            var lease = CheckoutPolicy.Start(leases,physical,"alpha","turn-1");
            Throws(()=>CheckoutPolicy.Start(leases,physical,"beta","turn-2"),"Another account cannot claim same checkout");
            var subfolder = Path.Combine(folder,"nested"); Directory.CreateDirectory(subfolder);
            Throws(()=>CheckoutPolicy.Start(leases,Native.CanonicalDirectory(subfolder),"beta","turn-3"),"Nested folders collide");
            CheckoutPolicy.Start(leases,Native.CanonicalDirectory(sibling),"beta","worktree-turn");
            Assert(leases.Count==2,"Non-overlapping physical roots can work concurrently");
            CheckoutPolicy.RequestHandoff(leases,physical,"alpha","beta");
            Throws(()=>CheckoutPolicy.Start(leases,physical,"alpha","new-old-turn"),"Pending handoff blocks new owner turns");
            Throws(()=>CheckoutPolicy.Start(leases,physical,"beta","new-target-turn"),"Pending handoff does not prematurely grant target");
            Throws(()=>CheckoutPolicy.CompleteHandoff(leases,physical,"beta",true),"Active turn blocks handoff");
            lease.Turns.Clear(); lease.Tools.Add("tool-1");
            Throws(()=>CheckoutPolicy.CompleteHandoff(leases,physical,"beta",true),"Approval or active tool blocks handoff");
            lease.Tools.Clear(); lease.Children.Add("child-pid-and-start-time");
            Throws(()=>CheckoutPolicy.CompleteHandoff(leases,physical,"beta",true),"Tracked child blocks handoff");
            lease.Children.Clear(); lease.Uncertain=true;
            Throws(()=>CheckoutPolicy.CompleteHandoff(leases,physical,"beta",true),"Uncertainty preserves owner");
            lease.Uncertain=false;
            Throws(()=>CheckoutPolicy.CompleteHandoff(leases,physical,"beta",false),"External process verification required");
            Assert(lease.Owner=="alpha","Rejected transfers preserve ownership");
            CheckoutPolicy.CompleteHandoff(leases,physical,"beta",true);
            Assert(lease.Owner=="beta" && lease.PendingTarget==null,"Explicit idle handoff transfers ownership");
            Throws(()=>CheckoutPolicy.Start(leases,physical,"alpha","late-turn"),"Previous owner blocked after transfer");
            var sourceRoot = Environment.CurrentDirectory;
            if (Directory.Exists(Path.Combine(sourceRoot,"docs")) && File.Exists(Path.Combine(sourceRoot,".git")))
                Assert(CheckoutPolicy.ResolveRoot(Path.Combine(sourceRoot,"docs"))==Native.CanonicalDirectory(sourceRoot),"Linked checkout resolves to its own root, not the shared Git directory");
            var ledgerRoot = Path.Combine(root,"ledger");
            var coordinator = new OwnershipCoordinator(ledgerRoot);
            coordinator.BeginTurn("alpha",folder,"session-1","turn-1");
            var recovered = new OwnershipCoordinator(ledgerRoot);
            Assert(recovered.Read().Leases.Single().Turns.Contains("session-1|turn-1"),"Active turn survives coordinator restart");
            Throws(()=>recovered.BeginTurn("beta",folder,"session-2","turn-1"),"Recovered owner blocks another account");
            recovered.BeforeTool("alpha",folder,"session-1","turn-1","tool-1");
            recovered.RequestHandoff(folder,"alpha","beta");
            recovered.BeforeTool("alpha",folder,"session-1","turn-1","tool-2");
            Assert(recovered.Read().Leases.Single().Tools.Count==2,"Pending handoff allows existing owner turn to finish");
            recovered.AfterTool("alpha","session-1","turn-1","tool-1");
            recovered.AfterTool("alpha","session-1","turn-1","tool-2");
            recovered.ChildActivity("alpha","session-1","turn-1","agent-1",true);
            recovered.EndTurn("alpha","session-1","turn-1",false);
            Throws(()=>recovered.CompleteHandoff(folder,"beta",()=>true),"Persisted child blocks handoff after parent stops");
            recovered.ChildActivity("alpha","session-1","turn-1","agent-1",false);
            var priorRevision = recovered.Read().Revision;
            Throws(()=>recovered.CompleteHandoff(folder,"beta",()=>{ throw new IOException("process snapshot failed"); }),"Process snapshot failure rejects transfer");
            Assert(recovered.Read().Revision==priorRevision && recovered.Read().Leases.Single().Owner=="alpha","Failed proof rolls back entire ownership transaction");
            recovered.CompleteHandoff(folder,"beta",()=>true);
            Assert(new OwnershipCoordinator(ledgerRoot).Read().Leases.Single().Owner=="beta","Completed transfer survives restart");
            checks+=CommandTaskTests.Run(root,folder);
            checks+=JobNotificationTests.Run();
            checks+=EnrollmentPipeTests.Run();
            checks+=CommandEnvelopeTests.Run();
            checks+=SharedCommandTests.Run();
            checks+=CommandEnrollmentTests.Run(root);
            checks+=CommandBrokerTests.Run(root);
            checks+=CheckoutIntegrationTests.Run(root);
            checks+=TurnReconciliationTests.Run(root);
            checks+=CommandReconciliationTests.Run(root);
            checks+=HarnessBrokerTests.Run(root);
            checks+=RuntimeCompatibilityTests.Run(root);
            checks+=DesktopRestoreTests.Run(root);
            checks+=UnavailableBrokerTests.Run(root);
            checks+=LauncherOnlyTests.Run(root);
            checks+=SharedWorkspaceTests.Run(root);
            checks+=HarnessRelayTests.Run();
            checks+=HarnessProviderTests.Run();
            checks+=HarnessAdmissionTests.Run(root);
            checks+=HarnessFrontendGateTests.Run();
            checks+=HarnessWorkspaceTests.Run(root);
            checks+=HarnessThreadCreationTests.Run(root);
            checks+=HarnessActiveTurnTests.Run(root);
            checks+=ProviderProcessMetadataTests.Run(root);
            checks+=ProviderStateTests.Run(root);
            checks+=HarnessOutputMuxTests.Run();
            checks+=HarnessTurnBinderTests.Run(root);
            checks+=DesktopHarnessReaderTests.Run();
            checks+=JobProcessTests.Run(root);
            checks+=NativeExecutionFenceTests.Run(root);
            checks+=NativeBrokerIntegrationTests.Run(root);
            checks+=NativeProfileSessionsTests.Run(root);
            checks+=NativeHistoryTests.Run(root);
            checks+=NativeStoppedAccountTests.Run(root);
            checks+=MachineLifetimeTests.Run(root);
            checks+=ManagedHookTests.Run(root);
            File.Delete(Path.Combine(ledgerRoot,"ownership.json"));
            Throws(()=>new OwnershipCoordinator(ledgerRoot).Read(),"Missing initialized ledger does not reset owner");
            var raceRoot = Path.Combine(root,"race-ledger");
            var raceErrors = new List<Exception>();
            var winnerCount = 0;
            var claimers = Enumerable.Range(0,6).Select(i=>new Thread(()=>
            { try { new OwnershipCoordinator(raceRoot).BeginTurn("account-"+i,folder,"session-"+i,"turn-1"); Interlocked.Increment(ref winnerCount); }
              catch(InvalidOperationException) { } catch(Exception error) { lock(raceErrors) raceErrors.Add(error); } })).ToList();
            foreach(var worker in claimers) worker.Start(); foreach(var worker in claimers) worker.Join();
            Assert(raceErrors.Count==0 && winnerCount==1,"Simultaneous cross-account claims have exactly one winner");
            var hookCoordinator=new OwnershipCoordinator(Path.Combine(root,"hook-ledger"));
            var hookInput=new Dictionary<string,object> {{"cwd",folder},{"session_id","hook-session"},{"turn_id","hook-turn"},{"hook_event_name","UserPromptSubmit"}};
            HookDispatcher.Handle("alpha",hookInput,hookCoordinator,()=>{});
            Throws(()=>HookDispatcher.Handle("beta",hookInput,hookCoordinator,()=>{}),"Prompt hook rejects a second account");
            hookInput["hook_event_name"]="PreToolUse"; hookInput["tool_use_id"]="hook-tool";
            HookDispatcher.Handle("alpha",hookInput,hookCoordinator,()=>{});
            hookInput["hook_event_name"]="PermissionRequest"; hookInput.Remove("tool_use_id"); hookInput["tool_name"]="Bash";
            HookDispatcher.Handle("alpha",hookInput,hookCoordinator,()=>{});
            Assert(hookCoordinator.Read().Leases.Single().Tools.Count==2,"Approval remains active without a tool_use_id field");
            hookInput["hook_event_name"]="PostToolUse"; hookInput["tool_use_id"]="hook-tool";
            HookDispatcher.Handle("alpha",hookInput,hookCoordinator,()=>{});
            Assert(hookCoordinator.Read().Leases.Single().Tools.Count==0,"Tool completion clears its approval wait marker");
            hookInput["hook_event_name"]="Stop"; HookDispatcher.Handle("alpha",hookInput,hookCoordinator,()=>{});
            Assert(hookCoordinator.Read().Leases.Single().Turns.Count==0,"Stop hook ends the recorded turn");
            hookInput["hook_event_name"]="UserPromptSubmit";
            Throws(()=>HookDispatcher.Handle("alpha",hookInput,hookCoordinator,()=>{ throw new IOException("tracking lost"); }),"Missing tracking evidence blocks new prompts");
            var hookJson=new System.Web.Script.Serialization.JavaScriptSerializer();
            var permissionBlock=hookJson.Deserialize<Dictionary<string,object>>(HookDispatcher.Block("PermissionRequest","conflict"));
            var permissionOutput=(Dictionary<string,object>)permissionBlock["hookSpecificOutput"];
            Assert(Convert.ToString(((Dictionary<string,object>)permissionOutput["decision"])["behavior"])=="deny","Permission denial uses the documented approval schema");
            Assert(AccountIdentity.AllowedPhoto(new Uri("https://chatgpt.com/backend-api/profile-image")),"Official profile image host allowed");
            Assert(!AccountIdentity.AllowedPhoto(new Uri("https://chatgpt.com.evil.example/photo.png")),"Lookalike photo host rejected");
            Assert(!AccountIdentity.AllowedPhoto(new Uri("http://chatgpt.com/photo.png")),"Unencrypted profile image rejected");
            Assert(!AccountIdentity.AllowedPhoto(new Uri("https://user:secret@chatgpt.com/photo.png")),"Credential-bearing photo URL rejected");
            var brokenPhoto=Path.Combine(root,"broken-photo.png"); File.WriteAllText(brokenPhoto,"not an image");
            var safeIcon=TaskbarIdentity.CreateIcon(root,"broken-photo-test","Test",brokenPhoto,Color.Teal,null);
            using(var icon=new Icon(safeIcon,48,48))
            using(var bitmap=icon.ToBitmap()) Assert(bitmap.Width==48,"A damaged cached photo falls back without crashing icon generation");
            var quotedRoot=Path.Combine(root,"user's folder with spaces"); Directory.CreateDirectory(quotedRoot);
            var quotedExe=Path.Combine(quotedRoot,"Hook Echo.exe"); File.Copy(System.Reflection.Assembly.GetExecutingAssembly().Location,quotedExe);
            var echoArgs=new[]{"C:\\Users\\O'Neil\\project folder","Unicode-ä-test"};
            var command=HookCommandLine.PowerShell(quotedExe,new[]{"--echo-hook-args"}.Concat(echoArgs).ToArray());
            var shell=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"WindowsPowerShell","v1.0","powershell.exe");
            var echoStart=new ProcessStartInfo(shell,"-NoProfile -NonInteractive -Command "+DesktopRuntime.Quote(command)) {UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            using(var echo=Process.Start(echoStart))
            {
                var output=echo.StandardOutput.ReadToEndAsync(); var error=echo.StandardError.ReadToEndAsync();
                if(!echo.WaitForExit(10000)) {echo.Kill();throw new Exception("PowerShell hook quoting test timed out.");}
                Assert(echo.ExitCode==0 && String.IsNullOrWhiteSpace(error.GetAwaiter().GetResult()),"PowerShell launches a quoted hook executable");
                var echoed=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<string[]>(output.GetAwaiter().GetResult());
                Assert(echoed.SequenceEqual(echoArgs),"Hook invocation preserves spaces, apostrophes, and Unicode arguments");
            }
            Assert(!TaskProcessTracker.VerifyIdle(new Profile {Id="test"},new List<TrackedProcessGroup> {new TrackedProcessGroup {Account="test",ExecutionScope="external-exec-server-prototype"}}),"Unverified execution paths cannot provide an idle proof");
            using(var monitor=new RuntimeMonitor())
            {
                if(monitor.ProcessEventsAvailable)
                {
                    var observedStarts=new HashSet<int>(); var observedStops=new HashSet<int>();
                    monitor.ProcessObserved+=(id,started)=>{lock(observedStarts) {if(started) observedStarts.Add(id);else observedStops.Add(id);}};
                    var fakeApp=Path.Combine(root,"ChatGPT.exe"); File.Copy(System.Reflection.Assembly.GetExecutingAssembly().Location,fakeApp);
                    using(var watched=Process.Start(new ProcessStartInfo(fakeApp,"--monitor-child") {UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true}))
                    {
                        try
                        {
                            var startWait=Stopwatch.StartNew(); bool seenStart=false;
                            while(startWait.ElapsedMilliseconds<5000) {lock(observedStarts) seenStart=observedStarts.Contains(watched.Id);if(seenStart) break;Thread.Sleep(25);}
                            Assert(seenStart,"Native lifecycle monitor observes the new process ID");
                        }
                        finally {watched.StandardInput.WriteLine();watched.StandardInput.Flush();if(!watched.WaitForExit(3000)) watched.Kill();}
                        var stopWait=Stopwatch.StartNew(); bool seenStop=false;
                        while(stopWait.ElapsedMilliseconds<5000) {lock(observedStarts) seenStop=observedStops.Contains(watched.Id);if(seenStop) break;Thread.Sleep(25);}
                        Assert(seenStop,"Native lifecycle monitor observes the exited process ID");
                    }
                }
                else Console.WriteLine("Process event subscription unavailable; periodic discovery fallback remains enabled. "+monitor.ProcessEventDiagnostic);
            }
            Console.WriteLine("Passed " + checks + " checks."); return 0;
        }
        catch(Exception error) { Console.Error.WriteLine(error); return 1; }
        finally
        {
            // Only the uniquely created test root is removed.
            if(Path.GetDirectoryName(root)==Path.GetTempPath().TrimEnd('\\') && Path.GetFileName(root).StartsWith("CodexDockTests-"))
            {
                var alias=Path.Combine(root,"isolation-alias");
                try
                {
                    if((File.GetAttributes(alias)&FileAttributes.ReparsePoint)!=0 && !UnlinkTestJunction(alias))
                        throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error(),"Could not unlink the test junction.");
                }
                catch(FileNotFoundException) { }
                catch(DirectoryNotFoundException) { }
                Directory.Delete(root,true);
            }
        }
    }
}
