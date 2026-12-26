using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
using CodexDock;

internal sealed class AccountLifetimeDescriptor
{
    public int Schema {get;set;}
    public string ProfileId {get;set;}
    public int DesktopPid {get;set;}
    public long DesktopBirth {get;set;}
    public int EntryPid {get;set;}
    public long EntryBirth {get;set;}
    public string GroupName {get;set;}
    public long RetainedHandle {get;set;}
    public bool CreationTimeMembershipVerified {get;set;}
    public bool QualificationOnly {get;set;}
}

// Dedicated cold-start qualification, not the normal launcher. Never quits,
// replaces, or adopts an already-open account into a purported complete group.
internal static class NativeAccountLifetime
{
    private static Profile ReadProfile(string id)
    {
        var path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CodexDock","profiles.json");
        DockSettings settings;
        using(var reader=new StreamReader(new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)))
            settings=new JavaScriptSerializer().Deserialize<DockSettings>(reader.ReadToEnd());
        ProfileIsolation.Validate(settings);return settings.Profiles.Single(p=>p.Id==id);
    }
    private static int Main(string[] args)
    {
        try
        {
            if(args.Length!=2 || (args[0]!="--launch" && args[0]!="--inspect")) throw new ArgumentException("Supply --launch profile-id or --inspect descriptor-path.");
            if(args[0]=="--inspect") return Inspect(args[1]);
            var profile=ReadProfile(args[1]);
            using(var mutex=new Mutex(false,"Local\\CodexDock.DesktopLaunch"))
            {
                var acquired=false;
                try
                {
                    try {acquired=mutex.WaitOne(20000);}catch(AbandonedMutexException) {acquired=true;}
                    if(!acquired) throw new IOException("Another account window is still opening.");
                    var instances=DesktopRuntime.Inventory();
                    if(instances.Any(i=>DesktopRuntime.Matches(profile,i))) throw new IOException("This account is already open. No account was quit, restarted, or launched.");
                    DesktopRuntime.CheckCapacity(profile,instances);
                    var exe=DesktopRuntime.FindExecutable(instances);DesktopRuntime.CheckCompatibility(exe);
                    var start=DesktopRuntime.LaunchSettings(profile,exe);
                    var name="Local\\CodexDock.ProfileLifetime."+Guid.NewGuid().ToString("N");
                    using(var group=ProcessGroup.Create(name))
                    {
                        if(!group.NewlyCreated) throw new IOException("A fresh native lifetime group is required.");
                        using(var entry=JobProcess.Start(start,group))
                        {
                            var entryPid=entry.Id;var entryBirth=entry.StartTime.ToUniversalTime().Ticks;
                            var clock=Stopwatch.StartNew();DesktopInstance main=null;
                            while(clock.ElapsedMilliseconds<15000)
                            {
                                var observed=DesktopRuntime.Inventory().Where(i=>DesktopRuntime.Matches(profile,i)).ToList();
                                if(observed.Count>1) throw new IOException("Account discovery became ambiguous. Surviving account processes were left running.");
                                if(observed.Count==1 && observed[0].Windows.Count>0) {main=observed[0];break;}
                                Thread.Sleep(150);
                            }
                            if(main==null || !group.ProcessIds().Contains(main.Pid)) throw new IOException("The account did not produce a verified tracked window. No retry or termination was attempted.");
                            var birth=Native.ProcessStartedUtcTicks(main.Pid);
                            var retained=group.KeepAliveIn(main.Pid,birth);
                            var descriptor=new AccountLifetimeDescriptor {Schema=1,ProfileId=profile.Id,DesktopPid=main.Pid,DesktopBirth=birth,
                                EntryPid=entryPid,EntryBirth=entryBirth,GroupName=name,RetainedHandle=retained,CreationTimeMembershipVerified=true,QualificationOnly=true};
                            var directory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CodexDock","research");
                            Directory.CreateDirectory(directory);
                            var path=Path.Combine(directory,"native-account-lifetime-"+Guid.NewGuid().ToString("N")+".json");
                            try
                            {
                                using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read))
                                using(var writer=new StreamWriter(file)) {writer.Write(new JavaScriptSerializer().Serialize(descriptor));writer.Flush();file.Flush(true);}
                            }
                            catch
                            {
                                // This metadata allows recovery if descriptor I/O
                                // failed after retaining the passive handle.
                                Console.Error.WriteLine(new JavaScriptSerializer().Serialize(new {recovery=descriptor}));throw;
                            }
                            Console.WriteLine(new JavaScriptSerializer().Serialize(new {descriptor=path,profileId=profile.Id,desktopPid=main.Pid,
                                creationTimeMembershipVerified=true,members=group.ProcessIds(),qualificationOnly=true,handoffQualified=false}));return 0;
                        }
                    }
                }
                finally {if(acquired) mutex.ReleaseMutex();}
            }
        }
        catch(Exception error) {Console.Error.WriteLine("Native account lifetime qualification stopped: "+error.Message);return 1;}
    }
    private static int Inspect(string path)
    {
        if(!Path.IsPathRooted(path)) throw new IOException("An absolute descriptor path is required.");
        AccountLifetimeDescriptor descriptor;
        using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
        {
            if(file.Length>65536) throw new IOException("The lifetime descriptor is too large.");
            using(var reader=new StreamReader(file)) descriptor=new JavaScriptSerializer().Deserialize<AccountLifetimeDescriptor>(reader.ReadToEnd());
        }
        Guid id;const string prefix="Local\\CodexDock.ProfileLifetime.";
        if(descriptor==null || descriptor.Schema!=1 || !descriptor.QualificationOnly || !descriptor.CreationTimeMembershipVerified || descriptor.RetainedHandle<=0 ||
            descriptor.GroupName==null || !descriptor.GroupName.StartsWith(prefix,StringComparison.Ordinal) || !Guid.TryParseExact(descriptor.GroupName.Substring(prefix.Length),"N",out id))
            throw new IOException("The native lifetime descriptor is unqualified or invalid.");
        var profile=ReadProfile(descriptor.ProfileId);
        if(!DesktopRuntime.Inventory().Any(i=>i.Pid==descriptor.DesktopPid && DesktopRuntime.Matches(profile,i)) ||
            Native.ProcessStartedUtcTicks(descriptor.DesktopPid)!=descriptor.DesktopBirth) throw new IOException("The tracked account process changed.");
        using(var group=ProcessGroup.Open(descriptor.GroupName))
        {
            group.VerifyRetainedHandle(descriptor.DesktopPid,descriptor.DesktopBirth,descriptor.RetainedHandle);
            var members=group.ProcessIds();
            if(!members.Contains(descriptor.DesktopPid) || Native.ProcessStartedUtcTicks(descriptor.DesktopPid)!=descriptor.DesktopBirth)
                throw new IOException("The tracked account membership changed.");
            Console.WriteLine(new JavaScriptSerializer().Serialize(new {profileId=profile.Id,desktopPid=descriptor.DesktopPid,members=members,
                qualificationOnly=true,handoffQualified=false}));return 0;
        }
    }
}
