using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;
using System.Text;

internal static class HookProbe
{
    private static void Main(string[] args)
    {
        var json = new JavaScriptSerializer();
        try
        {
            var input = json.Deserialize<Dictionary<string, object>>(new StreamReader(Console.OpenStandardInput(),Encoding.UTF8).ReadToEnd());
            var metadata = new Dictionary<string, object>();
            foreach (var key in new[] { "hook_event_name", "session_id", "turn_id", "cwd", "tool_name", "tool_use_id" })
                if (input.ContainsKey(key)) metadata[key] = input[key];
            var log = args[0];
            var cwd = input.ContainsKey("cwd") ? Convert.ToString(input["cwd"]) : "";
            string rewritten=null;
            var fixture=Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(log))),"feasibility","workspace-beta");
            // A narrowly scoped, explicitly armed development test. Never rewrite
            // general commands, use this outside the fixture, or log command text.
            if(Convert.ToString(input["hook_event_name"])=="PreToolUse" && input.ContainsKey("tool_name") && Convert.ToString(input["tool_name"])=="Bash" &&
                String.Equals(Path.GetFullPath(cwd),fixture,StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(fixture,".dock-rewrite")))
            {
                var nonce=File.ReadAllText(Path.Combine(fixture,".dock-rewrite")).Trim();Guid parsed;
                object raw;var fields=input.TryGetValue("tool_input",out raw) ? raw as Dictionary<string,object> : null;
                object command;
                if(Guid.TryParseExact(nonce,"N",out parsed) && fields!=null && fields.TryGetValue("command",out command) &&
                    command is string && ((string)command).Trim()=="Write-Output 'DOCK_REWRITE_ORIGINAL_"+nonce+"'")
                {
                    rewritten="Write-Output 'DOCK_REWRITE_APPLIED_"+nonce+"'";
                    metadata["rewriteProbeApplied"]=true;
                }
            }
            // Record schema only for the local-command adapter: never its command,
            // arguments, output text, environment, or other field values.
            if(input.ContainsKey("tool_name") && Convert.ToString(input["tool_name"])=="Bash")
                foreach(var field in new[]{"tool_input","tool_response"})
                {
                    object value;
                    var fields=new Dictionary<string,string>();
                    if(input.TryGetValue(field,out value))
                    {
                        metadata[field+"_type"]=value==null ? "null" : value.GetType().Name;
                        var dictionary=value as Dictionary<string,object>;
                        if(dictionary!=null) foreach(var item in dictionary) fields[item.Key]=item.Value==null ? "null" : item.Value.GetType().Name;
                        metadata[field+"_field_types"]=fields;
                    }
                }
            metadata["observedAtUtc"] = DateTime.UtcNow.ToString("o");
            Directory.CreateDirectory(Path.GetDirectoryName(log));
            using (var stream = new FileStream(log, FileMode.Append, FileAccess.Write, FileShare.Read))
            using (var writer = new StreamWriter(stream)) writer.WriteLine(json.Serialize(metadata));
            if (Convert.ToString(input["hook_event_name"]) == "UserPromptSubmit" && File.Exists(Path.Combine(cwd, ".dock-block")))
                Console.WriteLine(json.Serialize(new { decision = "block", reason = "Codex Dock probe: this checkout is reserved by another profile." }));
            else if(rewritten!=null)
                Console.WriteLine(json.Serialize(new {hookSpecificOutput=new {hookEventName="PreToolUse",permissionDecision="allow",updatedInput=new {command=rewritten}}}));
            else Console.WriteLine("{}");
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("Codex Dock probe could not verify ownership: " + error.GetType().Name);
            Environment.ExitCode = 2;
        }
    }
}
