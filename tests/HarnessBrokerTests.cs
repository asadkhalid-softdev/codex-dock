using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CodexDock;

internal static class HarnessBrokerTests
{
    private static int checks;
    private static void Assert(bool value,string name) {if(!value) throw new Exception(name);checks++;}
    private static void Throws(Action action,string name) {bool failed=false;try {action();}catch {failed=true;}Assert(failed,name);}
    private static Dictionary<string,object> Input(string hook,string cwd,string session="session",string tool="tool")
    {
        return new Dictionary<string,object> {{"hook_event_name",hook},{"cwd",cwd},{"session_id",session},{"turn_id","turn"},
            {"tool_use_id",tool},{"tool_name","Bash"},{"tool_input",new Dictionary<string,object>{{"command","Write-Output 'NATIVE_COMMAND'"}}}};
    }
    public static int Run(string root)
    {
        checks=0;
        var profiles=new ProfileStore(Path.Combine(root,"harness-broker"));var alpha=profiles.Add("Alpha");var beta=profiles.Add("Beta");
        var folder=Path.Combine(root,"harness-workspace");Directory.CreateDirectory(folder);
        var coordinator=new OwnershipCoordinator(profiles.Root);
        using(var broker=new CommandBroker(profiles,p=>{}))
        {
            Assert(CommandBrokerClient.Status(profiles.Root).ReadinessErrors.Values.All(v=>v==null),"Normal ownership broker starts without an enrollment helper or holder policy");
            Assert(CommandBrokerClient.Send(profiles.Root,alpha.Id,Input("UserPromptSubmit",folder))=="{}","Native harness prompt claims checkout without adding execution policy");
            var input=Input("PreToolUse",folder);
            Assert(CommandBrokerClient.Send(profiles.Root,alpha.Id,input)=="{}","Native command receives no updatedInput or allow decision");
            Assert(((Dictionary<string,object>)input["tool_input"])["command"].Equals("Write-Output 'NATIVE_COMMAND'") && coordinator.Read().CommandTasks.Count==0,
                "Normal command input is unchanged and no custom command reservation is created");
            Assert(CommandBrokerClient.Send(profiles.Root,alpha.Id,Input("PermissionRequest",folder))=="{}","Native approval remains undecided by Dock");
            Assert(coordinator.Read().Leases.Single().Tools.Contains("session|turn|approval:Bash"),"Approval activity remains a persisted handoff barrier");
            var rejected=CommandBrokerClient.Send(profiles.Root,beta.Id,Input("UserPromptSubmit",folder,"other-account"));
            Assert(rejected.Contains("block") && coordinator.Read().Leases.Single().Owner==alpha.Id,"Cross-account prompt is blocked without touching native execution");
            rejected=CommandBrokerClient.Send(profiles.Root,beta.Id,Input("PreToolUse",folder,"other-account"));
            Assert(rejected.Contains("deny") && coordinator.Read().CommandTasks.Count==0,"A conflicting resumed tool is denied before execution without a shell wrapper");
            CommandBrokerClient.Handoff(profiles.Root,"handoff-request",alpha.Id,folder,beta.Id);
            rejected=CommandBrokerClient.Send(profiles.Root,alpha.Id,Input("PreToolUse",folder,"delegated-without-prompt"));
            Assert(rejected.Contains("deny") && !coordinator.Read().Leases.Single().Turns.Any(t=>t.StartsWith("delegated-without-prompt|",StringComparison.Ordinal)),
                "A pending handoff blocks the old owner's delegated tool admission even without UserPromptSubmit");
            Assert(CommandBrokerClient.Send(profiles.Root,alpha.Id,Input("PreToolUse",folder,"session","continued"))=="{}",
                "The owner's already-admitted turn can finish its work while handoff is pending");
            Assert(CommandBrokerClient.Send(profiles.Root,alpha.Id,Input("PostToolUse",folder,"session","continued"))=="{}",
                "Completion for an existing turn remains available during a pending handoff");
            rejected=CommandBrokerClient.Send(profiles.Root,beta.Id,Input("PreToolUse",folder,"target-without-prompt"));
            Assert(rejected.Contains("deny") && coordinator.Read().Leases.Single().Owner==alpha.Id,
                "The target cannot bypass the pending owner by skipping prompt admission");
            Throws(()=>CommandBrokerClient.Handoff(profiles.Root,"handoff-complete",alpha.Id,folder,beta.Id),"No fresh idle verifier means no handoff even in native execution mode");
            Assert(CommandBrokerClient.Send(profiles.Root,alpha.Id,Input("PostToolUse",folder))=="{}","Harness tool completion is accepted without input rewriting");
            CommandBrokerClient.Send(profiles.Root,alpha.Id,Input("Stop",folder));
            Assert(coordinator.Read().Leases.Single().Tools.Count==0 && coordinator.Read().Leases.Single().Turns.Count==0,"Harness completion events resolve their recorded activity");
            Assert(CommandBrokerClient.Send(profiles.Root,alpha.Id,Input("PreToolUse",folder,"late-delegation")).Contains("deny"),
                "An otherwise empty pending checkout still denies a new delegated turn's first local tool");
            Throws(()=>CommandBrokerClient.Handoff(profiles.Root,"handoff-complete",alpha.Id,folder,beta.Id),"Missing proof cannot be replaced by an empty activity list");
            CommandBrokerClient.Handoff(profiles.Root,"handoff-cancel",alpha.Id,folder,beta.Id);
        }
        // A controlled verifier tests the broker transaction; it is not a
        // qualification of Desktop native quiescence.
        using(var restored=new CommandBroker(profiles,p=>{},(p,r)=>true))
        {
            Assert(coordinator.Read().Leases.Single().Owner==alpha.Id,"Native-mode broker restart preserves checkout ownership");
            var unfamiliar=Input("PreToolUse",folder,"new-native-schema");unfamiliar["tool_input"]=new Dictionary<string,object>{{"harness_owned_field",42}};
            Assert(CommandBrokerClient.Send(profiles.Root,alpha.Id,unfamiliar)=="{}","Normal broker leaves tool argument schema validation to the harness");
            Assert(coordinator.Read().CommandTasks.Count==0,"Restart does not enable experimental enrollment");
            CommandBrokerClient.Send(profiles.Root,alpha.Id,Input("PostToolUse",folder,"new-native-schema"));
            CommandBrokerClient.Send(profiles.Root,alpha.Id,Input("Stop",folder,"new-native-schema"));
            CommandBrokerClient.Handoff(profiles.Root,"handoff-request",alpha.Id,folder,beta.Id);
            CommandBrokerClient.Handoff(profiles.Root,"handoff-complete",alpha.Id,folder,beta.Id);
            Assert(coordinator.Read().Leases.Single().Owner==beta.Id,"The controlled fresh proof transfers one owner in a native-mode transaction");
            Assert(CommandBrokerClient.Send(profiles.Root,alpha.Id,Input("PreToolUse",folder,"former-owner-without-prompt")).Contains("deny"),
                "After transfer the old owner's unprompted resume is denied before tool execution");
            Assert(CommandBrokerClient.Send(profiles.Root,beta.Id,Input("PreToolUse",folder,"new-owner-without-prompt"))=="{}",
                "The new owner's delegated first local tool receives native admission without a prior prompt hook");
            Assert(coordinator.Read().CommandTasks.Count==0,"Delegated native admission creates no custom execution reservation");
        }
        var legacyProfiles=new ProfileStore(Path.Combine(root,"harness-legacy-state"));var legacy=legacyProfiles.Add("Fixture");
        var legacyCoordinator=new OwnershipCoordinator(legacyProfiles.Root);
        var reservation=legacyCoordinator.ReserveCommand(legacy.Id,folder,"legacy","turn","tool","Write-Output legacy");
        using(var broker=new CommandBroker(legacyProfiles,p=>{}))
        {
            var state=CommandBrokerClient.Status(legacyProfiles.Root).State;
            Assert(state.CommandTasks.Single().Id==reservation.Id && state.CommandTasks.Single().State=="pending" && state.Leases.Single().Tools.Count==1,
                "Switching to native execution does not discard an old unresolved reservation or activity barrier");
        }
        return checks;
    }
}
