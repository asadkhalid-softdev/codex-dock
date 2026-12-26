using System;
using CodexDock;

internal static class EnrollmentProgram
{
    private static int Main(string[] args)
    {
        try
        {
            if(args.Length!=7 || args[0]!="--enroll") throw new ArgumentException("Invalid shell enrollment invocation.");
            var payload=CommandEnrollmentHelper.Receive(args[1],args[2],Int32.Parse(args[3]),Int64.Parse(args[4]),args[5],Int32.Parse(args[6]));
            Console.WriteLine(payload);return 0;
        }
        catch(Exception error) {Console.Error.WriteLine("Codex Dock: "+error.Message);return 1;}
    }
}
