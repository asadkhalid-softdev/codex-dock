using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using System.Web.Script.Serialization;

namespace CodexDock
{
    internal sealed class CheckoutProtection : IDisposable
    {
        private readonly ProfileStore profiles;
        private readonly CommandBroker broker;
        private readonly NativeProfileSessions sessions;
        private readonly bool nativeMode;
        private volatile bool nativeBrokerReady;
        public readonly string StartupError;
        public CheckoutProtection(ProfileStore profiles,Action<Profile> requireReady,Func<Profile,string,bool> verifyIdle)
        {
            this.profiles=profiles;
            try {broker=new CommandBroker(profiles,requireReady,verifyIdle);}
            catch(Exception error) {StartupError=error.Message;}
        }
        public static CheckoutProtection StartPreview(ProfileStore profiles)
        {
            return new CheckoutProtection(profiles,
                p=>{throw new IOException("Checkout protection is not enabled for this Desktop version. Live integration checks are still in progress.");},null);
        }
        public static CheckoutProtection Start(ProfileStore profiles)
        {
            if(!ManagedHookGuard.IsConfigured(profiles)) return StartPreview(profiles);
            return StartConfigured(profiles,()=>new ManagedHookGuard(profiles));
        }
        internal static CheckoutProtection StartConfigured(ProfileStore profiles,Func<ManagedHookGuard> createGuard)
        {
            try {var guard=createGuard();return StartManaged(profiles,guard.RequireStamp,guard.CheckAdmission);}
            catch(Exception error) {return new CheckoutProtection(profiles,"Managed checkout startup is unavailable: "+error.Message);}
        }
        private CheckoutProtection(ProfileStore profiles,string error)
        {
            // Keep the installed managed marker and ownership barriers. There
            // is no preview broker, trust downgrade or admission fallback.
            this.profiles=profiles;nativeMode=true;StartupError=error;
            try {broker=CommandBroker.CreateUnavailable(profiles,error);}
            catch(Exception channelError) {StartupError=error+" Diagnostic connection unavailable: "+channelError.Message;}
        }
        internal static void OpenShortcut(ProfileStore profiles,Profile profile)
        {
            if(DesktopRuntime.RestoreRunning(profile)) return;
            if(!ManagedHookGuard.IsConfigured(profiles)) {DesktopRuntime.Open(profile);return;}
            BrokerStatus status=null;var clock=Stopwatch.StartNew();var started=false;
            while(clock.ElapsedMilliseconds<12000)
            {
                try {status=CommandBrokerClient.Status(profiles.Root);break;}
                catch(IOException) {}catch(TimeoutException) {}
                if(!started)
                {
                    using(var own=Process.GetCurrentProcess())
                    using(var launcher=Process.Start(new ProcessStartInfo(own.MainModule.FileName) {UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden})) {}
                    started=true;
                }
                Thread.Sleep(100);
            }
            if(status==null || !status.NativeTracking) throw new IOException(status!=null && !String.IsNullOrWhiteSpace(status.Diagnostic) ? status.Diagnostic : "Restart Codex Dock to finish managed setup before opening this account through its shortcut.");
            var descriptor=Path.Combine(profiles.Root,"command-broker.json");
            var endpoint=new JavaScriptSerializer().Deserialize<BrokerEndpoint>(File.ReadAllText(descriptor));
            Func<bool> current=()=>{
                try
                {
                    var observed=new JavaScriptSerializer().Deserialize<BrokerEndpoint>(File.ReadAllText(descriptor));
                    return endpoint!=null && observed!=null && endpoint.Pid==observed.Pid && endpoint.Birth==observed.Birth && endpoint.Channel==observed.Channel &&
                        Native.ProcessStartedUtcTicks(endpoint.Pid)==endpoint.Birth;
                }
                catch(Exception) {return false;}
            };
            var guard=new ManagedHookGuard(profiles);
            var stamp=String.Join("|",RuntimeCompatibility.DesktopPackage,RuntimeCompatibility.PrimaryRuntime,DesktopRuntime.ValidatedBundleHash,RuntimeCompatibility.CoreHash);
            using(var sessions=new NativeProfileSessions(profiles,stamp,guard.RequireStamp,current,guard.CheckAdmission))
                DesktopRuntime.Open(profile,sessions.Launch);
        }
        // The setup path must supply a verifier for the exact trusted hook
        // registration. This factory cannot infer readiness from open windows.
        internal static CheckoutProtection StartManaged(ProfileStore profiles,Func<Profile,string> requireGuardStamp,Action<Profile,string> checkAdmission)
        {if(checkAdmission==null) throw new ArgumentNullException("checkAdmission");return new CheckoutProtection(profiles,requireGuardStamp,checkAdmission);}
        private CheckoutProtection(ProfileStore profiles,Func<Profile,string> requireGuardStamp,Action<Profile,string> checkAdmission)
        {
            this.profiles=profiles;nativeMode=true;
            try
            {
                var stamp=String.Join("|",RuntimeCompatibility.DesktopPackage,RuntimeCompatibility.PrimaryRuntime,DesktopRuntime.ValidatedBundleHash,RuntimeCompatibility.CoreHash);
                sessions=new NativeProfileSessions(profiles,stamp,requireGuardStamp,()=>nativeBrokerReady && broker!=null && broker.IsRunning,checkAdmission);
                var runtime=new NativeOwnershipRuntime(sessions.GetBinding,verifyStoppedFor:sessions.VerifyStoppedAccount);
                broker=new CommandBroker(profiles,runtime.RequireReady,runtime.VerifyIdle,runtime.CompletionSource,runtime);
                nativeBrokerReady=true;
            }
            catch(Exception error) {StartupError=error.Message;}
        }
        public void Open(Profile profile)
        {
            if(!nativeMode) {DesktopRuntime.Open(profile);return;}
            DesktopRuntime.Open(profile,(p,exe,instances)=>{
                RequireBroker();
                if(sessions==null) throw new IOException(StartupError ?? "Guarded profile startup is unavailable.");
                sessions.Launch(p,exe,instances);
            });
        }
        public BrokerStatus Read()
        {
            if(broker!=null) return CommandBrokerClient.Status(profiles.Root);
            return new BrokerStatus {State=new OwnershipCoordinator(profiles.Root).Read(),Diagnostic=StartupError,
                ReadinessErrors=profiles.Read().ToDictionary(p=>p.Id,p=>StartupError ?? "The checkout broker is unavailable.")};
        }
        private void RequireBroker() {if(broker==null) throw new IOException(StartupError ?? "Open Codex Dock before managing checkout ownership.");}
        public void Request(string account,string root,string target) {RequireBroker();CommandBrokerClient.Handoff(profiles.Root,"handoff-request",account,root,target);}
        public void Cancel(string account,string root) {RequireBroker();CommandBrokerClient.Handoff(profiles.Root,"handoff-cancel",account,root);}
        public void Complete(string account,string root,string target) {RequireBroker();CommandBrokerClient.Handoff(profiles.Root,"handoff-complete",account,root,target);}
        public void Revoke(string account,string command) {RequireBroker();CommandBrokerClient.Revoke(profiles.Root,account,command);}
        public void Dispose()
        {
            nativeBrokerReady=false;
            try {if(broker!=null) broker.Dispose();}
            finally {if(sessions!=null) sessions.Dispose();}
        }
    }
}
