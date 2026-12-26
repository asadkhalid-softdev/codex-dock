using System;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using CodexDock;

internal static class HarnessProviderTests
{
    private static int checks;
    private static void Assert(bool value,string name) {if(!value) throw new Exception(name);checks++;}
    private static void Send(HarnessActivity state,bool frontend,object parameters)
    {state.Observe(frontend,new JavaScriptSerializer().Serialize(new {method="mcpServer/startupStatus/updated",@params=parameters}));}
    public static int Run()
    {
        checks=0;var state=new HarnessActivity();
        Send(state,true,new {name="spoof",status="ready"});
        Assert(state.Read().Providers.Length==0,"Frontend messages cannot supply native provider startup evidence");
        Send(state,false,new {name="provider",threadId="chat-a",environmentId="local",status="starting"});
        Send(state,false,new {name="provider",threadId="chat-a",environmentId="local",status="starting"});
        Send(state,false,new {name="provider",threadId="chat-a",environmentId="local",status="ready"});
        var first=state.Read().Providers.Single();
        Assert(first.Status=="ready" && first.SawStarting && first.Attempt==1,"Exact provider startup moves to ready without counting duplicate notifications as restarts");
        Send(state,false,new {name="provider",threadId="chat-b",environmentId="local",status="ready"});
        Send(state,false,new {name="provider",threadId="chat-a",environmentId="remote",status="ready"});
        Assert(state.Read().Providers.Length==3 && !state.Read().Providers.Single(p=>p.ThreadId=="chat-b").SawStarting,"Same-name providers in different chat/environment scopes remain distinct and ready-only reports stay incomplete");
        Send(state,false,new {name="provider",threadId="chat-a",environmentId="local",status="starting"});
        Assert(state.Read().Providers.Single(p=>p.ThreadId=="chat-a" && p.EnvironmentId=="local").Attempt==2,"Restarting a provider replaces its ready state with a new starting attempt");
        Send(state,false,new {name="provider",threadId="chat-a",environmentId="local",status="failed",error="PRIVATE_STARTUP_ERROR"});
        Assert(!new JavaScriptSerializer().Serialize(state.Read()).Contains("PRIVATE_STARTUP_ERROR"),"Startup errors or credentials are not retained with provider state");
        first.Status="forged";
        Assert(state.Read().Providers.All(p=>p.Status!="forged"),"Snapshot consumers cannot mutate provider startup state");
        foreach(var status in new[]{"cancelled","unknown"})
        {
            var other=new HarnessActivity();Send(other,false,new {name="provider",status=status});
            Assert(other.Read().ObservationLost==(status=="unknown"),"Unsupported startup states lose coverage while explicit cancellation is represented");
        }
        var wrongScope=new HarnessActivity();Send(wrongScope,false,new {name="provider",threadId=42,status="ready"});
        Assert(wrongScope.Read().ObservationLost,"Malformed scope metadata cannot qualify another chat's provider");
        var projected=new HarnessActivity();
        using(var observer=new HarnessMetadataProjection(projected,false))
        {
            var wire=new JavaScriptSerializer().Serialize(new {method="mcpServer/startupStatus/updated",@params=new {name="provider-ä",threadId="chat",environmentId="local",status="ready",error="PRIVATE_PROJECTED_ERROR"}})+"\n";
            var bytes=Encoding.UTF8.GetBytes(wire);for(var n=0;n<bytes.Length;n++) observer.Feed(new[]{bytes[n]},1);
        }
        Assert(!projected.Read().ObservationLost && projected.Read().Providers.Single().Status=="ready" && projected.Read().Providers.Single().Name=="provider-ä","Bounded streaming projection retains scalar provider status across split UTF-8 input");
        Assert(!new JavaScriptSerializer().Serialize(projected.Read()).Contains("PRIVATE_PROJECTED_ERROR"),"Streaming startup projection drops error bodies");
        using(var observer=new HarnessMetadataProjection(projected,false))
        {
            var bytes=Encoding.UTF8.GetBytes("{\"method\":\"thread/status/changed\",\"params\":{\"threadId\":\"chat\",\"status\":{\"type\":\"idle\"}}}\n");observer.Feed(bytes,bytes.Length);
        }
        Assert(projected.Read().Threads.Single().Status=="idle" && !projected.Read().ObservationLost,"Provider scalar status support preserves the existing thread status object projection");
        state.Observe(false,"{\"method\":\"item/started\",\"params\":{\"threadId\":\"chat-a\",\"turnId\":\"turn\",\"item\":{\"id\":\"tool\",\"type\":\"mcpToolCall\"}}}");
        Send(state,false,new {name="provider",threadId="chat-a",environmentId="local",status="ready"});
        Assert(state.Read().Items.Length==1 && !state.Read().ObservationLost,"A ready provider never clears an in-flight MCP operation");
        var hidden=new HarnessActivity();hidden.Observe(true,"{\"id\":1,\"method\":\"initialize\",\"params\":{\"capabilities\":{\"optOutNotificationMethods\":[\"mcpServer/startupStatus/updated\"]}}}");
        Assert(hidden.Read().ObservationLost,"Filtering provider startup notifications cannot preserve complete observation coverage");
        var bounded=new HarnessActivity();for(var n=0;n<1025;n++) Send(bounded,false,new {name="provider-"+n,status="starting"});
        Assert(bounded.Read().ObservationLost && bounded.Read().Providers.Length==1024,"Provider observation storage is bounded and overflow loses coverage");
        return checks;
    }
}
