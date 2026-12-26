using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace CodexDock
{
    internal static class ProfileIsolation
    {
        public static void Validate(DockSettings state)
        {
            if(state==null || state.Schema!=1 || state.Profiles==null || state.Profiles.Count>ProfileLimits.Maximum)
                throw new IOException("Invalid profile registry. Restore a known backup; existing account windows keep running.");
            var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var profile in state.Profiles)
            {
                if(profile==null || String.IsNullOrEmpty(profile.Id) || !Regex.IsMatch(profile.Id,@"\A[a-zA-Z0-9_-]{1,64}\z") || !ids.Add(profile.Id))
                    throw new IOException("Profile identities are invalid or duplicated. The registry was left intact.");
                if(String.IsNullOrWhiteSpace(profile.Name) || profile.Name.Length>40 || profile.Name.Any(Char.IsControl))
                    throw new IOException("A profile label is invalid. The registry was left intact.");
                if(profile.IsDefault && (profile.Id!="default" || !String.IsNullOrEmpty(profile.Root) || !String.IsNullOrEmpty(profile.WebDirectory)))
                    throw new IOException("The default account's data paths cannot be overridden in the profile registry.");
                if(!profile.IsDefault && (profile.Id=="default" || !Absolute(profile.Root) || !Absolute(profile.WebDirectory)))
                    throw new IOException("An isolated profile needs its own absolute data paths.");
            }
            var paths=new List<string>();
            // Reserve known default locations even before the default roster entry
            // is adopted. The MSIX path is reserved conservatively as well.
            paths.Add(PlannedDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex")));
            paths.Add(PlannedDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"Codex")));
            paths.Add(PlannedDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Packages","OpenAI.Codex_2p2nqsd0c76g0","LocalCache","Roaming","Codex")));
            foreach(var profile in state.Profiles.Where(p=>!p.IsDefault))
            {
                var own=new[] {Path.Combine(profile.Root,"codex"),Path.Combine(profile.Root,"app"),profile.WebDirectory}.Select(PlannedDirectory).ToList();
                foreach(var path in own)
                {
                    if(paths.Any(other=>CheckoutPolicy.Overlaps(other,path)))
                        throw new IOException("Account data folders overlap. Choose separate profile folders before opening an account; existing windows keep running.");
                    paths.Add(path);
                }
            }
        }

        private static bool Absolute(string path)
        {
            if(String.IsNullOrWhiteSpace(path) || path.Any(Char.IsControl)) return false;
            var normalized=path.Replace('/','\\');
            // Win32 may trim these suffixes when creating a missing directory.
            // Defer this ambiguous form instead of treating future aliases as separate.
            if(normalized.Split('\\').Any(part=>part.EndsWith(".",StringComparison.Ordinal) || part.EndsWith(" ",StringComparison.Ordinal))) return false;
            var root=Path.GetPathRoot(normalized);
            return !String.IsNullOrEmpty(root) && root.Length>=3 && root.EndsWith("\\",StringComparison.Ordinal) && (root[1]==':' || root.StartsWith("\\\\",StringComparison.Ordinal));
        }

        internal static string PlannedDirectory(string path)
        {
            var current=Path.GetFullPath(path); var missing=new Stack<string>();
            while(true)
            {
                FileAttributes? attributes=null;
                try
                {
                    attributes=File.GetAttributes(current);
                }
                catch(FileNotFoundException) { }
                catch(DirectoryNotFoundException) { }
                if(attributes.HasValue)
                {
                    if((attributes.Value&FileAttributes.Directory)==0) throw new IOException("A profile data path points to a file.");
                    var physical=Native.CanonicalDirectory(current);
                    foreach(var part in missing) physical=Path.Combine(physical,part);
                    return physical.TrimEnd('\\')+"\\";
                }
                // Access errors and unresolved existing reparse points must not
                // be treated as evidence of a separate, safely missing folder.
                var parent=Path.GetDirectoryName(current.TrimEnd('\\'));
                if(String.IsNullOrEmpty(parent)) throw new IOException("Cannot establish profile folder identity.");
                missing.Push(Path.GetFileName(current.TrimEnd('\\')));current=parent;
            }
        }
    }
}
