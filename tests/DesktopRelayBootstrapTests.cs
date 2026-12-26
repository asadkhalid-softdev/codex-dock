using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CodexDock;

internal static class DesktopRelayBootstrapTests
{
    private static int checks;
    private static void Assert(bool value,string label) {if(!value) throw new Exception(label);checks++;}
    private static void Throws(Action action,string label) {var failed=false;try {action();}catch {failed=true;}Assert(failed,label);}
    private static DesktopRelayBootstrap Reference()
    {
        return new DesktopRelayBootstrap {Schema=1,QualificationOnly=true,NativeCore=@"C:\native runtime\codex.exe",NativeCoreHash=RuntimeCompatibility.CoreHash,
            FrontendArguments=new[]{"-c","features.code_mode_host=true","app-server","--analytics-default-enabled"},
            NativeBootstrapArguments=new[]{"--plugin-mcp-launch-cwd","unified-computer-use@openai-bundled","cua_repl",@"C:\beta home ä",
                "--mcp-launch-cwd","node_repl",@"C:\native runtime\node_repl.exe",@"C:\beta home ä"},
            InheritedEnvironment=new Dictionary<string,string>{{"GIT_CONFIG_COUNT","0"}},
            NativeEnvironment=new Dictionary<string,string>{{"GIT_CONFIG_COUNT","1"},
                {"GIT_CONFIG_KEY_0","credential.https://example.invalid/.helper"},{"GIT_CONFIG_VALUE_0","native helper"}}};
    }
    public static int Run()
    {
        checks=0;
        var plan=Reference();var relay=@"C:\relay\HarnessRelay.exe";
        var ambient=new Dictionary<string,string>(plan.InheritedEnvironment) {{"PATH",@"C:\Windows;C:\relay"},{"CODEX_CLI_PATH",relay},{"CODEX_APP_RUNTIME_CLI_PATH",relay},
            {"CODEX_HOME",@"C:\beta home ä"},{"CODEX_MCP_PARENT_BINDING","fresh-native-binding"},{"DO_NOT_COPY_INTO_REFERENCE","ambient-only"}};
        var before=ambient.ToArray();
        var start=plan.Prepare(plan.FrontendArguments,relay,ambient,p=>RuntimeCompatibility.CoreHash);
        Assert(start.FileName==plan.NativeCore && start.Arguments==String.Join(" ",plan.FrontendArguments.Concat(plan.NativeBootstrapArguments).Select(DesktopRuntime.Quote)),
            "Relay bootstrap preserves observed native policy arguments and exact Unicode MCP bootstrap arguments");
        Assert(start.EnvironmentVariables["CODEX_HOME"]==ambient["CODEX_HOME"] && start.EnvironmentVariables["CODEX_MCP_PARENT_BINDING"]=="fresh-native-binding" && start.EnvironmentVariables["DO_NOT_COPY_INTO_REFERENCE"]=="ambient-only",
            "Account home and fresh native IPC environment are forwarded from the current launch");
        Assert(start.EnvironmentVariables["PATH"]==@"C:\Windows;C:\native runtime" && start.EnvironmentVariables["GIT_CONFIG_COUNT"]=="1" && start.EnvironmentVariables["GIT_CONFIG_VALUE_0"]=="native helper",
            "The reference restores omitted native bootstrap environment rather than silently dropping it");
        Assert(start.EnvironmentVariables["CODEX_CLI_PATH"]==null && start.EnvironmentVariables["CODEX_APP_RUNTIME_CLI_PATH"]==plan.NativeCore && before.SequenceEqual(ambient),
            "The backend selects its real core without recursive relay overrides or mutating the caller's environment");
        Throws(()=>plan.Prepare(plan.FrontendArguments.Concat(new[]{"-c","approval_policy=never"}).ToArray(),relay,ambient,p=>RuntimeCompatibility.CoreHash),"A changed native policy cannot use a stale bootstrap reference");
        Throws(()=>plan.Prepare(plan.FrontendArguments,relay,ambient,p=>"changed"),"Changed core bytes prevent relay startup");
        foreach(var key in new[]{"CODEX_WINDOWS_REGISTERED_CORE","CODEX_WINDOWS_SANDBOX_PACKAGE_FAMILY"})
        {
            var registered=new Dictionary<string,string>(ambient) {{key,"1"}};
            Throws(()=>plan.Prepare(plan.FrontendArguments,relay,registered,p=>RuntimeCompatibility.CoreHash),"Unqualified registered-package flags cannot be manufactured or forwarded: "+key);
        }
        var changed=new Dictionary<string,string>(ambient);changed["GIT_CONFIG_COUNT"]="2";
        Throws(()=>plan.Prepare(plan.FrontendArguments,relay,changed,p=>RuntimeCompatibility.CoreHash),"Incomplete inherited Git configuration fails before launching a backend");
        changed=new Dictionary<string,string>(ambient);changed["GIT_CONFIG_COUNT"]="1";changed["GIT_CONFIG_KEY_0"]="current-user-setting";changed["GIT_CONFIG_VALUE_0"]="preserve-current-value";
        var currentGit=plan.Prepare(plan.FrontendArguments,relay,changed,p=>RuntimeCompatibility.CoreHash);
        Assert(currentGit.EnvironmentVariables["GIT_CONFIG_COUNT"]=="2" && currentGit.EnvironmentVariables["GIT_CONFIG_VALUE_0"]=="preserve-current-value" && currentGit.EnvironmentVariables["GIT_CONFIG_VALUE_1"]=="native helper" && changed["GIT_CONFIG_COUNT"]=="1",
            "Native Git bootstrap appends to a fresh inherited prefix instead of restoring the old core's prefix");
        changed=new Dictionary<string,string>(ambient);changed["PATH"]=@"C:\unexpected;C:\Windows";
        Throws(()=>plan.Prepare(plan.FrontendArguments,relay,changed,p=>RuntimeCompatibility.CoreHash),"Unexpected override PATH shape is rejected rather than inferred from a live core's temporary directories");
        changed=new Dictionary<string,string>(ambient);changed["PATH"]=@"C:\native runtime;C:\Windows;C:\relay";
        Assert(plan.Prepare(plan.FrontendArguments,relay,changed,p=>RuntimeCompatibility.CoreHash).EnvironmentVariables["PATH"]==@"C:\native runtime;C:\Windows",
            "An existing native core directory retains its original search order without being duplicated or moved");
        plan.NativeBootstrapArguments=new[]{"-c","sandbox_mode=danger-full-access"};
        Throws(()=>plan.Prepare(plan.FrontendArguments,relay,ambient,p=>RuntimeCompatibility.CoreHash),"Bootstrap repair cannot add config or approval policy flags");
        plan=Reference();plan.NativeEnvironment["CODEX_HOME"]="another account";
        Throws(()=>plan.Prepare(plan.FrontendArguments,relay,ambient,p=>RuntimeCompatibility.CoreHash),"A bootstrap reference cannot replace account homes or fresh runtime bindings");
        plan=Reference();plan.QualificationOnly=false;
        Throws(()=>plan.Prepare(plan.FrontendArguments,relay,ambient,p=>RuntimeCompatibility.CoreHash),"A development reference cannot present itself as production qualification");
        plan=Reference();plan.NativeEnvironment.Remove("GIT_CONFIG_VALUE_0");
        Throws(()=>plan.Prepare(plan.FrontendArguments,relay,ambient,p=>RuntimeCompatibility.CoreHash),"Incomplete native Git bootstrap cannot silently discard helper configuration");
        plan=Reference();plan.InheritedEnvironment["GIT_CONFIG_COUNT"]="1";plan.InheritedEnvironment["GIT_CONFIG_KEY_0"]="keep-key";plan.InheritedEnvironment["GIT_CONFIG_VALUE_0"]="keep-value";
        Throws(()=>plan.Prepare(plan.FrontendArguments,relay,ambient,p=>RuntimeCompatibility.CoreHash),"Native bootstrap cannot overwrite existing inherited Git entries");
        plan=Reference();plan.NativeBootstrapArguments[2]="--config";
        Throws(()=>plan.Prepare(plan.FrontendArguments,relay,ambient,p=>RuntimeCompatibility.CoreHash),"An omitted MCP field cannot introduce a new native option");
        plan=Reference();
        var auxiliary=plan.PrepareAuxiliary(new[]{"login","status"},relay,ambient,p=>RuntimeCompatibility.CoreHash);
        Assert(auxiliary.Arguments==DesktopRuntime.Quote("login")+" "+DesktopRuntime.Quote("status") && auxiliary.EnvironmentVariables["GIT_CONFIG_COUNT"]=="0" && auxiliary.EnvironmentVariables["CODEX_HOME"]==ambient["CODEX_HOME"],
            "Auxiliary native login/status calls retain their own arguments, Git configuration and account home without MCP additions");
        Throws(()=>plan.PrepareAuxiliary(new[]{"app-server","--unknown-policy"},relay,ambient,p=>RuntimeCompatibility.CoreHash),"Auxiliary forwarding cannot bypass app-server launch validation");
        var client="{\"name\":\"codex_desktop\",\"title\":\"Codex Desktop\",\"version\":\"fixture\"}";
        foreach(var mode in new[]{"--print-startup-config","--startup-oauth"})
        {
            var control=plan.FrontendArguments.Concat(new[]{mode,"--startup-client-info",client}).ToArray();
            var forwarded=plan.PrepareStartupControl(control,relay,ambient,p=>RuntimeCompatibility.CoreHash);
            Assert(forwarded.Arguments==String.Join(" ",control.Select(DesktopRuntime.Quote)) && forwarded.EnvironmentVariables["GIT_CONFIG_COUNT"]=="0",
                "Native organization-policy control is forwarded without MCP additions, normal-server observation or replacement configuration: "+mode);
            Throws(()=>plan.PrepareStartupControl(control.Concat(new[]{"-c","approval_policy=never"}).ToArray(),relay,ambient,p=>RuntimeCompatibility.CoreHash),"Policy-bootstrap matching cannot hide an extra execution policy override");
            control[control.Length-1]="{\"name\":\"another-client\",\"title\":\"Codex Desktop\",\"version\":\"fixture\"}";
            Throws(()=>plan.PrepareStartupControl(control,relay,ambient,p=>RuntimeCompatibility.CoreHash),"Policy control must match Desktop's explicit startup-client schema");
        }
        return checks;
    }
}
