using System;
using System.IO;
using System.Security.Cryptography;

namespace CodexDock
{
    internal sealed class DesktopInstallation
    {
        public string InstallLocation {get;set;}
        public string DesktopPackage {get;set;}
        public string PrimaryRuntime {get;set;}
    }
    internal static class RuntimeCompatibility
    {
        public const string DesktopPackage="OpenAI.Codex_26.1209.5187.0_x64__2p2nqsd0c76g0";
        public const string PrimaryRuntime="OpenAI.CodexPrimaryRuntime.v26-1210-742-0_26.1210.742.0_x64__3k8sg7r9htsxt";
        public const string CoreHash="1b282960b16ec4295ca060ea1dd3f7db6825f6d4c5f030c8e63fb78ab717c418";
        internal const string PreviousLauncherDesktop = "OpenAI.Codex_26.1215.5372.0_x64__2p2nqsd0c76g0";
        internal const string PreviousLauncherRuntime = "OpenAI.CodexPrimaryRuntime.v26-1218-836-0_26.1218.836.0_x64__3k8sg7r9htsxt";
        internal const string PreviousLauncherBundle = "83f774a7bc1eb313be2f8dec21de074db609ab1bc94e135eee051f835cc5f9c8";
        internal const string PreviousLauncherCore = "eec68e349be489dae916a63c8d63ded1e5ed4467d8938672f48fd8fcd3f47e57";
        internal const string RetiredLauncherDesktop = "OpenAI.Codex_26.1218.6710.0_x64__2p2nqsd0c76g0";
        internal const string CurrentLauncherDesktop = "OpenAI.Codex_26.1218.14179.0_x64__2p2nqsd0c76g0";
        internal const string CurrentLauncherRuntime = "OpenAI.CodexPrimaryRuntime.v26-1221-1159-0_26.1221.1159.0_x64__3k8sg7r9htsxt";
        internal const string CurrentLauncherBundle = "677cc6970dc57de4bed3a65e5575e51945acdcd93d44b5b0c82ccc04815c8880";
        internal const string CurrentLauncherCore = "fec77e622ad6f7f56da64dfc0cfc52adc0b5e2d86fe05c70460c2ec1c3d2c330";
        internal static string Hash(string path)
        {
            // CNG avoids the managed SHA implementation's cost when reading
            // the large bundled core. Nothing is executed to identify it.
            using(var hash=new SHA256Cng())
            using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
                return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
        }
        internal static void RequirePackages(string desktop,string primary)
        {
            if(desktop!=DesktopPackage || primary!=PrimaryRuntime)
                throw new InvalidOperationException("The installed Codex app or primary runtime has changed or is unavailable. Compatibility must be revalidated before opening an account through Dock. Existing windows keep running.");
        }
        internal static void RequireLauncherPackages(string desktop, string primary)
        {
            if (desktop == CurrentLauncherDesktop && primary == CurrentLauncherRuntime) return;
            if (desktop == RetiredLauncherDesktop && primary == CurrentLauncherRuntime) return;
            if (desktop == PreviousLauncherDesktop && primary == PreviousLauncherRuntime) return;
            RequirePackages(desktop, primary);
        }

        internal static string PackageNameFromExecutable(string executable)
        {
            return Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(executable))));
        }

        internal static bool TryGetLauncherAssetHashes(string executable, out string bundle, out string core)
        {
            switch (PackageNameFromExecutable(executable))
            {
                case DesktopPackage:
                    bundle = DesktopRuntime.ValidatedBundleHash;
                    core = CoreHash;
                    return true;
                case PreviousLauncherDesktop:
                    bundle = PreviousLauncherBundle;
                    core = PreviousLauncherCore;
                    return true;
                case RetiredLauncherDesktop:
                    bundle = "989c8e9108b1cc6c60e794d6ab3269371a77a18e3cd2de274294219b9e2b3475";
                    core = "354298e06c4272b6e5413bfd0554bc8f35e7862bc0dabe432909948964751beb";
                    return true;
                case CurrentLauncherDesktop:
                    bundle = CurrentLauncherBundle;
                    core = CurrentLauncherCore;
                    return true;
                default:
                    bundle = null;
                    core = null;
                    return false;
            }
        }
        internal static void RequireAssets(string exe,string expectedBundle,string expectedCore)
        {
            var resources=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(exe)),"resources");
            if(Hash(Path.Combine(resources,"app.asar"))!=expectedBundle)
                throw new InvalidOperationException("Codex Desktop has changed. Profile isolation needs to be revalidated before opening an account through Dock. Existing windows keep running.");
            if(Hash(Path.Combine(resources,"codex.exe"))!=expectedCore)
                throw new InvalidOperationException("The Codex core executable has changed. Runtime compatibility needs to be revalidated before opening an account through Dock. Existing windows keep running.");
        }
        internal static void RequireCoreOverride(string path,string expectedCore)
        {
            if(String.IsNullOrWhiteSpace(path)) return;
            if(!Path.IsPathRooted(path) || !File.Exists(path) || Hash(path)!=expectedCore)
                throw new InvalidOperationException("A custom Codex core override does not match the known runtime. Revalidate it before opening an account through Dock. The override was not changed and existing windows keep running.");
        }
        internal static string ExistingActivationCore(string exe,string expectedBundle,string expectedCore,string cache)
        {
            var resources=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(exe)),"resources");
            if(Hash(Path.Combine(resources,"app.asar"))!=expectedBundle) throw new IOException("The existing account's Desktop bundle changed. It was left running.");
            var bundled=Path.Combine(resources,"codex.exe");
            if(File.Exists(bundled)) {RequireCoreOverride(bundled,expectedCore);return bundled;}
            // Windows can remove unmapped files from the superseded package.
            // Only already-supported, byte-identical CLI cache copies qualify.
            if(Directory.Exists(cache))
            {
                var directories=Directory.GetDirectories(cache);
                if(directories.Length>64) throw new IOException("The existing runtime cache needs review before activation.");
                foreach(var directory in directories)
                {
                    var candidate=Path.Combine(directory,"codex.exe");
                    if(File.Exists(candidate) && Hash(candidate)==expectedCore) return candidate;
                }
            }
            throw new IOException("The existing account's validated core is unavailable. No replacement was launched.");
        }
    }
}
