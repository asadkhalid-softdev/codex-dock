using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace CodexDock
{
    public sealed class Profile
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Root { get; set; }
        public string WebDirectory { get; set; }
        public bool IsDefault { get; set; }
    }

    public sealed class DockSettings
    {
        public int Schema { get; set; }
        public List<Profile> Profiles { get; set; }
        public DockSettings() { Schema = 1; Profiles = new List<Profile>(); }
    }

    internal sealed class ProfileStore
    {
        public readonly string Root;
        private readonly string file;
        private readonly string mutexName;
        public ProfileStore(string root)
        {
            Root = Path.GetFullPath(root);
            Directory.CreateDirectory(Root);
            var physical=Native.CanonicalDirectory(Root);
            Root=physical.Length>Path.GetPathRoot(physical).Length ? physical.TrimEnd('\\') : physical;
            file = Path.Combine(Root, "profiles.json");
            using (var hash = SHA256.Create())
                mutexName = "Local\\CodexDock.Store." + BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(Root.ToUpperInvariant()))).Replace("-", "");
        }

        public T Update<T>(Func<DockSettings, T> action)
        {
            using (var mutex = new Mutex(false, mutexName))
            {
                bool acquired = false;
                try
                {
                    try { acquired = mutex.WaitOne(5000); } catch (AbandonedMutexException) { acquired = true; }
                    if (!acquired) throw new IOException("Another Dock operation is still updating profiles. Try again.");
                    var json = new JavaScriptSerializer();
                    if(!File.Exists(file) && File.Exists(file+".bak")) throw new IOException("The profile registry is missing. Restore profiles.json from its backup before opening another account. Existing windows keep running.");
                    var state = File.Exists(file) ? json.Deserialize<DockSettings>(File.ReadAllText(file)) : new DockSettings();
                    ProfileIsolation.Validate(state);
                    var before = json.Serialize(state);
                    var result = action(state);
                    ProfileIsolation.Validate(state);
                    var after = json.Serialize(state);
                    if (File.Exists(file) && before == after) return result;
                    var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                        { writer.Write(after); writer.Flush(); stream.Flush(true); }
                        if (File.Exists(file)) File.Replace(temp, file, file + ".bak");
                        else File.Move(temp, file);
                    }
                    finally { if (File.Exists(temp)) File.Delete(temp); }
                    return result;
                }
                finally { if (acquired) mutex.ReleaseMutex(); }
            }
        }

        public List<Profile> Read() { return Update(s => s.Profiles); }

        public Profile Add(string name)
        {
            if (String.IsNullOrWhiteSpace(name) || name.Trim().Length > 40) throw new ArgumentException("Use a profile name of 1 to 40 characters.");
            return Update(s =>
            {
                if (s.Profiles.Count >= ProfileLimits.Maximum) throw new InvalidOperationException("Codex Dock supports "+ProfileLimits.Maximum+" profiles, including the default account.");
                if (s.Profiles.Exists(p => String.Equals(p.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))) throw new ArgumentException("Choose a different profile name.");
                var id = Guid.NewGuid().ToString("N");
                var root = Path.Combine(Root, "profiles", id);
                var profile = new Profile { Id = id, Name = name.Trim(), Root = root, WebDirectory = Path.Combine(root, "web") };
                Directory.CreateDirectory(root);
                s.Profiles.Add(profile);
                return profile;
            });
        }
    }
}
