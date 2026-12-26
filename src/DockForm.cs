using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace CodexDock
{
    internal sealed class DockForm : Form
    {
        private readonly ProfileStore store;
        private readonly CheckoutProtection protection;
        private readonly CodexButton checkouts=new CodexButton();
        private CheckoutForm checkoutWindow;
        private readonly FlowLayoutPanel rows = new FlowLayoutPanel();
        private readonly Label summary = new Label();
        private readonly Label feedback = new Label();
        private readonly CodexButton add = new CodexButton();
        private readonly NotifyIcon tray = new NotifyIcon();
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        private readonly Dictionary<string, AccountRow> controls = new Dictionary<string, AccountRow>();
        private readonly Dictionary<string, string> icons = new Dictionary<string, string>();
        private readonly Dictionary<long, string> branded = new Dictionary<long, string>();
        private readonly Dictionary<string, AccountView> accounts = new Dictionary<string, AccountView>();
        private readonly AccountIdentity identity;
        private CodexTheme theme;
        private readonly Label headingTitle = new Label();
        private readonly Label headingSubtitle = new Label();
        private readonly Label sectionTitle = new Label();
        private readonly RoundedSurface backgroundNote = new RoundedSurface();
        private readonly Label backgroundTitle = new Label();
        private readonly Label backgroundText = new Label();
        private DateTime nextThemeCheck;
        private DateTime nextProcessScan;
        private DateTime nextAccountScan;
        private readonly RuntimeMonitor monitor;
        private readonly WorkspacePanel workspace;
        private readonly TableLayoutPanel accountsPage;
        private readonly CodexButton accountsTab = new CodexButton { Text = "Accounts", Width = 98, Height = 33 };
        private readonly CodexButton workspaceTab = new CodexButton { Text = "Shared workspace", Width = 156, Height = 33 };
        private bool showingWorkspace;
        private bool refreshingWorkspace;
        private bool workspaceOrganizationLoaded;
        private DateTime nextWorkspaceScan;
        private List<DesktopInstance> instances = new List<DesktopInstance>();
        private bool refreshing;
        private bool refreshingAccounts;
        private bool exiting;
        private bool busy;
        private bool checkingUpdates;
        private DateTime nextCompatibility;
        private DateTime nextRelease;
        private string compatibility;
        private string releaseStatus;
        private string AutoCheckFile { get { return Path.Combine(store.Root,"check-updates.enabled"); } }
        private bool autoCheck;
        private bool newRelease;
        private string openingProfile;
        private string quittingProfile;
        private readonly string baseIcon;
        private readonly Icon windowIcon;
        private readonly Icon trayIcon;
        private static readonly Color[] Colors = { Color.FromArgb(39,93,173), Color.FromArgb(8,127,140), Color.FromArgb(121,81,168) };

        public DockForm(ProfileStore store,CheckoutProtection protection=null)
        {
            this.store = store;this.protection=protection;
            monitor=new RuntimeMonitor();
            identity = new AccountIdentity(store.Root); theme = CodexTheme.Read();
            var installed = DesktopRuntime.Inventory().FirstOrDefault();
            if (installed != null) baseIcon = Path.Combine(Path.GetDirectoryName(installed.Exe),"resources","chatgpt-app-dark.ico");
            SuspendLayout();
            Text = "Codex Dock"; Font = new Font("Segoe UI", 10);
            BackColor = theme.Surface; ForeColor = theme.Text;
            AutoScaleDimensions = new SizeF(96,96); AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(720, 306 + store.Read().Count*102);
            MinimumSize = new Size(560,450); StartPosition = FormStartPosition.CenterScreen;
            WindowState = FormWindowState.Maximized;
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(24), ColumnCount = 1, RowCount = 5 };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
            var heading = new Panel { Dock = DockStyle.Fill };
            headingTitle.Text = "Codex Dock"; headingTitle.Font = new Font("Segoe UI Semibold",20); headingTitle.AutoSize = true; headingTitle.Location = new Point(0,0);
            headingSubtitle.Text = protection!=null && protection.StartupError!=null ? "Window controls available · checkout protection unavailable." : "Choose an account to open its window."; headingSubtitle.AutoSize = true; headingSubtitle.Location = new Point(1,42);
            add.Name = "AddAccount"; add.Text = "Add account"; add.AccessibleName="Add account"; add.Primary = true; add.Size = new Size(126,36); add.Anchor = AnchorStyles.Right|AnchorStyles.Top; add.Location = new Point(heading.Width-126,4);
            checkouts.Text="Checkouts";checkouts.AccessibleName="Manage checkout ownership";checkouts.Size=new Size(108,36);checkouts.Top=4;checkouts.Enabled=protection!=null;
            checkouts.Click+=(s,e)=>OpenCheckouts();
            add.Click += (s,e) => AddProfile(); heading.Controls.AddRange(new Control[]{headingTitle,headingSubtitle,add});
            if(protection!=null) heading.Controls.Add(checkouts);
            heading.Resize += (s,e) => {add.Left=heading.ClientSize.Width-add.Width;checkouts.Left=add.Left-checkouts.Width-8;};
            layout.Controls.Add(heading);
            var section = new Panel {Dock=DockStyle.Fill};
            sectionTitle.Text = "Accounts"; sectionTitle.Font = new Font("Segoe UI Semibold",11); sectionTitle.AutoSize = true; sectionTitle.Location = new Point(1,2);
            summary.AutoSize = true; summary.Anchor = AnchorStyles.Top|AnchorStyles.Right; summary.Top = 3;
            section.Resize += (s,e) => summary.Left=section.ClientSize.Width-summary.Width-2;
            summary.SizeChanged += (s,e) => summary.Left=section.ClientSize.Width-summary.Width-2;
            section.Controls.AddRange(new Control[]{sectionTitle,summary}); layout.Controls.Add(section);
            rows.Name = "AccountRows";
            rows.Dock = DockStyle.Fill; rows.FlowDirection = FlowDirection.TopDown; rows.WrapContents = false; rows.AutoScroll = true;
            layout.Controls.Add(rows);
            feedback.Dock = DockStyle.Fill; feedback.AutoEllipsis=true; feedback.Font = new Font("Segoe UI",9); layout.Controls.Add(feedback);
            if(protection!=null && protection.StartupError!=null) feedback.Text="Use separate folders. Enabled Dock hooks block new work until protection is available.";
            backgroundNote.Dock=DockStyle.Fill; backgroundNote.Margin=new Padding(0);
            backgroundTitle.Text="Work continues when you close a window"; backgroundTitle.Font=new Font("Segoe UI Semibold",9); backgroundTitle.AutoSize=true; backgroundTitle.Location=new Point(12,9);
            backgroundText.Text="Use Quit account in the tray to stop its work."; backgroundText.AutoSize=true; backgroundText.Font=new Font("Segoe UI",9); backgroundText.Location=new Point(12,32);
            backgroundNote.Controls.AddRange(new Control[]{backgroundTitle,backgroundText}); layout.Controls.Add(backgroundNote);
            accountsPage = layout;
            workspace = new WorkspacePanel(store.Root, OpenWorkspaceChat) { Visible = false };
            var tabs = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18, 8, 0, 0), Margin = new Padding(0), WrapContents = false };
            accountsTab.Margin = new Padding(0, 0, 6, 0);
            workspaceTab.Margin = new Padding(0);
            accountsTab.Borderless = workspaceTab.Borderless = true;
            accountsTab.AccessibleName = "Accounts tab";
            workspaceTab.AccessibleName = "Shared workspace tab";
            accountsTab.Click += (sender, args) => ShowWorkspace(false);
            workspaceTab.Click += (sender, args) => ShowWorkspace(true);
            tabs.Controls.Add(accountsTab);
            tabs.Controls.Add(workspaceTab);
            var frame = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new Padding(0) };
            frame.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            frame.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var pages = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0) };
            pages.Controls.Add(accountsPage);
            pages.Controls.Add(workspace);
            frame.Controls.Add(tabs, 0, 0);
            frame.Controls.Add(pages, 0, 1);
            Controls.Add(frame);
            rows.Resize += (s,e) => SizeRows();
            DpiChanged += (s,e) => SizeRows();
            windowIcon = LoadDockIcon(SystemInformation.IconSize);
            trayIcon = LoadDockIcon(SystemInformation.SmallIconSize);
            Icon = windowIcon; tray.Icon = trayIcon; tray.Text = "Codex Dock"; tray.Visible = true;
            tray.DoubleClick += (s,e) => Reveal();
            FormClosing += (s,e) => { if (!exiting && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); } };
            autoCheck = File.Exists(AutoCheckFile);
            timer.Interval = 500;
            timer.Tick += (s,e) =>
            {
                if (Visible && !checkingUpdates && (DateTime.UtcNow >= nextCompatibility ||
                    (autoCheck && DateTime.UtcNow >= nextRelease))) CheckUpdates(false);
                if(monitor.ConsumeDirty() || DateTime.UtcNow>=nextProcessScan) RefreshInventory();
                if(DateTime.UtcNow>=nextAccountScan) RefreshAccounts();
                if(showingWorkspace && Visible && DateTime.UtcNow>=nextWorkspaceScan) RefreshWorkspace();
            };
            timer.Start();
            ShowWorkspace(false); ApplyTheme(); BuildRows(); Shown += (s,e)=>{RefreshInventory();RefreshAccounts();};
            ResumeLayout(true);
        }

        private static Icon LoadDockIcon(Size size)
        {
            using (var stream = typeof(DockForm).Assembly.GetManifestResourceStream("CodexDock.Icon"))
                return stream == null ? new Icon(SystemIcons.Application, size) : new Icon(stream, size);
        }

        private void ApplyTheme()
        {
            BackColor=theme.Surface; ForeColor=theme.Text;
            accountsTab.Theme = workspaceTab.Theme = theme;
            accountsTab.Invalidate(); workspaceTab.Invalidate();
            workspace.SetTheme(theme);
            headingTitle.ForeColor=theme.Text; headingSubtitle.ForeColor=theme.Secondary; sectionTitle.ForeColor=theme.Text; summary.ForeColor=theme.Secondary; feedback.ForeColor=theme.Secondary;
            add.Theme=theme; add.Invalidate();checkouts.Theme=theme;checkouts.Invalidate(); backgroundNote.Theme=theme; backgroundNote.Fill=theme.Subtle;
            backgroundNote.BackColor=theme.Subtle;
            backgroundTitle.ForeColor=theme.Text; backgroundTitle.BackColor=theme.Subtle; backgroundText.ForeColor=theme.Secondary; backgroundText.BackColor=theme.Subtle;
            backgroundNote.Invalidate(); theme.ApplyFrame(this);
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); if(theme!=null) theme.ApplyFrame(this); }

        protected override bool ProcessCmdKey(ref Message message, Keys keys)
        {
            if (keys == (Keys.Control | Keys.F))
            {
                ShowWorkspace(true);
                workspace.FocusSearch();
                return true;
            }
            return base.ProcessCmdKey(ref message, keys);
        }

        private void ShowWorkspace(bool show)
        {
            showingWorkspace = show;
            accountsPage.Visible = !show;
            workspace.Visible = show;
            if (show) workspace.BringToFront();
            else accountsPage.BringToFront();
            accountsTab.Primary = !show;
            workspaceTab.Primary = show;
            accountsTab.AccessibleDescription = show ? null : "Selected";
            workspaceTab.AccessibleDescription = show ? "Selected" : null;
            accountsTab.Invalidate(); workspaceTab.Invalidate();
            if (show) RefreshWorkspace();
        }

        private void RefreshWorkspace()
        {
            if (refreshingWorkspace || IsDisposed) return;
            refreshingWorkspace = true;
            var inventory = instances.ToList();
            var loadOrganization = !workspaceOrganizationLoaded;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                var catalog = new WorkspaceSnapshot();
                WorkspaceOrganization names = null;
                string errorMessage = null;
                try
                {
                    var profileList = store.Read();
                    Dictionary<int,WorkspaceBackend> backends;
                    try { backends = WorkspaceBackend.Find(inventory); }
                    catch (Exception) { backends = new Dictionary<int,WorkspaceBackend>(); }
                    foreach (var profile in profileList)
                    {
                        var matches = inventory.Where(instance => DesktopRuntime.Matches(profile, instance)).ToList();
                        WorkspaceBackend backend = null;
                        if (matches.Count == 1) backends.TryGetValue(matches[0].Pid, out backend);
                        try { catalog.Merge(WorkspaceIndex.Read(profile, backend)); }
                        catch (Exception) { catalog.Unavailable.Add(profile.Name); }
                    }
                    if (loadOrganization) names = workspace.ReadOrganization();
                }
                catch (Exception) { errorMessage = "Dock couldn't load the shared workspace. Retrying…"; }
                Post(() =>
                {
                    refreshingWorkspace = false;
                    nextWorkspaceScan = DateTime.UtcNow.AddSeconds(1.5);
                    if (names != null) workspaceOrganizationLoaded = true;
                    workspace.SetCatalog(catalog, names, workspaceOrganizationLoaded);
                    workspace.SetLoadError(errorMessage);
                });
            });
        }

        private void OpenWorkspaceChat(WorkspaceChat chat)
        {
            if (busy) { workspace.SetFeedback("An account is opening or quitting. Try again shortly."); return; }
            Profile profile;
            try { profile = store.Read().SingleOrDefault(item => item.Id == chat.ProfileId); }
            catch (Exception error) { workspace.SetFeedback(error.Message); return; }
            if (profile == null) { workspace.SetFeedback("This account is no longer registered in Dock."); return; }
            busy = true;
            openingProfile = profile.Id;
            add.Enabled = false;
            workspace.SetFeedback("Opening chat in " + AccountName(profile) + "…");
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string message = null;
                try { DesktopRuntime.OpenThread(profile, chat); }
                catch (Exception error) { message = error.Message; }
                Post(() =>
                {
                    busy = false;
                    openingProfile = null;
                    add.Enabled = store.Read().Count < ProfileLimits.Maximum;
                    workspace.SetFeedback(message);
                    UpdateStates();
                    RefreshInventory();
                });
            });
        }

        private void Reveal() { WindowState = FormWindowState.Maximized; Show(); Activate(); }
        private void OpenCheckouts()
        {
            if(protection==null) return;
            if(checkoutWindow!=null && !checkoutWindow.IsDisposed) {checkoutWindow.Show();checkoutWindow.Activate();return;}
            checkoutWindow=new CheckoutForm(protection,store,AccountName,theme);checkoutWindow.Show(this);checkoutWindow.Activate();
        }

        private void BuildRows()
        {
            rows.SuspendLayout();
            foreach (var item in controls.Values) item.Dispose(); controls.Clear(); rows.Controls.Clear(); icons.Clear(); branded.Clear();
            var profiles = store.Read();
            for (var i = 0; i < profiles.Count; i++)
            {
                var profile = profiles[i];
                AccountView account; if(!accounts.TryGetValue(profile.Id,out account)) account=new AccountView {DisplayName=profile.Name,Detail="Loading account…"};
                var name=String.IsNullOrWhiteSpace(account.DisplayName) ? profile.Name : account.DisplayName;
                var icon = TaskbarIdentity.CreateIcon(Path.Combine(store.Root,"icons"),profile.Id,name,account.AvatarPath,Colors[i % Colors.Length],baseIcon);
                icons[profile.Id] = icon;
                var row = new AccountRow(profile,account,theme,() => Open(profile),() => {identity.Invalidate(profile.Id); RefreshAccounts();},() => Quit(profile));
                controls.Add(profile.Id,row); rows.Controls.Add(row);
            }
            SizeRows(); rows.ResumeLayout(true);
            workspace.SetAccounts(profiles, accounts);
            add.Enabled = profiles.Count < ProfileLimits.Maximum && !busy;
            summary.Text=profiles.Count+" of "+ProfileLimits.Maximum+" accounts";
            UpdateStates();
            RebuildTray(profiles);
        }

        private void SizeRows()
        {
            // ClientSize already excludes the native vertical scrollbar.
            var width=Math.Max(1,rows.ClientSize.Width-2);
            foreach(var row in controls.Values) row.SetRowWidth(width);
        }

        private void RebuildTray(List<Profile> profiles)
        {
            var menu = new ContextMenuStrip(); menu.Items.Add("Open Codex Dock",null,(s,e)=>Reveal()); menu.Items.Add(new ToolStripSeparator());
            if(protection!=null) menu.Items.Insert(1,new ToolStripMenuItem("Checkout ownership",null,(s,e)=>OpenCheckouts()));
            foreach (var p in profiles)
            {
                var profile = p; AccountView account; accounts.TryGetValue(profile.Id,out account);
                var item = new ToolStripMenuItem(account!=null && account.SignedIn ? account.DisplayName+" ("+account.Email+")" : profile.Name);
                item.DropDownItems.Add("Open window",null,(s,e)=>Open(profile));
                item.DropDownItems.Add("Quit account",null,(s,e)=>Quit(profile)); menu.Items.Add(item);
            }
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Dock " + DockUpdate.Current + " · " + (compatibility ?? "Checking Codex…")).Enabled=false;
            menu.Items.Add(newRelease ? releaseStatus + " · Open release" : "Check for updates…",null,(s,e)=>{
                if (newRelease) ShowRelease();
                else CheckUpdates(true);
            });
            var automatic = new ToolStripMenuItem("Check GitHub daily") { Checked=autoCheck };
            automatic.Click += (s,e) => {
                try
                {
                    if (autoCheck) File.Delete(AutoCheckFile);
                    else File.WriteAllText(AutoCheckFile,"enabled");
                    automatic.Checked = autoCheck = !autoCheck;
                    if (autoCheck) nextRelease = DateTime.MinValue;
                }
                catch (Exception) { MessageBox.Show("Could not save your update preference.", "Codex Dock"); }
            };
            menu.Items.Add(automatic);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit Dock (keep account windows running)",null,(s,e)=> { exiting = true; Close(); });
            var old = tray.ContextMenuStrip; tray.ContextMenuStrip = menu; if (old != null) old.Dispose();
            menu.Renderer=new CodexMenuRenderer(theme); menu.BackColor=theme.Surface; menu.ForeColor=theme.Text;
        }

        private void ShowRelease()
        {
            try { Process.Start(new ProcessStartInfo(DockUpdate.Repository+"/releases/latest") { UseShellExecute=true }); }
            catch (Exception) { MessageBox.Show("Visit "+DockUpdate.Repository+"/releases/latest", "Codex Dock"); }
        }

        private void CheckUpdates(bool manual)
        {
            if (checkingUpdates)
            {
                if (manual) MessageBox.Show("A check is already running. Please retry shortly.", "Codex Dock");
                return;
            }
            checkingUpdates = true;
            var online = manual || (autoCheck && DateTime.UtcNow >= nextRelease);
            var prior = instances.Where(i=>!i.IsDefault).Select(i=>i.Exe).ToArray();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string status, advice;
                try
                {
                    var path = DesktopRuntime.CheckInstalledLauncher();
                    bool stale = prior.Any(old=>!String.Equals(old,path,StringComparison.OrdinalIgnoreCase));
                    status = stale ? "Older Codex still running" : "Codex compatible";
                    advice = stale ? "Finish active tasks before quitting and reopening the older profile." : "";
                }
                catch (Exception)
                {
                    status = "Codex compatibility unconfirmed";
                    advice = "Keep running profiles open. Check the supported versions before restarting.";
                }
                DockUpdate update = null;
                string result = null;
                if (online)
                {
                    try
                    {
                        update = DockUpdate.Check();
                        result = update == null ? "Dock is up to date." : "Dock "+update.Version+" available";
                    }
                    catch (Exception) { result = "Could not check GitHub for updates."; }
                }
                Post(() => {
                    checkingUpdates = false;
                    nextCompatibility = DateTime.UtcNow.AddMinutes(30);
                    var changed = compatibility != status;
                    compatibility = status;
                    if (online)
                    {
                        nextRelease = DateTime.UtcNow.AddDays(1);
                        releaseStatus = result;
                        newRelease = update != null;
                    }
                    if (changed || online)
                    {
                        try { RebuildTray(store.Read()); } catch (IOException) { }
                    }
                    if (manual)
                    {
                        var message = status+"\n"+advice+"\n"+result;
                        if (update != null || advice.Length != 0)
                        {
                            if (MessageBox.Show(message+"\n\nOpen the GitHub release?", "Codex Dock",
                                MessageBoxButtons.YesNo) == DialogResult.Yes) ShowRelease();
                        }
                        else MessageBox.Show(message,"Codex Dock");
                    }
                    else if (update != null || (changed && advice.Length != 0))
                        tray.ShowBalloonTip(7000,update != null ? result : status,
                            advice+" Use the Dock tray menu for details.",ToolTipIcon.Info);
                });
            });
        }

        private void RefreshInventory()
        {
            if (refreshing || IsDisposed) return; refreshing = true;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                List<DesktopInstance> next = null; Exception error = null;
                try { next = DesktopRuntime.Inventory(); } catch (Exception ex) { error = ex; }
                Post(() =>
                {
                    refreshing = false;
                    nextProcessScan=DateTime.UtcNow.AddSeconds(monitor.ProcessEventsAvailable && monitor.WindowEventsAvailable ? 60 : 5);
                    if (error != null) { feedback.Text = error.Message; return; }
                    instances = next;
                    monitor.Track(instances.Select(i=>i.Pid));
                    nextWorkspaceScan = DateTime.MinValue;
                    UpdateStates();
                });
            });
        }

        // Account/photo requests can take seconds. Never hold window status updates
        // or account opening behind those network requests.
        private void RefreshAccounts()
        {
            if(refreshingAccounts || IsDisposed) return; refreshingAccounts=true;
            List<Profile> profiles;
            try {profiles=store.Read();} catch(Exception error) {refreshingAccounts=false;nextAccountScan=DateTime.UtcNow.AddSeconds(5);feedback.Text=error.Message;return;}
            ThreadPool.QueueUserWorkItem(_ =>
            {
                var nextAccounts=new Dictionary<string,AccountView>(); CodexTheme nextTheme=null;
                foreach(var profile in profiles)
                {
                    try {nextAccounts[profile.Id]=identity.Get(profile);} catch { }
                }
                if(DateTime.UtcNow>=nextThemeCheck) {nextTheme=CodexTheme.Read();nextThemeCheck=DateTime.UtcNow.AddSeconds(15);}
                Post(() =>
                {
                    refreshingAccounts=false; nextAccountScan=DateTime.UtcNow.AddSeconds(3);
                    var changed=false;
                    foreach(var account in nextAccounts)
                    { AccountView previous; if(!accounts.TryGetValue(account.Key,out previous) || previous.Signature!=account.Value.Signature) changed=true; accounts[account.Key]=account.Value; }
                    if(nextTheme!=null && nextTheme.Dark!=theme.Dark) {theme=nextTheme; ApplyTheme(); changed=true;}
                    if(changed) BuildRows();
                });
            });
        }

        private void Post(Action action)
        {
            if(IsDisposed || Disposing || !IsHandleCreated) return;
            try {BeginInvoke((Action)(()=>{if(!IsDisposed && !Disposing) action();}));}
            catch(InvalidOperationException) { }
        }

        private void UpdateStates()
        {
            var profiles=store.Read();
            if(controls.Count!=profiles.Count || profiles.Any(p=>!controls.ContainsKey(p.Id))) {BuildRows();return;}
            foreach(var profile in profiles)
            {
                var running=instances.Where(i=>DesktopRuntime.Matches(profile,i)).ToList();
                var state=running.Count==0 ? "Stopped" : running.Any(i=>i.Windows.Any(w=>w.Visible)) ? "Window open" : "In background";
                if(openingProfile==profile.Id) state="Opening window…";
                else if(quittingProfile==profile.Id) state="Quitting…";
                else if(running.Count>0 && !running.Any(i=>i.Windows.Count>0)) state="Waiting for a window…";
                controls[profile.Id].SetState(state,running.Count>0,!busy);
                foreach(var window in running.SelectMany(i=>i.Windows))
                {
                    string previous;
                    if(branded.TryGetValue(window.Handle,out previous) && previous==icons[profile.Id]) continue;
                    try
                    {
                        AccountView account;accounts.TryGetValue(profile.Id,out account);
                        var title=account!=null && account.SignedIn ? account.DisplayName : profile.Name;
                        TaskbarIdentity.Apply(window,profile.Id,title,icons[profile.Id],DesktopRuntime.Quote(Application.ExecutablePath)+" --open "+DesktopRuntime.Quote(profile.Id));
                        branded[window.Handle]=icons[profile.Id];
                    }
                    catch(Exception ex) {feedback.Text="Profile icon: "+ex.Message;}
                }
            }
        }

        private void Open(Profile profile)
        {
            if (busy) return;
            try
            {
                profile=store.Read().SingleOrDefault(p=>p.Id==profile.Id);
                if(profile==null) {feedback.Text="This account is no longer registered.";BuildRows();return;}
            }
            catch(Exception error) {feedback.Text=error.Message;return;}
            var name=AccountName(profile);
            workspace.ViewAs(profile.Id);
            busy = true; openingProfile=profile.Id; feedback.Text = "Opening " + name + "…"; add.Enabled = false; UpdateStates();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string message;
                try { if(protection==null) DesktopRuntime.Open(profile); else protection.Open(profile); message = "Opened " + name + "."; }
                catch (Exception error) { message = error.Message; }
                Post(() => { busy = false; openingProfile=null; feedback.Text = message; add.Enabled = store.Read().Count < ProfileLimits.Maximum; UpdateStates(); RefreshInventory(); });
            });
        }

        private string AccountName(Profile profile)
        {
            AccountView account;
            return accounts.TryGetValue(profile.Id,out account) && account.SignedIn ? account.DisplayName : profile.Name;
        }

        private void Quit(Profile profile)
        {
            if (busy) return;
            var name=AccountName(profile);
            if (MessageBox.Show(this, "Quit " + name + "? Its running work will stop.", "Quit account",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;

            busy = true;
            quittingProfile = profile.Id;
            feedback.Text = "Quitting " + name + "…";
            add.Enabled = false;
            UpdateStates();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string message;
                try
                {
                    DesktopRuntime.QuitRunning(profile, protection == null);
                    message = name + " stopped.";
                }
                catch (Exception error) { message = error.Message; }

                Post(() =>
                {
                    busy = false;
                    quittingProfile = null;
                    feedback.Text = message;
                    add.Enabled = store.Read().Count < ProfileLimits.Maximum;
                    UpdateStates();
                    nextProcessScan = DateTime.MinValue;
                    RefreshInventory();
                });
            });
        }

        private void AddProfile()
        {
            try
            {
                var existing=store.Read(); var number=existing.Count+1;
                while(existing.Any(p=>p.Name=="Account "+number)) number++;
                var profile = store.Add("Account "+number);
                if(WindowState==FormWindowState.Normal && ClientSize.Height<=(306+existing.Count*102)*DeviceDpi/96) ClientSize=new Size(ClientSize.Width,(306+(existing.Count+1)*102)*DeviceDpi/96);
                BuildRows(); Open(profile);
            }
            catch (Exception error) { feedback.Text = error.Message; }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) {if(checkoutWindow!=null) checkoutWindow.Dispose(); timer.Stop(); timer.Dispose(); monitor.Dispose(); tray.Visible = false; tray.Dispose(); }
            base.Dispose(disposing);
            if (disposing) { if (trayIcon != null) trayIcon.Dispose(); if (windowIcon != null) windowIcon.Dispose(); }
        }
    }

    internal class RoundedSurface : Panel
    {
        public CodexTheme Theme;
        public Color? Fill;
        public RoundedSurface() { DoubleBuffered=true; }
        protected override void OnPaintBackground(PaintEventArgs e) { e.Graphics.Clear(Parent!=null ? Parent.BackColor : BackColor); }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e); var theme=Theme??new CodexTheme(false); e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using(var path=CodexTheme.Round(new RectangleF(0.5f,0.5f,Width-2,Height-2),12*DeviceDpi/96f))
            using(var brush=new SolidBrush(Fill??theme.Surface))
            { e.Graphics.FillPath(brush,path); }
        }
    }

}
