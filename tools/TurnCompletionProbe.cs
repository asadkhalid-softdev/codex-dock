using System;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
using CodexDock;

internal static class TurnCompletionProbe
{
    private static int Main(string[] args)
    {
        try
        {
            if(args.Length<5 || (args[4]=="--command" && args.Length<7))
                throw new ArgumentException("Supply core-executable backend-home cwd session-id turn-id [turn-id...], or session-id --command turn-id tool-id [tool-id...].");
            var reader=new AppServerTurnReader(args[0],args[1],args[2],true);
            var command=args[4]=="--command";
            var keys=command ? args.Skip(6).Select(t=>args[3]+"|"+args[5]+"|"+t).ToArray() : args.Skip(4).Select(t=>args[3]+"|"+t).ToArray();
            var terminal=command ? reader.ReadActivity(new ActivitySet {Commands=new System.Collections.Generic.HashSet<string>(keys)},CancellationToken.None).Commands : reader.Read(keys,CancellationToken.None);
            Console.WriteLine(new JavaScriptSerializer().Serialize(new {requested=keys.Length,terminal=terminal.Count,allTerminal=keys.All(terminal.Contains)}));
            return 0;
        }
        catch(Exception error) {Console.Error.WriteLine(error.GetType().Name+": "+error.Message);return 1;}
    }
}
