using System;
using System.Linq;

namespace CodexDock
{
    internal static class HookCommandLine
    {
        // Windows-native Codex hooks use the turn's PowerShell environment.
        // A quoted executable needs the call operator; CMD quoting is not enough.
        public static string PowerShell(string executable,params string[] arguments)
        {
            return "& "+Quote(executable)+String.Concat(arguments.Select(a=>" "+Quote(a)));
        }
        private static string Quote(string value)
        {
            if(value==null || value.IndexOfAny(new[]{'\0','\r','\n'})>=0) throw new ArgumentException("Invalid hook argument.");
            return "'"+value.Replace("'","''")+"'";
        }
    }
}
