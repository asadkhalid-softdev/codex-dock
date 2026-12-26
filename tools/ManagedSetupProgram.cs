using System;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using CodexDock;

internal static class ManagedSetupProgram
{
    private static int Main(string[] args)
    {
        try
        {
#if LAUNCHER_CLEANUP_ONLY
            if(args.Length!=2 || args[0]!="--remove") throw new ArgumentException("Usage: DockCleanup.exe --remove profile-id. Checkout setup is deferred; this utility only removes registered Dock hooks.");
#else
            if(args.Length<2 || args.Length>3) throw new ArgumentException("Usage: DockSetup.exe --prepare|--install|--verify|--remove profile-id [workspace-for-verify]");
#endif
            var store=new ProfileStore(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CodexDock"));
            var profile=store.Read().SingleOrDefault(p=>p.Id==args[1]);
            if(profile==null) throw new IOException("The account profile is not registered.");
            if(args[0]=="--prepare" && args.Length==2)
            {
                var plan=ManagedHookRegistration.Prepare(store,profile,Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"DockHook.exe"));
                Console.WriteLine(new JavaScriptSerializer().Serialize(new {candidate=plan.CandidatePath,registration=ManagedHookRegistration.PlanPath(store,profile.Id),installed=plan.Installed,trustGranted=false}));return 0;
            }
            if(args[0]=="--install" && args.Length==2)
            {ManagedHookRegistration.Install(store,profile);Console.WriteLine("Installed prepared definitions. Review/trust them in this account's Settings → Hooks. No trust was granted.");return 0;}
            if(args[0]=="--remove" && args.Length==2)
            {ManagedHookRegistration.Remove(store,profile);Console.WriteLine("Removed only this registration's exact definitions; account and ownership data were preserved.");return 0;}
            if(args[0]=="--verify" && args.Length==3)
            {new ManagedHookGuard(store).CheckAdmission(profile,Path.GetFullPath(args[2]));Console.WriteLine("Verified all ten exact enabled/trusted definitions for this workspace. No turn, command, approval or trust change was sent.");return 0;}
            throw new ArgumentException("Unsupported managed setup operation.");
        }
        catch(Exception error) {Console.Error.WriteLine("Codex Dock setup: "+error.Message);return 1;}
    }
}
