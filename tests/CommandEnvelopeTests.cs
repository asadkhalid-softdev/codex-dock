using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using CodexDock;

internal static class CommandEnvelopeTests
{
    private sealed class Result {public int Code;public string Output;public string Error;}
    private static Result RunShell(string shell,string script)
    {
        using(var process=Process.Start(new ProcessStartInfo(shell,"-NoProfile -NonInteractive -EncodedCommand "+Convert.ToBase64String(Encoding.Unicode.GetBytes(script)))
            {UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true}))
        {
            var output=process.StandardOutput.ReadToEndAsync();var error=process.StandardError.ReadToEndAsync();
            if(!process.WaitForExit(10000)) throw new Exception("Command envelope fixture timed out.");
            return new Result {Code=process.ExitCode,Output=output.GetAwaiter().GetResult(),Error=error.GetAwaiter().GetResult()};
        }
    }
    private static string Wrap(string source,int helperCode)
    {
        return CommandEnvelope.PowerShell(System.Reflection.Assembly.GetExecutingAssembly().Location,Guid.NewGuid().ToString("N"),"--envelope-payload",Convert.ToBase64String(Encoding.UTF8.GetBytes(source)),helperCode.ToString());
    }
    public static int Run()
    {
        var checks=0;
        var shells=new System.Collections.Generic.List<string> {Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"WindowsPowerShell","v1.0","powershell.exe")};
        var modern=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"PowerShell","7","pwsh.exe");if(File.Exists(modern)) shells.Add(modern);
        var scripts=new[] {
            "Write-Output 'plain output'",
            "using namespace System.Text\nparam()\n[Convert]::ToBase64String([Encoding]::UTF8.GetBytes('apostrophe '' and Unicode ä雪'))",
            "$value='same scope'; function Read-Value { $value }; Read-Value; Write-Output $env:SystemRoot",
            "Write-Output (Test-Path Variable:LASTEXITCODE); Write-Output $LASTEXITCODE",
            "exit 23",
            "& $env:ComSpec /c exit 7",
            "& $env:ComSpec /c exit 7; Write-Output 'recovered'",
            "param()\nbegin { Write-Output 'begin' }\nprocess { Write-Output 'process' }\nend { & $env:ComSpec /c exit 7 }",
            "begin { & $env:ComSpec /c exit 7 }",
            "process { & $env:ComSpec /c exit 7 }",
            "Write-Error 'nonterminating'",
            "Write-Output 'return'; return",
            "& $env:ComSpec /c exit 7; return",
            "return (& $env:ComSpec /c exit 7)",
            "function Read-Value { & $env:ComSpec /c exit 7; return 'function result' }; Read-Value; Write-Output 'recovered'",
            "if ($true) { return 'early return' }; Write-Output 'unreachable'",
            "param()\nbegin { Write-Output 'begin' } process { Write-Output 'process' } end { Write-Output 'end' }",
            "Write-Output 'invalid trailing continuation' `",
            "throw 'body-error'; Write-Output 'unreachable'"
        };
        foreach(var shell in shells)
        {
            foreach(var script in scripts)
            {
                var baseline=RunShell(shell,script);var wrapped=RunShell(shell,Wrap(script,0));
                if(baseline.Code!=wrapped.Code || baseline.Output!=wrapped.Output) throw new Exception("Command envelope changed observable output/exit: "+Path.GetFileName(shell)+" / "+script+"; baseline="+baseline.Code+" / "+baseline.Output+"; wrapped="+wrapped.Code+" / "+wrapped.Output+"; error="+wrapped.Error);
                checks++;
            }
            foreach(var initial in new[]{"Set-StrictMode -Version Latest\n","$global:LASTEXITCODE = 17\n"})
            {
                var source=initial.StartsWith("Set-StrictMode",StringComparison.Ordinal) ? "Write-Output 'strict mode body'; & $env:ComSpec /c exit 0" : "Write-Output $LASTEXITCODE; Write-Output 'preserved initial state'";
                var baseline=RunShell(shell,initial+source);var wrapped=RunShell(shell,initial+Wrap(source,0));
                if(baseline.Code!=wrapped.Code || baseline.Output!=wrapped.Output) throw new Exception("Command envelope changed initialized shell state: "+initial+"; wrapped="+wrapped.Code+" / "+wrapped.Error);
                checks++;
            }
            var blocked=RunShell(shell,Wrap("trap {continue}; Write-Output 'BODY-RAN'",19));
            if(blocked.Code==0 || blocked.Output.Contains("BODY-RAN")) throw new Exception("Failed enrollment dispatched the body.");checks++;
            var invalid=CommandEnvelope.PowerShell(System.Reflection.Assembly.GetExecutingAssembly().Location,Guid.NewGuid().ToString("N"),"--envelope-payload","invalid-base64", "0");
            if(RunShell(shell,invalid).Code==0) throw new Exception("Invalid enrollment payload was executed.");checks++;
        }
        return checks;
    }
}
