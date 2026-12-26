using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CodexDock
{
    internal sealed class WorkspaceOrganization
    {
        public int Schema { get; set; }
        public Dictionary<string, string> AddedSections { get; set; }
        public Dictionary<string, string> SectionNames { get; set; }
        public Dictionary<string, string> ProjectNames { get; set; }
        public Dictionary<string, string> ChatNames { get; set; }
        public Dictionary<string, string> ChatSections { get; set; }

        public WorkspaceOrganization()
        {
            Schema = 1;
            AddedSections = new Dictionary<string, string>();
            SectionNames = new Dictionary<string, string>();
            ProjectNames = new Dictionary<string, string>();
            ChatNames = new Dictionary<string, string>();
            ChatSections = new Dictionary<string, string>();
        }

        internal string ProjectName(WorkspaceProject project) { return Name(ProjectNames, project.Key, project.Name); }
        internal string SectionName(string key, string name) { return Name(SectionNames, key, name); }
        internal string ChatName(WorkspaceChat chat) { return Name(ChatNames, chat.Key, chat.Title); }
        internal string ChatSection(WorkspaceChat chat) { return Name(ChatSections, chat.Key, chat.Section); }

        internal IEnumerable<KeyValuePair<string,string>> Sections(WorkspaceSnapshot index)
        {
            return index.Sections.Concat(AddedSections).Where(section => section.Key != WorkspaceIndex.Pinned)
                .Select(section => new KeyValuePair<string,string>(section.Key, SectionName(section.Key, section.Value)))
                .OrderBy(section => section.Value, StringComparer.CurrentCultureIgnoreCase);
        }

        private static string Name(Dictionary<string, string> names, string key, string fallback)
        { string value; return names.TryGetValue(key, out value) ? value : fallback; }
    }

    internal sealed class WorkspaceOrganizationStore
    {
        private readonly AtomicJsonFile<WorkspaceOrganization> state;
        internal WorkspaceOrganizationStore(string dockRoot)
        { state = new AtomicJsonFile<WorkspaceOrganization>(Path.Combine(dockRoot, "workspace.json"), Valid); }

        internal WorkspaceOrganization Read() { return state.Update(value => value); }

        internal WorkspaceOrganization Apply(Action<WorkspaceOrganization> edit)
        { return state.Update(value => { edit(value); return value; }); }

        internal static bool ValidName(string name)
        { return !String.IsNullOrWhiteSpace(name) && name.Length <= 160 && !name.Any(Char.IsControl); }

        private static bool Valid(WorkspaceOrganization value)
        {
            return value.Schema == 1 && ValidMap(value.AddedSections, ValidName) && ValidMap(value.SectionNames, ValidName) &&
                ValidMap(value.ProjectNames, ValidName) && ValidMap(value.ChatNames, ValidName) &&
                ValidMap(value.ChatSections, key => key != null && key.Length <= 512 && !key.Any(Char.IsControl));
        }
        private static bool ValidMap(Dictionary<string, string> map, Func<string, bool> validValue)
        { return map != null && map.Count <= 50000 && map.All(pair => pair.Key.Length > 0 && pair.Key.Length <= 32000 && validValue(pair.Value)); }
    }
}
