using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using CodexDock;

internal static class CheckoutIntegrationTests
{
    private static int checks;
    private sealed class Policy {public volatile bool Ready=true;public volatile int Idle;public int Queries;}
    private static void Assert(bool value,string name) {if(!value) throw new Exception(name);checks++;}
    private static void Throws(Action action,string name) {bool failed=false;try {action();}catch {failed=true;}Assert(failed,name);}
    private static IEnumerable<Control> Descendants(Control host)
    {foreach(Control child in host.Controls) {yield return child;foreach(var nested in Descendants(child)) yield return nested;}}
    private static CodexButton Button(Form form,string text) {return Descendants(form).OfType<CodexButton>().Single(b=>b.Text==text);}
    private static void WaitFor(Func<bool> condition,string reason)
    {var watch=Stopwatch.StartNew();while(!condition()) {Application.DoEvents();if(watch.ElapsedMilliseconds>=5000) throw new Exception(reason);Thread.Sleep(10);}}
    public static int Run(string root)
    {
        checks=0;
        var state=Path.Combine(root,"checkout-integration");var folder=Path.Combine(root,"checkout-workspace");Directory.CreateDirectory(folder);
        var profiles=new ProfileStore(state);var alpha=profiles.Add("Alpha");var beta=profiles.Add("Beta");
        var coordinator=new OwnershipCoordinator(state);coordinator.BeginTurn(alpha.Id,folder,"session","turn");
        var policy=new Policy();
        {
            Action<Profile> ready=p=>{if(!policy.Ready) throw new IOException("Live validation is pending.");};
            Func<Profile,string,bool> idle=(p,cwd)=>{Interlocked.Increment(ref policy.Queries);if(policy.Idle==2) throw new IOException("Native verification failed.");return policy.Idle==1;};
            using(var protection=new CheckoutProtection(profiles,ready,idle))
            {
                Assert(protection.StartupError==null,"Checkout controller starts its broker with a supplied readiness and native proof policy");
                protection.Request(alpha.Id,folder,beta.Id);
                Assert(coordinator.Read().Leases.Single().Owner==alpha.Id && coordinator.Read().Leases.Single().PendingTarget==beta.Id,"IPC handoff request preserves the owner and records one target");
                Throws(()=>protection.Complete(alpha.Id,folder,beta.Id),"An active model turn blocks broker handoff before native verification");
                Assert(policy.Queries==0,"Blocked active work never substitutes an idle callback for lifecycle evidence");
                Throws(()=>protection.Cancel(beta.Id,folder),"Another account cannot cancel an owner's pending handoff");
                coordinator.EndTurn(alpha.Id,"session","turn",false);
                Throws(()=>protection.Complete(alpha.Id,folder,beta.Id),"A false native proof preserves the current owner");
                policy.Idle=2;
                Throws(()=>protection.Complete(alpha.Id,folder,beta.Id),"A failed native query preserves pending ownership");
                policy.Idle=1;policy.Ready=false;
                Assert(protection.Read().ReadinessErrors.Values.All(v=>v=="Live validation is pending."),"Status exposes an unavailable runtime without declaring it ready");
                Throws(()=>protection.Complete(alpha.Id,folder,beta.Id),"Fresh readiness failure blocks transfer despite an earlier ready status");
                policy.Ready=true;
                protection.Complete(alpha.Id,folder,beta.Id);
                Assert(coordinator.Read().Leases.Single().Owner==beta.Id && coordinator.Read().Leases.Single().PendingTarget==null,"IPC completion transfers ownership atomically after fresh checks");
                protection.Request(beta.Id,folder,alpha.Id);protection.Cancel(beta.Id,folder);
                Assert(coordinator.Read().Leases.Single().Owner==beta.Id && coordinator.Read().Leases.Single().PendingTarget==null,"Cancelling a requested handoff retains its owner");

                foreach(var dark in new[]{false,true})
                using(var form=new CheckoutForm(protection,profiles,p=>p.Name,new CodexTheme(dark)))
                {
                    // Creating controls and pumping this fixture's messages does
                    // not open a real account window or change installed hooks.
                    // Render a real laid-out window without taking keyboard
                    // focus, showing a taskbar entry, or displaying any pixels.
                    form.ShowInTaskbar=false;form.Opacity=0;form.Show();Application.DoEvents();
                    form.ApplySnapshot(protection.Read());
                    var grid=Descendants(form).OfType<DataGridView>().Single();
                    Assert(grid.Rows.Count==1 && Convert.ToString(grid.Rows[0].Cells["Account"].Value)=="Beta","Ownership view identifies the current account in both palettes");
                    foreach(var size in new[]{new Size(720,440),new Size(880,490)})
                    {
                        form.ClientSize=size;form.PerformLayout();
                        foreach(var panel in Descendants(form).OfType<FlowLayoutPanel>()) panel.PerformLayout();
                        Assert(Descendants(form).OfType<CodexButton>().All(b=>b.Right<=b.Parent.ClientSize.Width && b.Bottom<=b.Parent.ClientSize.Height),"Checkout action controls remain fully visible at "+size+", dark="+dark);
                    }
                    policy.Ready=false;form.ApplySnapshot(protection.Read());
                    Assert(!Button(form,"Request handoff").Enabled && !Button(form,"Complete handoff").Enabled,"An unavailable runtime disables UI admission and transfer");
                    policy.Ready=true;
                    var unavailable=protection.Read();unavailable.ReconciliationDiagnostic="Some recorded model activity has no available completion metadata. Its checkout ownership is preserved.";
                    form.ApplySnapshot(unavailable);
                    Assert(Descendants(form).OfType<Label>().Any(l=>l.Text.Contains("no available completion metadata")),"The ownership view displays unavailable completion evidence in both palettes");
                    form.ApplySnapshot(protection.Read());
                    Assert(Button(form,"Request handoff").Enabled,"Ready checkout selection exposes its handoff request action");
                    Button(form,"Request handoff").PerformClick();
                    WaitFor(()=>coordinator.Read().Leases.Single().PendingTarget==alpha.Id,"Checkout UI did not request the selected account.");
                    WaitFor(()=>Button(form,"Cancel handoff").Enabled,"Checkout UI did not refresh its pending handoff.");
                    var processStatus=protection.Read();processStatus.NativeTracking=true;
                    processStatus.NativeActivity=new Dictionary<string,NativeKernelActivity> {{beta.Id,new NativeKernelActivity {Verified=true,Work=new[]{new NativeProcessIdentity {Pid=1,Birth=1},new NativeProcessIdentity {Pid=2,Birth=2}}}}};
                    form.ApplySnapshot(processStatus);
                    Assert(!Button(form,"Complete handoff").Enabled && Descendants(form).OfType<Label>().Any(l=>l.Text.Contains("2 account processes")),"Persistent process blockers are visible and prevent a misleading complete action");
                    using(var image=new Bitmap(form.Width,form.Height)) {form.DrawToBitmap(image,new Rectangle(0,0,image.Width,image.Height));image.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"checkout-blocked-"+(dark ? "dark" : "light")+".png"));}
                    processStatus.NativeActivity[beta.Id]=new NativeKernelActivity {Verified=false,Work=new NativeProcessIdentity[0]};form.ApplySnapshot(processStatus);
                    Assert(!Button(form,"Complete handoff").Enabled && Descendants(form).OfType<Label>().Any(l=>l.Text.Contains("could not be verified")),"An unavailable kernel snapshot is not presented as an empty process group");
                    processStatus.NativeActivity=null;form.ApplySnapshot(processStatus);
                    Assert(!Button(form,"Complete handoff").Enabled,"Older native status without process evidence cannot enable completion");
                    processStatus.NativeActivity=new Dictionary<string,NativeKernelActivity> {{beta.Id,new NativeKernelActivity {Verified=true,Work=new NativeProcessIdentity[0]}}};form.ApplySnapshot(processStatus);
                    Assert(Button(form,"Complete handoff").Enabled,"An empty display snapshot allows a fresh completion check, not an automatic transfer");
                    processStatus.ReadinessErrors[beta.Id]="The source account is stopped.";processStatus.HandoffSourceErrors[beta.Id]=null;
                    form.ApplySnapshot(processStatus);
                    Assert(Button(form,"Complete handoff").Enabled,"A certified stopped source can request a fresh handoff without being ready for new work");
                    processStatus.ReadinessErrors[alpha.Id]="Open the destination account first.";form.ApplySnapshot(processStatus);
                    Assert(!Button(form,"Complete handoff").Enabled,"A stopped source never substitutes for destination account readiness");
                    processStatus.ReadinessErrors[alpha.Id]=null;processStatus.HandoffSourceErrors[beta.Id]="Shutdown could not be verified.";form.ApplySnapshot(processStatus);
                    Assert(!Button(form,"Complete handoff").Enabled,"Unknown shutdown provenance blocks completion even with an empty display snapshot");
                    processStatus.HandoffSourceErrors[beta.Id]=null;processStatus.ReadinessErrors[beta.Id]=null;form.ApplySnapshot(processStatus);
                    policy.Idle=0;Button(form,"Complete handoff").PerformClick();
                    WaitFor(()=>Descendants(form).OfType<Label>().Any(l=>l.Text.Contains("unverified activity")),"Native proof rejection did not reach the ownership UI.");
                    Assert(coordinator.Read().Leases.Single().Owner==beta.Id,"A clickable UI snapshot cannot bypass fresh native verification");
                    Button(form,"Cancel handoff").PerformClick();
                    WaitFor(()=>coordinator.Read().Leases.Single().PendingTarget==null,"Checkout UI did not cancel its requested transfer.");
                    WaitFor(()=>Button(form,"Request handoff").Enabled,"Checkout UI did not restore its request controls.");
                    using(var image=new Bitmap(form.Width,form.Height)) {form.DrawToBitmap(image,new Rectangle(0,0,image.Width,image.Height));image.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"checkout-"+(dark ? "dark" : "light")+".png"));}
                }
            }
            using(var unavailable=new CheckoutProtection(profiles,ready,null))
            {
                unavailable.Request(beta.Id,folder,alpha.Id);
                Throws(()=>unavailable.Complete(beta.Id,folder,alpha.Id),"No native verifier means no handoff, even with no recorded activity");
                unavailable.Cancel(beta.Id,folder);
            }
        }
        var sessionEnd=new OwnershipCoordinator(Path.Combine(root,"session-end"));
        sessionEnd.BeginTurn("alpha",folder,"ended-session","turn");sessionEnd.BeforeTool("alpha",folder,"ended-session","turn","tool");
        sessionEnd.ChildActivity("alpha","ended-session","turn","child",true);
        sessionEnd.BeginTurn("alpha",folder,"unrelated-session","turn");
        HookDispatcher.Handle("alpha",new Dictionary<string,object>{{"hook_event_name","SessionEnd"},{"session_id","ended-session"}},sessionEnd,()=>{throw new Exception("Completion must not invoke admission gating.");},true);
        var remaining=sessionEnd.Read().Leases.Single();
        Assert(remaining.Turns.SequenceEqual(new[]{"unrelated-session|turn"}) && remaining.Tools.Count==1 && remaining.Children.Count==1,"Native SessionEnd closes only its session while preserving unrelated turns, tools and children");
        HookDispatcher.Handle("alpha",new Dictionary<string,object>{{"hook_event_name","SessionEnd"},{"session_id","unrelated-session"}},sessionEnd,()=>{},true);
        sessionEnd.RequestHandoff(folder,"alpha","beta");
        Throws(()=>sessionEnd.CompleteHandoff(folder,"beta",()=>true),"An ended session does not release a checkout with remaining activity");
        sessionEnd.AfterTool("alpha","ended-session","turn","tool");sessionEnd.ChildActivity("alpha","ended-session","turn","child",false);
        sessionEnd.CompleteHandoff(folder,"beta",()=>true);
        Assert(sessionEnd.Read().Leases.Single().Owner=="beta","An ended session can hand off only after its separate activity barriers finish");
        return checks;
    }
}
