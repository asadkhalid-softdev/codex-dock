using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CodexDock
{
    internal sealed class WorkspacePanel : UserControl
    {
        private const string AllProjects = "all";
        private const string ProjectsGroup = "sidebar:projects";
        private const string SectionsGroup = "sidebar:sections";
        private readonly TextBox search = new TextBox();
        private readonly ComboBox viewer = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, DrawMode = DrawMode.OwnerDrawFixed, AccessibleName = "View as account" };
        private readonly WorkspaceList projects = new WorkspaceList("Shared projects and sections");
        private readonly WorkspaceList chats = new WorkspaceList("Shared chats");
        private readonly Label heading = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Margin = new Padding(0) };
        private readonly Label footer = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Margin = new Padding(0) };
        private readonly Button projectHeading = new Button { Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat, TextAlign = ContentAlignment.MiddleLeft,
            UseMnemonic = false, Margin = new Padding(0), Padding = new Padding(0), Visible = false, Cursor = Cursors.Hand };
        private readonly HashSet<string> collapsed = new HashSet<string>();
        private readonly ToolTip tips = new ToolTip();
        private readonly Action<WorkspaceChat> openChat;
        private readonly WorkspaceOrganizationStore organizationStore;
        private WorkspaceSnapshot index = new WorkspaceSnapshot();
        private WorkspaceOrganization organization = new WorkspaceOrganization();
        private Dictionary<string, AccountView> identities = new Dictionary<string, AccountView>();
        private CodexTheme theme = new CodexTheme(false);
        private string currentProject = AllProjects;
        private string currentSection;
        private string viewerId;
        private string feedback;
        private string loadError;
        private bool loaded;
        private bool canEdit;
        private bool changingViewer;
        private List<Profile> profiles = new List<Profile>();

        internal WorkspacePanel(string dockRoot, Action<WorkspaceChat> openChat)
        {
            this.openChat = openChat;
            organizationStore = new WorkspaceOrganizationStore(dockRoot);
            AccessibleName = "Shared workspace";
            Dock = DockStyle.Fill;
            var view = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(18, 8, 18, 9) };
            view.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            view.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            view.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));

            var tools = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new Padding(0, 4, 0, 5) };
            tools.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 65));
            tools.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35));
            search.Dock = DockStyle.Fill;
            search.Margin = new Padding(0, 2, 10, 0);
            search.AccessibleName = "Search projects, sections, and chats";
            search.HandleCreated += (sender, args) => SendMessage(search.Handle, 0x1501, new IntPtr(1), search.AccessibleName);
            search.TextChanged += (sender, args) => Render();
            search.KeyDown += (sender, args) =>
            {
                if (args.KeyCode == Keys.Down && chats.Items.Count > 0) { chats.Focus(); args.Handled = true; }
                if (args.KeyCode == Keys.Escape && search.TextLength != 0) { search.Clear(); args.SuppressKeyPress = true; }
            };
            viewer.HandleCreated += (sender, args) => ApplyNativeTheme(viewer, theme);
            viewer.DrawItem += DrawViewer;
            viewer.Dock = DockStyle.Fill;
            viewer.Margin = new Padding(0, 2, 0, 0);
            viewer.SelectedIndexChanged += (sender, args) =>
            {
                if (changingViewer || viewer.SelectedIndex < 0 || viewer.SelectedIndex >= profiles.Count) return;
                viewerId = profiles[viewer.SelectedIndex].Id;
                Render();
            };
            tools.Controls.Add(search, 0, 0);
            tools.Controls.Add(viewer, 1, 0);
            view.Controls.Add(tools, 0, 0);

            var columns = new SplitContainer { Dock = DockStyle.Fill, Margin = new Padding(0), Size = new Size(520, 200),
                FixedPanel = FixedPanel.Panel1, SplitterWidth = 9, SplitterDistance = 248, Panel1MinSize = 140, Panel2MinSize = 250,
                AccessibleName = "Resize projects and sections" };
            columns.Paint += (sender, args) =>
            {
                var divider = columns.SplitterRectangle;
                using (var pen = new Pen(theme.Border)) args.Graphics.DrawLine(pen, divider.Left + divider.Width / 2, divider.Top,
                    divider.Left + divider.Width / 2, divider.Bottom);
            };
            columns.Panel1.Padding = new Padding(0, 3, 0, 0);
            projects.Margin = new Padding(0);
            columns.Panel1.Controls.Add(projects);
            var detail = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new Padding(0) };
            detail.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            detail.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var head = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 3) };
            heading.Font = new Font("Segoe UI Semibold", 14);
            projectHeading.Font = heading.Font;
            projectHeading.FlatAppearance.BorderSize = 0;
            projectHeading.Click += (sender, args) => ToggleGroup("project:" + currentProject);
            footer.Font = new Font("Segoe UI", 9);
            head.Controls.Add(heading);
            head.Controls.Add(projectHeading);
            detail.Controls.Add(head, 0, 0);
            chats.Margin = new Padding(0);
            detail.Controls.Add(chats, 0, 1);
            columns.Panel2.Controls.Add(detail);
            view.Controls.Add(columns, 0, 1);
            view.Controls.Add(footer, 0, 2);
            Controls.Add(view);

            projects.ActivateRow += Navigate;
            projects.OpenRowMenu += ShowMenu;
            chats.ActivateRow += row => { if (row.Chat != null) openChat(row.Chat); else Navigate(row); };
            chats.OpenRowMenu += ShowMenu;
            Render();
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wparam, string lparam);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr window, string name, string subId);

        internal static void ApplyNativeTheme(Control control, CodexTheme palette)
        {
            if (control.IsHandleCreated) SetWindowTheme(control.Handle, palette.Dark ? "DarkMode_Explorer" : null, null);
        }

        private void DrawViewer(object sender, DrawItemEventArgs args)
        {
            var selected = (args.State & DrawItemState.Selected) != 0;
            using (var fill = new SolidBrush(selected ? theme.Hover : theme.Surface)) args.Graphics.FillRectangle(fill, args.Bounds);
            var item = args.Index >= 0 ? viewer.Items[args.Index] as string : null;
            if (item != null)
                TextRenderer.DrawText(args.Graphics, item, viewer.Font, Rectangle.Inflate(args.Bounds, -4, 0), theme.Text,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            args.DrawFocusRectangle();
        }

        internal WorkspaceOrganization ReadOrganization() { return organizationStore.Read(); }

        internal void SetCatalog(WorkspaceSnapshot snapshot, WorkspaceOrganization names, bool canEdit)
        {
            index = snapshot;
            if (names != null) organization = names;
            loaded = true;
            this.canEdit = canEdit;
            Render();
        }

        internal void SetAccounts(List<Profile> registered, Dictionary<string, AccountView> accounts)
        {
            profiles = registered;
            identities = new Dictionary<string, AccountView>(accounts);
            UpdateViewer();
            Render();
        }

        internal void ViewAs(string profileId)
        {
            viewerId = profileId;
            UpdateViewer();
            Render();
        }

        internal void FocusSearch() { search.Focus(); search.SelectAll(); }

        internal void SetFeedback(string value) { feedback = value; UpdateFooter(); }
        internal void SetLoadError(string value) { loadError = value; UpdateFooter(); }

        internal void SetTheme(CodexTheme next)
        {
            theme = next;
            BackColor = next.Surface;
            ForeColor = next.Text;
            projects.Theme = next;
            projects.BackColor = next.Subtle;
            projects.ForeColor = next.Text;
            chats.Theme = next;
            chats.BackColor = next.Surface;
            chats.ForeColor = next.Text;
            foreach (var control in new Control[] {search, viewer, heading, projectHeading, footer})
            { control.BackColor = next.Surface; control.ForeColor = next.Text; }
            footer.ForeColor = next.Secondary;
            foreach (var control in new Control[] {search, viewer, projects, chats}) ApplyNativeTheme(control, next);
            projectHeading.FlatAppearance.MouseOverBackColor = next.Hover;
            projectHeading.FlatAppearance.MouseDownBackColor = next.Subtle;
            projects.Invalidate();
            chats.Invalidate();
        }

        private void UpdateViewer()
        {
            changingViewer = true;
            try
            {
                if (!profiles.Any(profile => profile.Id == viewerId)) viewerId = profiles.Select(profile => profile.Id).FirstOrDefault();
                var items = profiles.Select(profile => "View as " + AccountLabel(profile.Id)).ToList();
                if (!items.SequenceEqual(viewer.Items.Cast<string>()))
                {
                    viewer.Items.Clear();
                    viewer.Items.AddRange(items.Cast<object>().ToArray());
                }
                var selected = profiles.FindIndex(profile => profile.Id == viewerId);
                if (viewer.SelectedIndex != selected) viewer.SelectedIndex = selected;
                SetTip(viewer, selected >= 0 ? items[selected] : null);
            }
            finally { changingViewer = false; }
        }

        private string AccountLabel(string profileId)
        {
            AccountView account;
            if (identities.TryGetValue(profileId, out account) && account.SignedIn && !String.IsNullOrWhiteSpace(account.Email))
                return account.Email.Trim();
            var profile = profiles.FirstOrDefault(value => value.Id == profileId);
            return profile == null ? "Account" : profile.Name;
        }

        private void ToggleGroup(string key)
        {
            if (!collapsed.Add(key)) collapsed.Remove(key);
            Render();
        }

        private void Navigate(WorkspaceRow row)
        {
            if (row.Group != null) { ToggleGroup(row.Group); return; }
            if (row.Project != null) { currentProject = row.Project; currentSection = null; }
            else if (row.Section != null) { currentSection = row.Section; currentProject = AllProjects; }
            if (search.TextLength > 0) search.Clear();
            else Render();
        }

        private void Render()
        {
            if (IsDisposed) return;
            var availableProjects = index.Projects.Values.OrderBy(project => organization.ProjectName(project), StringComparer.CurrentCultureIgnoreCase).ToList();
            var sections = organization.Sections(index).ToDictionary(section => section.Key, section => section.Value);
            sections[WorkspaceIndex.Pinned] = "Pinned";
            if (currentProject != AllProjects && currentProject != WorkspaceIndex.NoProject && !index.Projects.ContainsKey(currentProject)) currentProject = AllProjects;
            if (currentSection != null && !sections.ContainsKey(currentSection)) currentSection = null;
            var navigation = new List<WorkspaceRow>();
            var projectRows = new List<WorkspaceRow> { ProjectRow(AllProjects, "All projects") };
            projectRows.AddRange(availableProjects.Select(project => ProjectRow(project.Key, organization.ProjectName(project), project.Roots.FirstOrDefault())));
            if (index.Chats.Any(chat => chat.Project == WorkspaceIndex.NoProject)) projectRows.Add(ProjectRow(WorkspaceIndex.NoProject, "No project"));
            Append(navigation, ProjectsGroup, "Projects", projectRows);
            var sectionRows = new[] { SectionRow(WorkspaceIndex.Pinned, "Pinned") }
                .Concat(sections.Where(section => section.Key != WorkspaceIndex.Pinned).Select(section => SectionRow(section.Key, section.Value)));
            Append(navigation, SectionsGroup, "Sections", sectionRows);
            projects.SetRows(navigation);
            if (!projects.Focused) projects.SelectKey(currentSection == null ? "project:" + currentProject : "section:" + currentSection);
            var term = search.Text.Trim();
            var rows = new List<WorkspaceRow>();
            var individualProject = term.Length == 0 && currentSection == null && index.Projects.ContainsKey(currentProject);
            var projectCollapsed = individualProject && collapsed.Contains("project:" + currentProject);
            projectHeading.Visible = individualProject;
            heading.Visible = !individualProject;
            if (individualProject)
            {
                var name = ProjectName(currentProject);
                var caption = (projectCollapsed ? "▸  " : "▾  ") + name;
                if (projectHeading.Text != caption) projectHeading.Text = caption;
                projectHeading.AccessibleName = name;
                projectHeading.AccessibleDescription = projectCollapsed ? "Collapsed" : "Expanded";
                SetTip(projectHeading, name);
            }
            if (term.Length != 0)
            {
                heading.Text = "Search results";
                var matchingProjects = availableProjects.Where(project => Matches(organization.ProjectName(project), term)).Select(project =>
                    ProjectRow(project.Key, organization.ProjectName(project), project.Roots.FirstOrDefault())).ToList();
                var matchingSections = sections.Where(section => Matches(section.Value, term) && section.Key != WorkspaceIndex.Pinned).Select(section => SectionRow(section.Key, section.Value)).ToList();
                if (Matches("Pinned", term)) matchingSections.Add(SectionRow(WorkspaceIndex.Pinned, "Pinned"));
                var matches = index.Chats.Where(chat => Matches(organization.ChatName(chat), term)).ToList();
                Append(rows, "search:projects", "Projects", matchingProjects);
                Append(rows, "search:sections", "Sections", matchingSections);
                Append(rows, "search:running", "In progress", matches.Where(chat => chat.Running).Select(chat => ChatRow(chat, sections)));
                Append(rows, "search:chats", "Chats", matches.Where(chat => !chat.Running).Select(chat => ChatRow(chat, sections)));
                if (rows.Count == 0) rows.Add(Message("No results. Try a project name, section name, or chat title."));
            }
            else if (!projectCollapsed)
            {
                heading.Text = currentSection == null ? ProjectName(currentProject) : sections[currentSection];
                var selected = index.Chats.Where(chat => (currentProject == AllProjects || chat.Project == currentProject) &&
                    (currentSection == null || EffectiveSection(chat, sections) == currentSection)).OrderByDescending(chat => chat.Recency).ToList();
                Append(rows, "chats:running", "In progress", selected.Where(chat => chat.Running).Select(chat => ChatRow(chat, sections)));
                var idle = selected.Where(chat => !chat.Running).ToLookup(chat => EffectiveSection(chat, sections));
                Append(rows, "chats:pinned", "Pinned", idle[WorkspaceIndex.Pinned].Select(chat => ChatRow(chat, sections)));
                foreach (var section in sections.Where(section => section.Key != WorkspaceIndex.Pinned))
                    Append(rows, "chats:section:" + section.Key, section.Value, idle[section.Key].Select(chat => ChatRow(chat, sections)));
                Append(rows, "chats:ungrouped", "Chats", idle[WorkspaceIndex.NoSection].Select(chat => ChatRow(chat, sections)));
                if (rows.Count == 0) rows.Add(Message(loaded ? "No chats here yet. Start a local chat in Codex to see it here." : "Loading shared workspace…"));
            }
            SetTip(heading, heading.Text);
            chats.SetRows(rows);
            UpdateFooter();
        }

        private string EffectiveSection(WorkspaceChat chat, Dictionary<string,string> sections)
        {
            var key = organization.ChatSection(chat);
            return sections.ContainsKey(key) ? key : WorkspaceIndex.NoSection;
        }

        private void UpdateFooter()
        {
            footer.Text = feedback ?? loadError ?? (index.Unavailable.Count > 0 ? "Waiting for local chat data from " + String.Join(", ", index.Unavailable) + "…" :
                "Select a chat to open it in Codex.");
            SetTip(footer, footer.Text);
        }

        private void SetTip(Control control, string text)
        {
            if (tips.GetToolTip(control) != (text ?? "")) tips.SetToolTip(control, text);
        }

        private string ProjectName(string key)
        {
            WorkspaceProject project;
            return index.Projects.TryGetValue(key, out project) ? organization.ProjectName(project) : key == AllProjects ? "All projects" : "No project";
        }

        private WorkspaceRow ChatRow(WorkspaceChat chat, Dictionary<string, string> sections)
        {
            string section;
            sections.TryGetValue(EffectiveSection(chat, sections), out section);
            var owner = AccountLabel(chat.ProfileId);
            AccountView account;
            var avatar = chat.Running && chat.ProfileId != viewerId && identities.TryGetValue(chat.ProfileId, out account) && account.Fingerprint == chat.Scope ? account.AvatarPath : null;
            return new WorkspaceRow { Key = "chat:" + chat.Key, Kind = WorkspaceRowKind.Chat, Chat = chat, Title = organization.ChatName(chat),
                Detail = String.Join("  ·  ", new[] { ProjectName(chat.Project), section, chat.Running ? null : owner }.Where(value => value != null)),
                Activity = chat.Running ? "Running in " + owner : null, Avatar = avatar };
        }

        private static WorkspaceRow ProjectRow(string key, string name, string path = null)
        { return new WorkspaceRow { Key = "project:" + key, Project = key, Title = name, Detail = path, Kind = WorkspaceRowKind.Project }; }
        private static WorkspaceRow SectionRow(string key, string name)
        { return new WorkspaceRow { Key = "section:" + key, Section = key, Title = name, Kind = WorkspaceRowKind.Section }; }
        private static WorkspaceRow Message(string name)
        { return new WorkspaceRow { Key = "message", Title = name, Kind = WorkspaceRowKind.Message }; }
        private static bool Matches(string name, string query)
        { return CultureInfo.CurrentCulture.CompareInfo.IndexOf(name, query, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0; }
        private void Append(List<WorkspaceRow> list, string key, string title, IEnumerable<WorkspaceRow> values)
        {
            var rows = values.ToList();
            if (rows.Count == 0) return;
            var hidden = collapsed.Contains(key);
            list.Add(new WorkspaceRow { Key = "heading:" + key, Group = key, Title = title, Kind = WorkspaceRowKind.Heading, Collapsed = hidden });
            if (!hidden) list.AddRange(rows);
        }

        private void ShowMenu(WorkspaceRow row, Point position)
        {
            var menu = new ContextMenuStrip { Renderer = new CodexMenuRenderer(theme), BackColor = theme.Surface, ForeColor = theme.Text };
            if (row.Group == SectionsGroup && canEdit)
                menu.Items.Add("New section…", null, (sender, args) => EditName("New section", "", name =>
                    organizationStore.Apply(o => o.AddedSections.Add("dock:" + Guid.NewGuid().ToString("N"), name))));
            else if (row.Chat != null)
            {
                var chat = row.Chat;
                menu.Items.Add("Open chat", null, (sender, args) => openChat(chat));
                menu.Items.Add("Rename in Dock…", null, (sender, args) => EditName("Rename chat", row.Title, name =>
                    organizationStore.Apply(o => o.ChatNames[chat.Key] = name)));
                var move = new ToolStripMenuItem("Move to section");
                var choices = new[] { new KeyValuePair<string,string>(WorkspaceIndex.NoSection,"No section"), new KeyValuePair<string,string>(WorkspaceIndex.Pinned,"Pinned") }
                    .Concat(organization.Sections(index));
                foreach (var choice in choices)
                {
                    var section = choice;
                    move.DropDownItems.Add(new ToolStripMenuItem(section.Value, null, (sender, args) => Apply(() =>
                        organizationStore.Apply(o => o.ChatSections[chat.Key] = section.Key))) { Checked = organization.ChatSection(chat) == section.Key });
                }
                menu.Items.Add(move);
            }
            else if (row.Project != null && index.Projects.ContainsKey(row.Project))
                menu.Items.Add("Rename in Dock…", null, (sender,args) => EditName("Rename project", row.Title, name => organizationStore.Apply(o => o.ProjectNames[row.Project] = name)));
            else if (row.Section != null && row.Section != WorkspaceIndex.Pinned)
                menu.Items.Add("Rename in Dock…", null, (sender,args) => EditName("Rename section", row.Title, name => organizationStore.Apply(o => o.SectionNames[row.Section] = name)));
            if (menu.Items.Count == 0) { menu.Dispose(); return; }
            menu.Closed += (sender, args) => menu.Dispose();
            menu.Show(position);
        }

        private void EditName(string title, string existing, Func<string, WorkspaceOrganization> save)
        {
            using (var dialog = new Form { Text = title, ClientSize = new Size(420, 108), StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false,
                Font = Font, ForeColor = theme.Text, BackColor = theme.Surface, AutoScaleMode = AutoScaleMode.Dpi, AutoScaleDimensions = new SizeF(96,96) })
            {
                var grid = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), ColumnCount = 1, RowCount = 2 };
                var input = new TextBox { Dock = DockStyle.Fill, AccessibleName = title, MaxLength = 160, Text = existing, BackColor = theme.Surface, ForeColor = theme.Text };
                var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
                var ok = new Button { Text = "Save", DialogResult = DialogResult.OK, AutoSize = true, Enabled = WorkspaceOrganizationStore.ValidName(existing) };
                var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
                input.TextChanged += (sender, args) => ok.Enabled = WorkspaceOrganizationStore.ValidName(input.Text.Trim());
                actions.Controls.Add(ok); actions.Controls.Add(cancel);
                grid.Controls.Add(input, 0, 0); grid.Controls.Add(actions, 0, 1);
                dialog.Controls.Add(grid); dialog.AcceptButton = ok; dialog.CancelButton = cancel;
                dialog.Shown += (sender, args) => { input.Focus(); input.SelectAll(); };
                if (dialog.ShowDialog(FindForm()) == DialogResult.OK) Apply(() => save(input.Text.Trim()));
            }
        }

        private void Apply(Func<WorkspaceOrganization> save)
        {
            try { organization = save(); feedback = null; Render(); }
            catch (Exception) { SetFeedback("Dock couldn't save this workspace change. Try again."); }
        }

        protected override void Dispose(bool disposing)
        { if (disposing) tips.Dispose(); base.Dispose(disposing); }
    }
}
