using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using CodexDock;

internal static class SharedWorkspaceTests
{
    private static int checks;
    private static void Assert(bool value, string message) { if (!value) throw new Exception(message); checks++; }

    internal static int Run(string root)
    {
        checks = 0;
        var home = Path.Combine(root, "workspace-fixture");
        Directory.CreateDirectory(home);
        var scope = new WorkspaceScope { User = "fixture-user", Account = "fixture-workspace" };
        var first = Guid.NewGuid().ToString("D");
        var old = Guid.NewGuid().ToString("D");
        var foreign = Guid.NewGuid().ToString("D");
        var archived = Guid.NewGuid().ToString("D");
        var desktop = Guid.NewGuid().ToString("D");
        var database = Path.Combine(home, "state_5.sqlite");
        Seed(database, "CREATE TABLE threads(id TEXT, name TEXT, title TEXT, project_id TEXT, thread_section_id TEXT, is_pinned INT," +
            " recency_at_ms INT,updated_at_ms INT,cwd TEXT,archived INT,attached_thread_parent_id TEXT,source TEXT,creator_user_id TEXT,creator_account_id TEXT);" +
            "CREATE TABLE projects(id TEXT,name TEXT,position INT); CREATE TABLE project_roots(project_id TEXT,path TEXT,position INT);" +
            "CREATE TABLE thread_sections(id TEXT,name TEXT); INSERT INTO projects VALUES('p','Codex Dock',0);" +
            "INSERT INTO project_roots VALUES('p','C:\\Source\\Dock',0); INSERT INTO thread_sections VALUES('s','Release prep');" +
            "INSERT INTO threads VALUES('" + first + "','Fix background reopen','seed','p','s',0,200,200,'C:\\Source\\Dock',0,NULL,'vscode','fixture-user','fixture-workspace');" +
            "INSERT INTO threads VALUES('" + old + "',NULL,'Previous session',NULL,NULL,0,100,100,'C:\\Source\\Dock\\src',0,NULL,'cli',NULL,NULL);" +
            "INSERT INTO threads VALUES('" + foreign + "','Different workspace','seed','p','s',0,200,200,'C:\\Source\\Dock',0,NULL,'vscode','fixture-user','other-workspace');" +
            "INSERT INTO threads VALUES('" + archived + "','Archived','seed','p','s',0,200,200,'C:\\Source\\Dock',1,NULL,'vscode','fixture-user','fixture-workspace');" +
            "INSERT INTO threads VALUES('" + desktop + "','Legacy project chat','seed',NULL,NULL,0,100,100,'C:\\Worktree',0,NULL,'vscode','fixture-user','fixture-workspace');");
        File.WriteAllText(Path.Combine(home, ".codex-global-state.json"), "{\"local-projects\":{\"old-p\":{\"name\":\"Codex Dock\",\"rootPaths\":[\"c:/source/dock\"]}}," +
            "\"thread-project-assignments\":{\"" + desktop + "\":{\"projectId\":\"old-p\",\"projectKind\":\"local\"}}}");
        using (var process = System.Diagnostics.Process.GetCurrentProcess())
        {
            var backend = new WorkspaceBackend { Pid = process.Id, Birth = process.StartTime.ToUniversalTime().Ticks };
            var start = backend.StartedAtSeconds;
            var history = Path.Combine(home, "thread_history_1.sqlite");
            Seed(history, "CREATE TABLE thread_turns(thread_id TEXT,status TEXT,completed_at INT,started_at INT,rollout_ordinal INT);" +
                "INSERT INTO thread_turns VALUES('" + first + "','inProgress',NULL," + start + ",1);" +
                "INSERT INTO thread_turns VALUES('" + old + "','inProgress',NULL," + (start - 10) + ",1);" +
                "INSERT INTO thread_turns VALUES('" + desktop + "','inProgress',NULL," + start + ",1);" +
                "INSERT INTO thread_turns VALUES('" + desktop + "','completed'," + start + "," + start + ",2);");
            var snapshot = WorkspaceIndex.ReadLocal("secondary", scope, home, home, backend);
            Assert(snapshot.Projects.Count == 1 && snapshot.Chats.All(chat => chat.Project == snapshot.Projects.Keys.Single()), "Merge equivalent local projects and honor legacy Desktop thread assignments.");
            Assert(snapshot.Chats.Count == 3 && snapshot.Chats.All(chat => chat.Id != foreign && chat.Id != archived), "Shared catalog excludes out-of-account and archived history.");
            Assert(snapshot.Chats.Count(chat => chat.Running) == 1 && snapshot.Chats.Single(chat => chat.Running).Id == first, "Only a current backend's newest unfinished turn earns a running badge.");
            Assert(WorkspaceIndex.ReadLocal("secondary", scope, home, home, null).Chats.All(chat => !chat.Running), "Stopped profiles have no running rows.");
            var names = new WorkspaceOrganizationStore(home);
            names.Apply(value => { value.AddedSections["dock:release"] = "Release shortlist"; value.ChatSections[snapshot.Chats[0].Key] = "dock:release"; });
            Assert(new WorkspaceOrganizationStore(home).Read().ChatSection(snapshot.Chats[0]) == "dock:release", "Dock edits persist in one workspace catalog.");
            CheckView(home, snapshot, names.Read());
            CheckHoverPaint();
            Seed(history, "UPDATE thread_turns SET status='completed',completed_at=" + start + " WHERE thread_id='" + first + "';");
            Assert(WorkspaceIndex.ReadLocal("secondary", scope, home, home, backend).Chats.All(chat => !chat.Running), "Completion clears the badge even while the owning backend remains alive.");
        }
        return checks;
    }

    private static void CheckView(string home, WorkspaceSnapshot index, WorkspaceOrganization names)
    {
        using (var form = new Form { ClientSize = new Size(760, 420) })
        using (var panel = new WorkspacePanel(home, chat => { }))
        {
            form.Controls.Add(panel);
            var handle = form.Handle;
            var owner = new Profile { Id = "secondary", Name = "Secondary Profile" };
            var viewer = new Profile { Id = "default", Name = "Default Profile" };
            var avatar = Path.Combine(home, "fixture-avatar.png");
            using (var photo = new Bitmap(22, 22)) { photo.SetPixel(0, 0, Color.Blue); photo.Save(avatar); }
            var profiles = new List<Profile> { viewer, owner };
            var ownerIdentity = new AccountView { SignedIn = true, DisplayName = "Shared Name",
                Email = "owner@example.test", AvatarPath = avatar, Fingerprint = index.Chats[0].Scope };
            var accounts = new Dictionary<string, AccountView> {
                { viewer.Id, new AccountView { SignedIn = true, DisplayName = "Shared Name", Email = "viewer@example.test" } },
                { owner.Id, ownerIdentity }
            };
            panel.SetAccounts(profiles, accounts);
            panel.ViewAs(viewer.Id);
            panel.SetCatalog(index, names, true);
            form.PerformLayout();
            panel.PerformLayout();
            var list = Controls(panel).OfType<WorkspaceList>().Single(control => control.AccessibleName == "Shared chats");
            var text = Controls(panel).OfType<TextBox>().Single();
            var rows = list.Items.Cast<WorkspaceRow>().ToList();
            Assert(rows[0].Title == "In progress" && rows[1].Activity == "Running in owner@example.test" && rows[1].Avatar == avatar,
                "The other profile sees the active chat with the owner's email and avatar.");
            Assert(rows.Where(row => row.Chat != null && !row.Chat.Running).All(row => row.Detail.EndsWith("owner@example.test", StringComparison.Ordinal)),
                "Idle chats show the owning account's email.");
            var picker = Controls(panel).OfType<ComboBox>().Single();
            Assert(picker.Items.Cast<string>().SequenceEqual(new[] { "View as viewer@example.test", "View as owner@example.test" }),
                "Emails distinguish profiles with the same display name.");
            ownerIdentity.Email = null;
            panel.SetAccounts(profiles, accounts);
            Assert((string)picker.Items[1] == "View as Secondary Profile" &&
                list.Items.Cast<WorkspaceRow>().Single(row => row.Activity != null).Activity == "Running in Secondary Profile",
                "A missing email falls back to the local profile label.");
            ownerIdentity.Email = "owner@example.test";
            panel.SetAccounts(profiles, accounts);
            text.Text = "release";
            rows = list.Items.Cast<WorkspaceRow>().ToList();
            Assert(rows.Any(row => row.Title == "Release prep") && rows.Any(row => row.Title == "Release shortlist"), "Search includes native and Dock sections.");
            text.Text = "dock";
            Assert(list.Items.Cast<WorkspaceRow>().Any(row => row.Kind == WorkspaceRowKind.Project && row.Title == "Codex Dock"), "Search includes projects.");
            text.Text = "background";
            rows = list.Items.Cast<WorkspaceRow>().ToList();
            Assert(rows.Count == 2 && rows[1].Title == "Fix background reopen" && rows[1].Activity != null, "Chat search retains activity with a scoped result.");
            panel.ViewAs(owner.Id);
            Assert(list.Items.Cast<WorkspaceRow>().Single(row => row.Chat != null).Avatar == null, "An account viewing its own run doesn't see its avatar overlay.");
            Assert(!Controls(panel).OfType<CodexButton>().Any(button => button.Text == "New section"), "The workspace header has no New section button.");
            text.Clear();
            var sidebar = Controls(panel).OfType<WorkspaceList>().Single(control => control.AccessibleName == "Shared projects and sections");
            var split = Controls(panel).OfType<SplitContainer>().Single();
            Assert(split.SplitterDistance == 248, "The sidebar opens approximately 35% wider than its previous 184-pixel width.");
            var originalSidebarWidth = sidebar.Width;
            var originalContentWidth = list.Width;
            split.SplitterDistance += 36;
            split.PerformLayout();
            Assert(!split.IsSplitterFixed && sidebar.Width > originalSidebarWidth && list.Width < originalContentWidth && list.Width >= split.Panel2MinSize,
                "Moving the divider expands the sidebar without squeezing the chat pane below its minimum width.");
            form.ClientSize = new Size(540, 360);
            form.PerformLayout();
            panel.PerformLayout();
            var search = panel.PointToClient(text.PointToScreen(Point.Empty));
            var chatBounds = panel.PointToClient(list.PointToScreen(Point.Empty));
            Assert(search.Y + text.Height < chatBounds.Y && split.Panel2.Width >= split.Panel2MinSize,
                "At minimum width the divider yields to the chat pane and the search stays above it.");
            ClickRow(sidebar, "Projects");
            Assert(!sidebar.Items.Cast<WorkspaceRow>().Any(row => row.Project != null), "Clicking the Projects header collapses its projects.");
            ClickRow(sidebar, "Projects");
            Assert(sidebar.Items.Cast<WorkspaceRow>().Any(row => row.Project != null), "Clicking Projects again restores the projects.");
            ClickRow(sidebar, "Sections");
            Assert(!sidebar.Items.Cast<WorkspaceRow>().Any(row => row.Section != null), "Clicking the Sections header collapses its sections.");
            ClickRow(sidebar, "Sections");
            Assert(sidebar.Items.Cast<WorkspaceRow>().Any(row => row.Section != null), "Clicking Sections again restores the sections.");
            ClickRow(list, "In progress");
            panel.SetCatalog(index, names, true);
            Assert(!list.Items.Cast<WorkspaceRow>().Any(row => row.Activity != null), "A catalog refresh preserves a collapsed In progress group.");
            ClickRow(list, "In progress");
            Assert(list.Items.Cast<WorkspaceRow>().Any(row => row.Activity != null), "Reopening In progress reveals the running chat.");
            ClickRow(sidebar, "Codex Dock");
            var projectHeading = Controls(panel).OfType<Button>().Single(button => button.AccessibleName == "Codex Dock");
            typeof(Control).GetMethod("OnClick", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(projectHeading, new object[] { EventArgs.Empty });
            Assert(list.Items.Count == 0 && projectHeading.AccessibleDescription == "Collapsed", "Clicking the selected project heading collapses its chats.");
            typeof(Control).GetMethod("OnClick", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(projectHeading, new object[] { EventArgs.Empty });
            Assert(list.Items.Cast<WorkspaceRow>().Any(row => row.Activity != null), "Clicking the project heading again restores its chats.");
        }
    }

    private static void ClickRow(WorkspaceList list, string title)
    {
        var index = list.Items.Cast<WorkspaceRow>().Select((row, i) => new { row, i }).Single(value => value.row.Title == title).i;
        var bounds = list.GetItemRectangle(index);
        var click = new MouseEventArgs(MouseButtons.Left, 1, bounds.Left + 5, bounds.Top + bounds.Height / 2, 0);
        typeof(WorkspaceList).GetMethod("OnMouseClick", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(list, new object[] { click });
    }

    private static void CheckHoverPaint()
    {
        using (var host = new Form { ClientSize = new Size(420, 230), StartPosition = FormStartPosition.Manual,
            Location = new Point(-16000, -16000), ShowInTaskbar = false })
        using (var list = new WorkspaceList("Hover fixture"))
        {
            host.Controls.Add(list);
            host.Show();
            var handle = list.Handle;
            list.SetRows(Enumerable.Range(0, 4).Select(i => new WorkspaceRow
                { Key = "project:" + i, Title = "Project " + i, Kind = WorkspaceRowKind.Project }).ToList());
            var move = typeof(WorkspaceList).GetMethod("OnMouseMove", BindingFlags.NonPublic | BindingFlags.Instance);
            var first = list.GetItemRectangle(0);
            var second = list.GetItemRectangle(1);
            ValidateRect(handle, IntPtr.Zero);
            move.Invoke(list, new object[] { new MouseEventArgs(MouseButtons.None, 0, 20, first.Top + 8, 0) });
            NativePaintRect dirty;
            var found = GetUpdateRect(handle, out dirty, false);
            Assert(found && dirty.Top == first.Top && dirty.Bottom == first.Bottom,
                "Pointer entry invalidates only the hovered row. Found=" + found + " update=" + dirty.Top + ":" + dirty.Bottom + " row=" + first + " client=" + list.ClientRectangle + " hits=" + list.IndexFromPoint(20, first.Top + 8));
            ValidateRect(handle, IntPtr.Zero);
            move.Invoke(list, new object[] { new MouseEventArgs(MouseButtons.None, 0, 21, first.Top + 9, 0) });
            Assert(!GetUpdateRect(handle, out dirty, false), "Pointer movement within a row does not repaint the list.");
            move.Invoke(list, new object[] { new MouseEventArgs(MouseButtons.None, 0, 20, second.Top + 8, 0) });
            Assert(GetUpdateRect(handle, out dirty, false) && dirty.Top == first.Top && dirty.Bottom == second.Bottom,
                "Crossing rows invalidates only the old and new hover regions.");

            list.SetRows(new[] { new WorkspaceRow { Key = "chat:fixture", Title = "Fixture chat", Kind = WorkspaceRowKind.Chat } });
            var last = list.GetItemRectangle(0);
            var blank = new Point(last.Left + 20, last.Bottom + 8);
            Assert(list.ClientRectangle.Contains(blank), "The fixture includes blank space below the last row.");
            move.Invoke(list, new object[] { new MouseEventArgs(MouseButtons.None, 0, last.Left + 20, last.Top + 8, 0) });
            move.Invoke(list, new object[] { new MouseEventArgs(MouseButtons.None, 0, blank.X, blank.Y, 0) });
            Assert(list.Cursor == Cursors.Default, "Blank space below the last row does not hover a row.");
            var activations = 0;
            var menus = 0;
            list.ActivateRow += row => activations++;
            list.OpenRowMenu += (row, position) => menus++;
            var click = typeof(WorkspaceList).GetMethod("OnMouseClick", BindingFlags.NonPublic | BindingFlags.Instance);
            click.Invoke(list, new object[] { new MouseEventArgs(MouseButtons.Left, 1, blank.X, blank.Y, 0) });
            click.Invoke(list, new object[] { new MouseEventArgs(MouseButtons.Right, 1, blank.X, blank.Y, 0) });
            Assert(activations == 0 && menus == 0, "Blank space cannot activate the last row or open its menu.");
            var coordinates = new IntPtr((blank.Y << 16) | blank.X);
            SendMessage(handle, 0x0201, new IntPtr(1), coordinates); // WM_LBUTTONDOWN
            SendMessage(handle, 0x0202, IntPtr.Zero, coordinates); // WM_LBUTTONUP
            Assert(list.SelectedIndex == -1, "The native list leaves chat selection unchanged on a blank click.");
            ClickRow(list, "Fixture chat");
            Assert(activations == 1, "Clicking within the last row still activates it.");
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePaintRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool ValidateRect(IntPtr window, IntPtr bounds);
    [DllImport("user32.dll")] private static extern bool GetUpdateRect(IntPtr window, out NativePaintRect bounds, bool erase);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr keys, IntPtr coordinates);

    private static IEnumerable<Control> Controls(Control parent)
    { foreach (Control child in parent.Controls) { yield return child; foreach (var nested in Controls(child)) yield return nested; } }

    private static void Seed(string path, string sql)
    {
        IntPtr db;
        if (sqlite3_open_v2(Encoding.UTF8.GetBytes(path + '\0'), out db, 6, IntPtr.Zero) != 0) throw new IOException("Fixture SQLite open failed.");
        try { if (sqlite3_exec(db, Encoding.UTF8.GetBytes(sql + '\0'), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero) != 0) throw new IOException("Fixture SQLite data failed."); }
        finally { sqlite3_close(db); }
    }
    [DllImport("winsqlite3.dll", CallingConvention=CallingConvention.Cdecl)] private static extern int sqlite3_open_v2(byte[] path, out IntPtr db, int flags, IntPtr vfs);
    [DllImport("winsqlite3.dll", CallingConvention=CallingConvention.Cdecl)] private static extern int sqlite3_exec(IntPtr db, byte[] sql, IntPtr callback, IntPtr data, IntPtr error);
    [DllImport("winsqlite3.dll", CallingConvention=CallingConvention.Cdecl)] private static extern int sqlite3_close(IntPtr db);
}
