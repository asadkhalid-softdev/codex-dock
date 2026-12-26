using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace CodexDock
{
    internal sealed class WorkspaceScope
    {
        internal string User;
        internal string Account;
        internal string Key { get { return AccountIdentity.ScopeKey(Account, User); } }
    }

    internal sealed class WorkspaceProject
    {
        internal string Key;
        internal string Name;
        internal string[] Roots;
    }

    internal sealed class WorkspaceChat
    {
        internal string Id;
        internal string ProfileId;
        internal string Scope;
        internal string Title;
        internal string Project;
        internal string Section;
        internal long Recency;
        internal bool Running;
        internal bool Pinned;
        internal string Key { get { return ProfileId + "|" + Scope + "|" + Id; } }
    }

    internal sealed class WorkspaceSnapshot
    {
        internal readonly Dictionary<string, WorkspaceProject> Projects = new Dictionary<string, WorkspaceProject>();
        internal readonly Dictionary<string, string> Sections = new Dictionary<string, string>();
        internal readonly List<WorkspaceChat> Chats = new List<WorkspaceChat>();
        internal readonly List<string> Unavailable = new List<string>();

        internal void Merge(WorkspaceSnapshot other)
        {
            foreach (var project in other.Projects) if (!Projects.ContainsKey(project.Key)) Projects.Add(project.Key, project.Value);
            foreach (var section in other.Sections) if (!Sections.ContainsKey(section.Key)) Sections.Add(section.Key, section.Value);
            Chats.AddRange(other.Chats);
        }
    }

    internal static class WorkspaceIndex
    {
        private const long MaximumDesktopStateLength = 16 * 1024 * 1024;
        internal const string NoProject = "unassigned";
        internal const string Pinned = "pinned";
        internal const string NoSection = "";
        private const string VisibleThreads = " FROM threads WHERE archived=0 AND attached_thread_parent_id IS NULL" +
            " AND source IN ('vscode','cli','appServer','app_server','exec')" +
            " AND ((creator_user_id IS NULL AND creator_account_id IS NULL) OR (creator_user_id=?1 AND creator_account_id=?2))";

        internal static WorkspaceScope ReadScope(Profile profile)
        {
            var path = Path.Combine(AccountIdentity.Home(profile), "auth.json");
            if (!File.Exists(path)) return null;
            var auth = ReadJson(path, 1024 * 1024);
            var tokens = Object(auth, "tokens");
            var claims = AccountIdentity.DecodeClaims(Text(tokens, "id_token"));
            var user = Text(Object(claims, "https://api.openai.com/auth"), "chatgpt_user_id");
            var account = Text(tokens, "account_id");
            return String.IsNullOrWhiteSpace(user) || String.IsNullOrWhiteSpace(account) ? null : new WorkspaceScope { User = user, Account = account };
        }

        internal static WorkspaceSnapshot Read(Profile profile, WorkspaceBackend backend)
        {
            var scope = ReadScope(profile);
            if (scope == null) return new WorkspaceSnapshot();
            var home = AccountIdentity.Home(profile);
            var result = ReadLocal(profile.Id, scope, home, profile.IsDefault ? home : Path.Combine(home, "sqlite"), backend);
            var current = ReadScope(profile);
            if (current == null || scope.Key != current.Key) return new WorkspaceSnapshot();
            return result;
        }

        internal static bool StillVisible(Profile profile, WorkspaceChat chat)
        {
            var scope = ReadScope(profile);
            if (scope == null || scope.Key != chat.Scope || profile.Id != chat.ProfileId) return false;
            var home = AccountIdentity.Home(profile);
            var path = Path.Combine(profile.IsDefault ? home : Path.Combine(home, "sqlite"), "state_5.sqlite");
            if (!File.Exists(path)) return false;
            using (var state = new WorkspaceSqlite(path))
                return state.Query("SELECT id" + VisibleThreads + " AND id=?3", scope.User, scope.Account, chat.Id).Count == 1;
        }

        internal static WorkspaceSnapshot ReadLocal(string profile, WorkspaceScope scope, string home, string sqliteHome, WorkspaceBackend backend)
        {
            var result = new WorkspaceSnapshot();
            var index = Path.Combine(sqliteHome, "state_5.sqlite");
            if (!File.Exists(index)) return result;
            var desktopPath = Path.Combine(home, ".codex-global-state.json");
            var desktop = File.Exists(desktopPath) ? ReadJson(desktopPath, MaximumDesktopStateLength) : null;
            var projects = new Dictionary<string, WorkspaceProject>();
            var sections = new Dictionary<string, string>();
            var assignments = Object(desktop, "thread-project-assignments");
            var hostAssignments = Object(desktop, "thread-project-membership-host-ids");
            var projectless = Strings(Value(desktop, "projectless-thread-ids"));
            var pinned = Strings(Value(desktop, "pinned-thread-ids"));
            var active = ActiveThreads(sqliteHome, backend);
            using (var state = new WorkspaceSqlite(index))
            {
                var roots = state.Query("SELECT project_id,path FROM project_roots ORDER BY position").ToLookup(row => row[0], row => row[1]);
                foreach (var row in state.Query("SELECT id,name FROM projects ORDER BY position,name"))
                    AddProject(result, projects, row[0], row[1], roots[row[0]]);
                var projectAliases = Object(Object(desktop, "app-server-project-id-by-legacy-project-id-by-host"), "local");
                var legacy = Object(desktop, "local-projects");
                if (legacy != null)
                    foreach (var entry in legacy)
                    {
                        var metadata = entry.Value as Dictionary<string, object>;
                        var alias = Text(projectAliases, entry.Key);
                        WorkspaceProject project;
                        if (alias != null && projects.TryGetValue(alias, out project)) projects[entry.Key] = project;
                        else AddProject(result, projects, entry.Key, Text(metadata, "name"), Strings(Value(metadata, "rootPaths")));
                    }
                foreach (var row in state.Query("SELECT id,name FROM thread_sections"))
                {
                    var name = Clean(row[1]);
                    if (name == null) continue;
                    var key = String.Equals(name, "Pinned", StringComparison.OrdinalIgnoreCase) ? Pinned : "native:" + name.ToUpperInvariant();
                    sections[row[0]] = key;
                    if (!result.Sections.ContainsKey(key)) result.Sections[key] = name;
                }
                foreach (var row in state.Query("SELECT id,name,title,project_id,thread_section_id,is_pinned,COALESCE(recency_at_ms,updated_at_ms,0),cwd" + VisibleThreads + " ORDER BY 7 DESC", scope.User, scope.Account))
                {
                    Guid id;
                    if (!Guid.TryParseExact(row[0], "D", out id)) continue;
                    var threadId = row[0];
                    var projectId = row[3];
                    var assignmentHost = Text(hostAssignments, threadId);
                    var local = String.IsNullOrEmpty(assignmentHost) || assignmentHost == "local";
                    if (!local) continue;
                    if (String.IsNullOrEmpty(projectId)) projectId = Text(Object(assignments, threadId), "projectId");
                    WorkspaceProject project;
                    if (projectless.Contains(threadId)) project = null;
                    else if (projectId == null || !projects.TryGetValue(projectId, out project))
                        project = ProjectForFolder(result.Projects.Values, row[7]);
                    string section;
                    if (!sections.TryGetValue(row[4] ?? "", out section)) section = NoSection;
                    long recency;
                    Int64.TryParse(row[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out recency);
                    var chatPinned = row[5] == "1" || pinned.Contains(threadId) || section == Pinned;
                    result.Chats.Add(new WorkspaceChat { Id = threadId, ProfileId = profile, Scope = scope.Key,
                        Title = Clean(row[1]) ?? Clean(row[2]) ?? "Untitled chat", Project = project == null ? NoProject : project.Key,
                        Section = chatPinned ? Pinned : section, Pinned = chatPinned, Running = active.Contains(threadId), Recency = recency });
                }
            }
            if (backend == null || !backend.IsAlive) foreach (var chat in result.Chats) chat.Running = false;
            return result;
        }

        private static HashSet<string> ActiveThreads(string sqliteHome, WorkspaceBackend backend)
        {
            var path = Path.Combine(sqliteHome, "thread_history_1.sqlite");
            if (backend == null || !backend.IsAlive || !File.Exists(path)) return new HashSet<string>();
            using (var history = new WorkspaceSqlite(path))
                return new HashSet<string>(history.Query("SELECT DISTINCT candidate.thread_id FROM thread_turns AS candidate" +
                    " WHERE candidate.status='inProgress' AND candidate.completed_at IS NULL AND candidate.started_at>=CAST(?1 AS INTEGER)" +
                    " AND NOT EXISTS (SELECT 1 FROM thread_turns AS later WHERE later.thread_id=candidate.thread_id AND later.rollout_ordinal>candidate.rollout_ordinal)",
                    backend.StartedAtSeconds.ToString(CultureInfo.InvariantCulture)).Select(row => row[0]));
        }

        private static void AddProject(WorkspaceSnapshot result, Dictionary<string, WorkspaceProject> projects, string id, string name, IEnumerable<string> values)
        {
            name = Clean(name);
            if (name == null || String.IsNullOrWhiteSpace(id)) return;
            var roots = values.Select(NormalizePath).Where(v => v != null).Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(v => v, StringComparer.OrdinalIgnoreCase).ToArray();
            if (roots.Length == 0) return; // Local projects have absolute Windows roots.
            var key = "roots:" + String.Join("|", roots.Select(r => r.ToUpperInvariant()));
            WorkspaceProject project;
            if (!result.Projects.TryGetValue(key, out project))
                result.Projects[key] = project = new WorkspaceProject { Key = key, Name = name, Roots = roots };
            projects[id] = project;
        }

        private static WorkspaceProject ProjectForFolder(IEnumerable<WorkspaceProject> projects, string cwd)
        {
            var path = NormalizePath(cwd);
            if (path == null) return null;
            return projects.SelectMany(p => p.Roots.Select(r => new { Project = p, Root = r }))
                .Where(x => String.Equals(x.Root, path, StringComparison.OrdinalIgnoreCase) || path.StartsWith(x.Root + "\\", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.Root.Length).Select(x => x.Project).FirstOrDefault();
        }

        private static string NormalizePath(string path)
        {
            if (String.IsNullOrWhiteSpace(path)) return null;
            if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) path = @"\\" + path.Substring(8);
            else if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) path = path.Substring(4);
            try
            {
                var root = Path.GetPathRoot(path);
                if (String.IsNullOrEmpty(root) || root.Length < 3 || (!root.StartsWith(@"\\", StringComparison.Ordinal) && root[1] != ':')) return null;
                return Path.GetFullPath(path).TrimEnd('\\', '/');
            }
            catch (ArgumentException) { return null; }
            catch (NotSupportedException) { return null; }
            catch (PathTooLongException) { return null; }
        }

        internal static string Clean(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) return null;
            return new string(value.Select(c => Char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        }
        private static HashSet<string> Strings(object value)
        { var list = value as IList; return new HashSet<string>(list == null ? Enumerable.Empty<string>() : list.OfType<string>()); }
        private static Dictionary<string, object> ReadJson(string path, long limit)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream, Encoding.UTF8, true))
            {
                if (stream.Length > limit) throw new IOException("A local Codex data file is too large to read.");
                return new JavaScriptSerializer { MaxJsonLength = (int)limit }.Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
            }
        }
        private static object Value(Dictionary<string, object> source, string key)
        { object value; return source != null && source.TryGetValue(key, out value) ? value : null; }
        private static Dictionary<string, object> Object(Dictionary<string, object> source, string key)
        { return Value(source, key) as Dictionary<string, object>; }
        private static string Text(Dictionary<string, object> source, string key) { return Value(source, key) as string; }
    }
}
