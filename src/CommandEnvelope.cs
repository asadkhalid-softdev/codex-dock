using System;

namespace CodexDock
{
    internal static class CommandEnvelope
    {
        // The helper emits one UTF-8/base64 payload only after the broker has
        // durably enrolled its shell. Source text stays out of the envelope,
        // so an unsupported shell cannot accidentally execute a plain-text
        // remainder after a failed guard. No extra PowerShell process is used.
        public static string PowerShell(string helper,string ticketId,params string[] arguments)
        {
            Guid id;if(!Guid.TryParseExact(ticketId,"N",out id)) throw new ArgumentException("Invalid command reservation.");
            var prefix="$__codexDock_"+ticketId;
            var saved=prefix+"_saved";var data=prefix+"_data";var body=prefix+"_body";var block=prefix+"_block";var end=prefix+"_end";
            var returns=prefix+"_returns";var ret=prefix+"_return";var replacement=prefix+"_replacement";
            var pipeline=prefix+"_pipeline";
            // Access variables directly. Test-Path initializes PowerShell
            // providers, which is unnecessary in a restricted AppContainer;
            // directly reading an absent $LASTEXITCODE also breaks StrictMode.
            return saved+" = $ExecutionContext.SessionState.PSVariable.Get('LASTEXITCODE')\n"+
                saved+" = @([bool]"+saved+", $(if ("+saved+") { "+saved+".Value }))\n"+
                data+" = @("+HookCommandLine.PowerShell(helper,arguments)+")\n"+
                "if ($LASTEXITCODE -ne 0 -or "+data+".Count -ne 1) { throw 'Codex Dock could not enroll this command. Its body was not dispatched.' }\n"+
                "try { "+body+" = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String([string]"+data+"[0])) } catch { throw }\n"+
                "try { "+block+" = [scriptblock]::Create("+body+") } catch { throw }\n"+
                // A top-level return can skip the final status guard. Preserve
                // its pipeline output, then capture its status before returning.
                // Do not change returns in functions or nested script blocks.
                returns+" = @("+block+".Ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.ReturnStatementAst] }, $false) | Sort-Object { $_.Extent.StartOffset } -Descending)\n"+
                "foreach ("+ret+" in "+returns+") { "+replacement+" = ''; "+pipeline+" = "+ret+".Pipeline; "+
                // In Windows PowerShell, statement parentheses reset $? but
                // return-expression parentheses propagate the inner status.
                "while ("+pipeline+" -is [System.Management.Automation.Language.PipelineAst] -and "+pipeline+".PipelineElements.Count -eq 1 -and "+pipeline+".PipelineElements[0] -is [System.Management.Automation.Language.CommandExpressionAst] -and "+pipeline+".PipelineElements[0].Expression -is [System.Management.Automation.Language.ParenExpressionAst]) { "+pipeline+" = "+pipeline+".PipelineElements[0].Expression.Pipeline }; "+
                "if ("+pipeline+") { "+replacement+" = "+pipeline+".Extent.Text + \"`n;\" }; "+replacement+" += \"if (-not `$?) { exit 1 }; return\"; "+body+" = "+body+".Remove("+ret+".Extent.StartOffset, "+ret+".Extent.EndOffset - "+ret+".Extent.StartOffset).Insert("+ret+".Extent.StartOffset, "+replacement+") }\n"+
                "try { "+block+" = [scriptblock]::Create("+body+") } catch { throw }\n"+
                // Windows PowerShell does not propagate a dot-sourced block's
                // final native-failure status to the outer -Command invocation.
                // Place its exit-status guard inside the final AST block. Parse
                // the original first, so a malformed source cannot become valid
                // merely because a tail was appended (e.g. trailing backtick).
                end+" = "+block+".Ast.EndBlock\n"+
                "if (-not "+end+") { "+end+" = "+block+".Ast.ProcessBlock }; if (-not "+end+") { "+end+" = "+block+".Ast.BeginBlock }\n"+
                "if ("+end+" -and -not "+end+".Unnamed) { "+body+" = "+body+".Insert("+end+".Extent.EndOffset - 1, \"`n;if (-not `$?) { exit 1 }`n\") } else { "+body+" += \"`n;if (-not `$?) { exit 1 }`n\" }\n"+
                "if ("+saved+"[0]) { $ExecutionContext.SessionState.PSVariable.Set('global:LASTEXITCODE', "+saved+"[1]) } else { $ExecutionContext.SessionState.PSVariable.Remove('global:LASTEXITCODE') }\n"+
                // -EncodedCommand invokes a top-level Process block zero times
                // in Windows PowerShell, but once in PowerShell 7. Preserve
                // that host behavior instead of forcing an empty pipeline.
                "if ($PSVersionTable.PSVersion.Major -le 5) { @() | . ([scriptblock]::Create("+body+")) } else { . ([scriptblock]::Create("+body+")) }";
        }
    }
}
