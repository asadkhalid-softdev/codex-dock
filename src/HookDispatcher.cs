using System;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Text;

namespace CodexDock
{
    internal static class HookDispatcher
    {
        public static string Field(Dictionary<string,object> input,string key)
        {
            object value;
            return input.TryGetValue(key,out value) ? Convert.ToString(value) : null;
        }

        public static void Handle(string account,Dictionary<string,object> input,OwnershipCoordinator coordinator,Action requireTracking,bool deferTurnHints=false)
        {
            var hook=Field(input,"hook_event_name");
            var session=Field(input,"session_id"); var turn=Field(input,"turn_id");
            var cwd=Field(input,"cwd"); var tool=Field(input,"tool_use_id");
            switch(hook)
            {
                case "UserPromptSubmit":
                    requireTracking(); coordinator.BeginTurn(account,cwd,session,turn); break;
                case "PreToolUse":
                    requireTracking(); coordinator.BeforeTool(account,cwd,session,turn,tool); break;
                case "PermissionRequest":
                    // This event has no documented tool_use_id. Keep a turn-
                    // scoped approval marker until tool completion is observed.
                    var name=Field(input,"tool_name");
                    if(String.IsNullOrEmpty(name)) throw new ArgumentException("Approval tool identity is missing.");
                    requireTracking(); coordinator.BeforeTool(account,cwd,session,turn,"approval:"+name); break;
                case "PostToolUse": coordinator.AfterTool(account,session,turn,tool); break;
                case "Stop": if(!deferTurnHints) coordinator.EndTurn(account,session,turn,false); break;
                case "Interrupt": if(!deferTurnHints) coordinator.EndTurn(account,session,turn,true); break;
                case "SubagentStart": coordinator.ChildActivity(account,session,turn,Field(input,"agent_id"),true); break;
                case "SubagentStop": coordinator.ChildActivity(account,session,turn,Field(input,"agent_id"),false); break;
                case "SessionStart": break;
                // Unlike Stop, SessionEnd cannot continue the model. Native
                // callers have already authenticated their account/process
                // source. Close only this session's model markers, including
                // ephemeral sessions which have no saved turn metadata.
                // Independent tools, approvals, children and kernel activity
                // still prevent handoff.
                case "SessionEnd": coordinator.EndSession(account,session);break;
                default: throw new ArgumentException("Unsupported lifecycle event. Checkout protection needs an update.");
            }
        }

        public static string Block(string hook,string reason)
        {
            // Event-specific schemas: https://learn.chatgpt.com/docs/hooks
            if(hook=="PermissionRequest")
                return AsciiJson(new { hookSpecificOutput=new { hookEventName=hook,decision=new {behavior="deny",message=reason} } });
            if(hook=="PreToolUse")
                return AsciiJson(new { hookSpecificOutput=new { hookEventName=hook,permissionDecision="deny",permissionDecisionReason=reason } });
            return AsciiJson(new {decision="block",reason=reason});
        }
        public static string AsciiJson(object value)
        {
            // Legacy Windows PowerShell may transcode native stdout. ASCII JSON
            // escapes preserve non-ASCII paths and account names across shells.
            var json=new JavaScriptSerializer().Serialize(value); var result=new StringBuilder();
            foreach(var character in json) {if(character>127) result.Append("\\u"+((int)character).ToString("x4"));else result.Append(character);}
            return result.ToString();
        }
    }
}
