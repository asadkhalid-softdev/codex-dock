using System;
using System.IO;
using CodexDock;

internal static class RuntimeCompatibilityTests
{
    private static int checks;
    private static void Assert(bool value,string name) {if(!value) throw new Exception(name);checks++;}
    private static void Throws(Action action,string name) {bool failed=false;try {action();}catch {failed=true;}Assert(failed,name);}
    public static int Run(string root)
    {
        checks=0;
        var future = "{\"tag_name\":\"v99.1.2\",\"assets\":[{\"name\":\"CodexDockSetup.exe\",\"size\":8,\"digest\":\"sha256:"+new string('a',64)+"\"}]}";
        Assert(DockUpdate.Parse(future).Version == new Version(99,1,2), "New stable version");
        Assert(DockUpdate.Parse(future.Replace("99.1.2",DockUpdate.Current.ToString())) == null, "Current version");
        Assert(DockUpdate.Parse(future.Replace("99.1.2","0.0.1")) == null, "No downgrade");
        Throws(()=>DockUpdate.Parse(future.Replace("99.1.2","99.1.2-preview")), "No preview");
        Throws(()=>DockUpdate.Parse(future.Replace("sha256","unknown")), "No unverifiable asset");
        Throws(()=>DockUpdate.Parse(future.Replace("Setup.exe","Other.exe")), "Missing installer");
        var resources=Path.Combine(root,"runtime-compatibility","resources");Directory.CreateDirectory(resources);
        var exe=Path.Combine(Path.GetDirectoryName(resources),"ChatGPT.exe");
        var bundle=Path.Combine(resources,"app.asar");var core=Path.Combine(resources,"codex.exe");
        File.WriteAllText(bundle,"known Desktop bundle");File.WriteAllText(core,"known core bytes");
        var bundleHash=RuntimeCompatibility.Hash(bundle);var coreHash=RuntimeCompatibility.Hash(core);
        RuntimeCompatibility.RequireAssets(exe,bundleHash,coreHash);Assert(true,"Known bundle and core bytes match the compatibility baseline");
        File.WriteAllText(core,"changed core bytes");
        Throws(()=>RuntimeCompatibility.RequireAssets(exe,bundleHash,coreHash),"A core-only update is rejected even when app.asar is unchanged");
        File.WriteAllText(core,"known core bytes");File.WriteAllText(bundle,"changed Desktop bundle");
        Throws(()=>RuntimeCompatibility.RequireAssets(exe,bundleHash,coreHash),"A Desktop-only update is rejected");
        File.WriteAllText(bundle,"known Desktop bundle");
        var cache=Path.Combine(root,"runtime-cache-copy","resources");Directory.CreateDirectory(cache);
        File.Copy(bundle,Path.Combine(cache,"app.asar"));File.Copy(core,Path.Combine(cache,"codex.exe"));
        RuntimeCompatibility.RequireAssets(Path.Combine(Path.GetDirectoryName(cache),"ChatGPT.exe"),bundleHash,coreHash);
        Assert(true,"Content-identical runtime copies remain compatible regardless of their cache location");
        RuntimeCompatibility.RequireCoreOverride(null,coreHash);RuntimeCompatibility.RequireCoreOverride(" ",coreHash);
        Assert(true,"Absent optional runtime overrides preserve normal package selection");
        RuntimeCompatibility.RequireCoreOverride(Path.Combine(cache,"codex.exe"),coreHash);
        Assert(true,"A known content-identical CLI override is accepted");
        var activationCache=Path.Combine(root,"existing-activation-cache");var known=Path.Combine(activationCache,"known");Directory.CreateDirectory(known);
        var cachedCore=Path.Combine(known,"codex.exe");File.WriteAllText(cachedCore,"known core bytes");
        Assert(RuntimeCompatibility.ExistingActivationCore(exe,bundleHash,coreHash,activationCache)==core,"An existing complete package prefers its own validated bundled core.");
        File.Delete(core);
        Assert(RuntimeCompatibility.ExistingActivationCore(exe,bundleHash,coreHash,activationCache)==cachedCore,"A superseded package missing its core can use an exact known cache copy for activation.");
        File.WriteAllText(cachedCore,"unknown core bytes");
        Throws(()=>RuntimeCompatibility.ExistingActivationCore(exe,bundleHash,coreHash,activationCache),"An unvalidated cached core cannot activate a hidden existing account.");
        File.WriteAllText(cachedCore,"known core bytes");File.WriteAllText(bundle,"changed Desktop bundle");
        Throws(()=>RuntimeCompatibility.ExistingActivationCore(exe,bundleHash,coreHash,activationCache),"A known cache cannot bypass a changed existing Desktop bundle.");
        File.WriteAllText(bundle,"known Desktop bundle");File.WriteAllText(core,"changed bundled core");
        Throws(()=>RuntimeCompatibility.ExistingActivationCore(exe,bundleHash,coreHash,activationCache),"A changed existing bundled core is not silently overridden by a known cache.");
        File.WriteAllText(core,"known core bytes");
        Throws(()=>RuntimeCompatibility.RequireCoreOverride("codex",coreHash),"An unresolved PATH override cannot silently bypass runtime validation");
        File.WriteAllText(Path.Combine(cache,"codex.exe"),"unvalidated override");
        Throws(()=>RuntimeCompatibility.RequireCoreOverride(Path.Combine(cache,"codex.exe"),coreHash),"An unknown custom core override is rejected without changing its bytes");
        Assert(File.ReadAllText(Path.Combine(cache,"codex.exe"))=="unvalidated override","Rejected runtime overrides are preserved for deliberate revalidation");
        File.Delete(core);Throws(()=>RuntimeCompatibility.RequireAssets(exe,bundleHash,coreHash),"Missing core bytes cannot supply compatibility proof");
        File.Delete(bundle);Throws(()=>RuntimeCompatibility.RequireAssets(exe,bundleHash,coreHash),"Missing bundle bytes cannot supply compatibility proof");
        RuntimeCompatibility.RequirePackages(RuntimeCompatibility.DesktopPackage,RuntimeCompatibility.PrimaryRuntime);
        Assert(true,"Known registered Desktop and primary runtime identities are accepted");
        Throws(()=>RuntimeCompatibility.RequirePackages("another-desktop",RuntimeCompatibility.PrimaryRuntime),"A native Desktop package change is rejected even with matching JavaScript");
        Throws(()=>RuntimeCompatibility.RequirePackages(RuntimeCompatibility.DesktopPackage,"another-runtime"),"A primary-runtime update requires revalidation");
        Throws(()=>RuntimeCompatibility.RequirePackages(RuntimeCompatibility.DesktopPackage,null),"Missing primary-runtime registration is not assumed compatible");
        Throws(()=>RuntimeCompatibility.RequirePackages(null,RuntimeCompatibility.PrimaryRuntime),"Missing Desktop registration is not assumed compatible");
        RuntimeCompatibility.RequireLauncherPackages(RuntimeCompatibility.CurrentLauncherDesktop, RuntimeCompatibility.CurrentLauncherRuntime);
        Assert(true, "The current package pair is accepted for the isolated launcher.");
        Throws(() => RuntimeCompatibility.RequirePackages(RuntimeCompatibility.CurrentLauncherDesktop, RuntimeCompatibility.CurrentLauncherRuntime),
            "The launcher package pair does not qualify the legacy managed integration.");
        Throws(() => RuntimeCompatibility.RequireLauncherPackages(RuntimeCompatibility.CurrentLauncherDesktop, RuntimeCompatibility.PrimaryRuntime),
            "The current Desktop package cannot be combined with an arbitrary primary runtime.");
        string launcherBundle, launcherCore;
        RuntimeCompatibility.RequireLauncherPackages(RuntimeCompatibility.RetiredLauncherDesktop,RuntimeCompatibility.CurrentLauncherRuntime);
        var retired = Path.Combine(root,RuntimeCompatibility.RetiredLauncherDesktop,"app","ChatGPT.exe");
        Assert(RuntimeCompatibility.TryGetLauncherAssetHashes(retired,out launcherBundle,out launcherCore) &&
            launcherBundle=="989c8e9108b1cc6c60e794d6ab3269371a77a18e3cd2de274294219b9e2b3475" &&
            launcherCore=="354298e06c4272b6e5413bfd0554bc8f35e7862bc0dabe432909948964751beb",
            "The older Desktop keeps its original hashes even though it shares the primary runtime.");
        var current = Path.Combine(root, RuntimeCompatibility.CurrentLauncherDesktop, "app", "ChatGPT.exe");
        Assert(RuntimeCompatibility.TryGetLauncherAssetHashes(current, out launcherBundle, out launcherCore) &&
            launcherBundle == RuntimeCompatibility.CurrentLauncherBundle && launcherCore == RuntimeCompatibility.CurrentLauncherCore,
            "Current hidden-window activation selects the current build's asset hashes.");
        RuntimeCompatibility.RequireLauncherPackages(RuntimeCompatibility.PreviousLauncherDesktop, RuntimeCompatibility.PreviousLauncherRuntime);
        Throws(() => RuntimeCompatibility.RequireLauncherPackages(RuntimeCompatibility.CurrentLauncherDesktop, RuntimeCompatibility.PreviousLauncherRuntime),
            "An old runtime cannot launch the new Desktop.");
        Throws(() => RuntimeCompatibility.RequireLauncherPackages(RuntimeCompatibility.PreviousLauncherDesktop, RuntimeCompatibility.CurrentLauncherRuntime),
            "A new runtime cannot launch the old Desktop.");
        var previous = Path.Combine(root, RuntimeCompatibility.PreviousLauncherDesktop, "app", "ChatGPT.exe");
        Assert(RuntimeCompatibility.TryGetLauncherAssetHashes(previous, out launcherBundle, out launcherCore) &&
            launcherBundle == RuntimeCompatibility.PreviousLauncherBundle && launcherCore == RuntimeCompatibility.PreviousLauncherCore,
            "The previous Desktop retains its own activation hashes.");
        var legacy = Path.Combine(root, RuntimeCompatibility.DesktopPackage, "app", "ChatGPT.exe");
        Assert(RuntimeCompatibility.TryGetLauncherAssetHashes(legacy, out launcherBundle, out launcherCore) &&
            launcherBundle == DesktopRuntime.ValidatedBundleHash && launcherCore == RuntimeCompatibility.CoreHash,
            "Existing older profiles keep their original restore hashes.");
        Assert(!RuntimeCompatibility.TryGetLauncherAssetHashes(exe, out launcherBundle, out launcherCore),
            "A different executable folder cannot select a launcher asset baseline.");
        return checks;
    }
}
