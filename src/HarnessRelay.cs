using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace CodexDock
{
    internal sealed class HarnessLineObserver
    {
        private readonly HarnessMetadataProjection projection;
        public HarnessLineObserver(HarnessActivity activity,bool frontend,Action<System.Collections.Generic.Dictionary<string,object>> observed=null) {projection=new HarnessMetadataProjection(activity,frontend,observed);}
        public void Feed(byte[] bytes,int count) {projection.Feed(bytes,count);}
        public void End() {projection.Dispose();}
    }
    internal static class HarnessRelay
    {
        private static async Task Diagnostics(Stream source,Stream target)
        {
            var buffer=new byte[16384];int count;
            while((count=await source.ReadAsync(buffer,0,buffer.Length).ConfigureAwait(false))!=0)
                try {await target.WriteAsync(buffer,0,count).ConfigureAwait(false);await target.FlushAsync().ConfigureAwait(false);}
                catch(IOException) {target=Stream.Null;}catch(ObjectDisposedException) {target=Stream.Null;}
        }
        internal static async Task Copy(Stream source,Stream target,HarnessLineObserver observer)
        {
            var buffer=new byte[16384];
            try
            {
                int count;
                while((count=await source.ReadAsync(buffer,0,buffer.Length).ConfigureAwait(false))!=0)
                {
                    // Observe the completed request before forwarding its last
                    // chunk, so an immediate response cannot race registration.
                    if(observer!=null) observer.Feed(buffer,count);
                    await target.WriteAsync(buffer,0,count).ConfigureAwait(false);
                    await target.FlushAsync().ConfigureAwait(false);
                }
            }
            finally {if(observer!=null) observer.End();}
        }
        private static async Task ForwardInput(Stream target,ArraySegment<byte> bytes)
        {await target.WriteAsync(bytes.Array,bytes.Offset,bytes.Count).ConfigureAwait(false);await target.FlushAsync().ConfigureAwait(false);}
        private static async Task NativeOutput(Stream source,HarnessOutputMux output,HarnessLineObserver observer)
        {
            var buffer=new byte[16384];
            try
            {
                int count;
                while((count=await source.ReadAsync(buffer,0,buffer.Length).ConfigureAwait(false))!=0)
                {observer.Feed(buffer,count);await output.Native(new ArraySegment<byte>(buffer,0,count)).ConfigureAwait(false);}
            }
            finally {observer.End();output.CompleteNative();}
        }
        public static int Run(ProcessStartInfo backend,Stream frontendInput,Stream frontendOutput,Stream frontendError,HarnessActivity activity,Action<Process> started=null,bool observe=true,HarnessFrontendGate admission=null)
        {
            if(admission!=null && (!observe || !Object.ReferenceEquals(admission.Activity,activity))) throw new ArgumentException("Admission requires the same continuously observed native connection.");
            backend.UseShellExecute=false;backend.CreateNoWindow=true;
            backend.RedirectStandardInput=true;backend.RedirectStandardOutput=true;backend.RedirectStandardError=true;
            using(var core=Process.Start(backend))
            {
                try {if(started!=null) started(core);}catch(Exception) {activity.Lost(HarnessLossReason.SnapshotUnavailable);}
                var multiplex=admission==null ? null : new HarnessOutputMux(frontendOutput);
                var input=admission==null ? Copy(frontendInput,core.StandardInput.BaseStream,observe ? new HarnessLineObserver(activity,true) : null) :
                    admission.Pump(frontendInput,bytes=>ForwardInput(core.StandardInput.BaseStream,bytes),multiplex.Local);
                Action closeInput=()=>{try {core.StandardInput.Close();}catch(IOException) {}catch(ObjectDisposedException) {}};
                input.ContinueWith(t=>{activity.Lost();closeInput();var ignored=t.Exception;},TaskScheduler.Default);
                var output=multiplex==null ? Copy(core.StandardOutput.BaseStream,frontendOutput,observe ? new HarnessLineObserver(activity,false) : null) :
                    NativeOutput(core.StandardOutput.BaseStream,multiplex,new HarnessLineObserver(activity,false,admission.ObserveNative));
                output.ContinueWith(t=>{activity.Lost();closeInput();var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
                var errors=Diagnostics(core.StandardError.BaseStream,frontendError);
                try
                {
                    core.WaitForExit();
                    Task.WaitAll(output,errors);
                    return core.ExitCode;
                }
                finally
                {
                    activity.Closed();
                    // No observer or launcher cancellation kills the backend.
                    // The native core handles frontend EOF and its own exit.
                }
            }
        }
    }
}
