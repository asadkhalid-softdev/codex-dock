using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using CodexDock;

internal static class CommandBrokerProbe
{
    private static int Main(string[] args)
    {
        try
        {
            if((args.Length!=5 && args.Length!=6) || args[0]!="--run" || (args.Length==6 && args[5]!="--reconcile-turns"))
                throw new ArgumentException("Supply --run fixture-registry workspace-beta holder-pid creation-ticks [--reconcile-turns].");
            var root=Path.GetFullPath(args[1]);
            if(!Path.GetFileName(root).StartsWith("enrollment-fixture-",StringComparison.Ordinal)) throw new IOException("A fresh, separately named fixture registry is required.");
            var workspace=Native.CanonicalDirectory(args[2]);
            if(!workspace.EndsWith(@"\CodexDock\feasibility\workspace-beta\",StringComparison.OrdinalIgnoreCase)) throw new IOException("Only the dedicated beta workspace is supported.");
            var holderPid=Int32.Parse(args[3]);var holderBirth=Int64.Parse(args[4]);
            var realProfiles=new ProfileStore(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CodexDock")).Read();
            var realBeta=realProfiles.Single(p=>!p.IsDefault && DesktopRuntime.SamePath(p.Root,Path.GetDirectoryName(workspace.TrimEnd('\\'))+"\\beta"));
            Action<Profile> requireHolder=p=>
            {
                var instances=DesktopRuntime.Inventory().Where(i=>DesktopRuntime.Matches(realBeta,i)).ToList();
                if(instances.Count!=1 || instances[0].Pid!=holderPid || Native.ProcessStartedUtcTicks(holderPid)!=holderBirth)
                    throw new IOException("The exact beta profile holder is no longer available.");
                DesktopRuntime.CheckCompatibility(instances[0].Exe);
            };
            var profiles=new ProfileStore(root);
            if(profiles.Read().Count==0) profiles.Add("Beta enrollment fixture");
            var fixtureProfile=profiles.Read().Single();
            var helper=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"DockEnroll.exe");
            requireHolder(fixtureProfile);
            var json=new JavaScriptSerializer();
            Func<Profile,TurnCompletionSource> turnSource=null;
            if(args.Length==6) turnSource=p=>
            {
                requireHolder(p);
                var instance=DesktopRuntime.Inventory().Single(i=>i.Pid==holderPid && DesktopRuntime.Matches(realBeta,i));
                var core=Path.Combine(Path.GetDirectoryName(instance.Exe),"resources","codex.exe");
                return new TurnCompletionSource
                {
                    Reader=new AppServerTurnReader(core,AccountIdentity.Home(realBeta),workspace,true),
                    StillCurrent=()=>{requireHolder(p);return true;}
                };
            };
            using(var broker=CommandBroker.CreateEnrollmentFixture(profiles,helper,requireHolder,p=>new CommandHolder {Pid=holderPid,Birth=holderBirth},null,turnSource))
            {
                var coordinator=new OwnershipCoordinator(root);
                var hook=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"DockHook.exe");
                var infoPath=Path.Combine(profiles.Root,"fixture-info.json");
                if(File.Exists(infoPath))
                {
                    var previous=json.Deserialize<System.Collections.Generic.Dictionary<string,object>>(File.ReadAllText(infoPath));
                    object registered;if(previous.TryGetValue("hookExecutable",out registered) && File.Exists(Convert.ToString(registered))) hook=Convert.ToString(registered);
                }
                var info=new {ready=true,registry=profiles.Root,profileId=fixtureProfile.Id,workspace=workspace,holderPid=holderPid,holderBirth=holderBirth,hookExecutable=hook};
                File.WriteAllText(Path.Combine(profiles.Root,"fixture-info.json"),json.Serialize(info));
                Console.WriteLine(json.Serialize(info));Console.Out.Flush();
                string line;
                while((line=Console.ReadLine())!=null && line!="stop")
                {
                    if(line!="status") {Console.WriteLine("{}");Console.Out.Flush();continue;}
                    var status=CommandBrokerClient.Status(root);var state=status.State;
                    Console.WriteLine(json.Serialize(new {diagnostic=broker.Diagnostic,reconciliationDiagnostic=status.ReconciliationDiagnostic,revision=state.Revision,
                        leases=state.Leases.Select(l=>new {root=l.Root,owner=l.Owner,turns=l.Turns.Count,tools=l.Tools.Count,children=l.Children.Count,uncertain=l.Uncertain}),
                        commands=state.CommandTasks.Select(t=>
                        {
                            int[] members=null;string error=null;
                            if(t.State=="tracking" && t.Reference!=null)
                                try {using(var group=ProcessGroup.CopyFromProcess(t.Reference.HolderPid,t.Reference.HolderStartedUtcTicks,t.Reference.Handle)) members=group.ProcessIds().ToArray();}
                                catch(Exception) {error="Native snapshot unavailable; no completion inferred.";}
                            return new {id=t.Id,state=t.State,protocol=t.Protocol,holderPid=t.Reference==null ? 0 : t.Reference.HolderPid,nativeMembers=members,nativeError=error};
                        })}));Console.Out.Flush();
                }
            }
            return 0;
        }
        catch(Exception error) {Console.Error.WriteLine(error.GetType().Name+": "+error.Message);return 1;}
    }
}
