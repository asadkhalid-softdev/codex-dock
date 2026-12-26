using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
using CodexDock;

internal static class NativeExecutionFenceTests
{
    private static int checks;
    private static void Assert(bool value,string label) {if(!value) throw new Exception(label);checks++;}
    private static void Throws(Action action,string label) {var failed=false;try {action();}catch {failed=true;}Assert(failed,label);}
    public static int Fixture(string directory)
    {
        File.WriteAllText(Path.Combine(directory,"ready"),"");
        var clock=Stopwatch.StartNew();
        while(!File.Exists(Path.Combine(directory,"launch")) && clock.ElapsedMilliseconds<8000) Thread.Sleep(10);
        if(!File.Exists(Path.Combine(directory,"launch"))) return 2;
        using(var child=Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,"--enrollment-descendant 2000") {UseShellExecute=false,CreateNoWindow=true}))
        {
            var childPath=Path.Combine(directory,"child.json");
            File.WriteAllText(childPath+".pending",new JavaScriptSerializer().Serialize(new {pid=child.Id,birth=child.StartTime.ToUniversalTime().Ticks}));
            File.Move(childPath+".pending",childPath);
            clock.Restart();
            while(!File.Exists(Path.Combine(directory,"release")) && clock.ElapsedMilliseconds<8000) Thread.Sleep(10);
            return File.Exists(Path.Combine(directory,"release")) ? 0 : 2;
        }
    }
    private static NativeFenceRecord Copy(NativeFenceRecord record)
    {var json=new JavaScriptSerializer();return json.Deserialize<NativeFenceRecord>(json.Serialize(record));}
    private static void Change(ProcessGroup group,NativeFenceRecord record,Action<NativeFenceRecord> action,string label)
    {
        var changed=Copy(record);action(changed);
        Throws(()=>NativeExecutionFence.Restore(group,changed,"fixture","runtime",()=>true),label);
    }
    public static int Run(string root)
    {
        checks=0;
        var directory=Path.Combine(root,"native-fence");Directory.CreateDirectory(directory);
        var guard=true;var closed=true;
        var name="Local\\CodexDock.NativeFenceTest."+Guid.NewGuid().ToString("N");
        using(var group=ProcessGroup.Create(name))
        {
            Throws(()=>NativeExecutionFence.BeginGuardedStartup(group,"fixture","runtime",()=>false,()=>true),"A missing admission guard cannot begin native tracking");
            Throws(()=>NativeExecutionFence.BeginGuardedStartup(group,"fixture","runtime",()=>true,()=>false),"Open execution admission cannot be retroactively called a guarded start");
            var fence=NativeExecutionFence.BeginGuardedStartup(group,"fixture","runtime",()=>guard,()=>closed);
            Assert(!fence.Read().Verified && !fence.Read().KernelQuiescent,"A not-yet-started native root is unknown rather than idle");
            var executable=System.Reflection.Assembly.GetExecutingAssembly().Location;
            using(var process=JobProcess.Start(new ProcessStartInfo(executable,"--native-fence-root "+DesktopRuntime.Quote(directory)) {UseShellExecute=false,CreateNoWindow=true},group))
            {
                try
                {
                    var birth=process.StartTime.ToUniversalTime().Ticks;var retained=group.KeepAliveIn(process.Id,birth);
                    fence.BindRoot(process,process.Id,birth,retained);
                    var startup=Stopwatch.StartNew();
                    while(!File.Exists(Path.Combine(directory,"ready")) && startup.ElapsedMilliseconds<8000) Thread.Sleep(10);
                    if(!File.Exists(Path.Combine(directory,"ready"))) throw new Exception("The native fixture did not finish starting.");
                    using(var lateGroup=ProcessGroup.Create("Local\\CodexDock.NativeFenceTest."+Guid.NewGuid().ToString("N")))
                    {
                        var late=NativeExecutionFence.BeginGuardedStartup(lateGroup,"late","runtime",()=>true,()=>true);
                        lateGroup.Add(process);
                        var lateHandle=lateGroup.KeepAliveIn(process.Id,birth);
                        Throws(()=>late.BindRoot(process,process.Id,birth,lateHandle),"A process attached after creation cannot claim complete startup coverage");
                    }
                    Assert(!fence.Read().Verified,"A live root without a first-tool infrastructure seal is not idle proof");
                    Throws(()=>NativeExecutionFence.BeginGuardedStartup(group,"late","runtime",()=>true,()=>true),"An already-running group cannot manufacture closed-start provenance");
                    fence.BeforeFirstManagedTool();closed=false;
                    Assert(fence.Read().KernelQuiescent,"A guarded pre-tool seal recognizes only startup infrastructure");
                    var saved=fence.Export();
                    Assert(saved.SealedBeforeFirstTool && saved.AdmissionClosedAtCreation && saved.Infrastructure.Any(p=>p.Pid==process.Id && p.Birth==birth),"Recovery metadata includes the initial infrastructure creation identities");
                    File.WriteAllText(Path.Combine(directory,"launch"),"");
                    var childPath=Path.Combine(directory,"child.json");var clock=Stopwatch.StartNew();
                    while(!File.Exists(childPath) && clock.ElapsedMilliseconds<2500) Thread.Sleep(10);
                    var childMetadata=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(childPath));
                    using(var child=Process.GetProcessById((int)childMetadata["pid"]))
                    {
                        var pinnedChild=child.Handle;
                        var active=fence.Read();
                        Assert(active.Verified && !active.KernelQuiescent && active.Work.Any(p=>p.Pid==child.Id && p.Birth==Convert.ToInt64(childMetadata["birth"])),"An actual descendant appearing after the seal blocks kernel quiescence");
                        fence.BeforeFirstManagedTool();
                        Assert(!fence.Read().KernelQuiescent,"Repeated pre-tool events cannot absorb active work into infrastructure");
                        var mutable=fence.Export();mutable.Infrastructure.Clear();
                        Assert(fence.Read().Work.Any(p=>p.Pid==child.Id),"Changing exported metadata cannot mutate the live infrastructure seal");
                        using(var reopened=ProcessGroup.Open(name))
                        {
                            var recovered=NativeExecutionFence.Restore(reopened,saved,"fixture","runtime",()=>guard);
                            saved.Infrastructure.Clear();
                            Assert(recovered.Read().Work.Any(p=>p.Pid==child.Id),"A recovered observer detects the same native child without sharing caller-owned metadata");
                            var valid=fence.Export();
                            Change(reopened,valid,r=>r.RuntimeStamp="changed","A changed runtime invalidates saved lifetime provenance");
                            Change(reopened,valid,r=>r.AdmissionClosedAtCreation=false,"Recovery rejects a profile started without a closed admission gate");
                            Change(reopened,valid,r=>r.SealedBeforeFirstTool=false,"Recovery cannot turn an unsealed qualification into idle proof");
                            Change(reopened,valid,r=>r.ObservationLost=true,"Recorded observation loss preserves the barrier after recovery");
                            Change(reopened,valid,r=>r.RootBirth++,"Recovery rejects a changed native root creation identity");
                            Change(reopened,valid,r=>r.Infrastructure.Add(r.Infrastructure[0]),"Duplicate infrastructure PIDs invalidate the seal");
                            using(var other=ProcessGroup.Create("Local\\CodexDock.NativeFenceTest."+Guid.NewGuid().ToString("N")))
                            {
                                var wrong=other.KeepAliveIn(process.Id,birth);
                                Change(reopened,valid,r=>r.RetainedHandle=wrong,"Recovery rejects a retained reference to another native object");
                                other.VerifyRetainedHandle(process.Id,birth,wrong);
                                Assert(true,"Rejected recovery leaves the unrelated native reference intact");
                            }
                            var ended=child.WaitForExit(4000) && child.ExitCode==0;
                            var quiescence=Stopwatch.StartNew();
                            while(!recovered.Read().KernelQuiescent && quiescence.ElapsedMilliseconds<3000) Thread.Sleep(10);
                            Assert(ended && recovered.Read().KernelQuiescent,"A fresh native-empty delta resolves only after the actual child exits normally");
                            guard=false;
                            Assert(!fence.Read().Verified && fence.Export().ObservationLost,"Losing the admission guard invalidates the lifetime proof");
                            guard=true;
                            Assert(!fence.Read().Verified,"Guard restoration alone cannot erase a recorded unguarded interval");
                            File.WriteAllText(Path.Combine(directory,"release"),"");
                            Assert(process.WaitForExit(3000) && process.ExitCode==0 && !recovered.Read().Verified,"Native root exit becomes unknown rather than handing off from an empty group");
                        }
                    }
                }
                finally
                {
                    File.WriteAllText(Path.Combine(directory,"release"),"");
                    process.WaitForExit(9000);
                }
            }
        }
        return checks;
    }
}
