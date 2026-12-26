using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace CodexDock
{
    internal sealed class CheckoutForm : Form
    {
        private readonly CheckoutProtection protection;
        private readonly ProfileStore profiles;
        private readonly Func<Profile,string> accountName;
        private readonly CodexTheme theme;
        private readonly DataGridView grid=new DataGridView();
        private readonly ComboBox target=new ComboBox();
        private readonly Label explanation=new Label();
        private readonly Label feedback=new Label();
        private readonly CodexButton request=new CodexButton {Text="Request handoff"};
        private readonly CodexButton complete=new CodexButton {Text="Complete handoff"};
        private readonly CodexButton cancel=new CodexButton {Text="Cancel handoff"};
        private readonly CodexButton revoke=new CodexButton {Text="Revoke waiting commands"};
        private readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
        private BrokerStatus status;
        private List<Profile> roster=new List<Profile>();
        private bool refreshing,busy;
        private bool applying;
        private string operationMessage;
        private sealed class Choice
        {
            public string Id;public string Name;
            public override string ToString() {return Name;}
        }
        public CheckoutForm(CheckoutProtection protection,ProfileStore profiles,Func<Profile,string> accountName,CodexTheme theme)
        {
            this.protection=protection;this.profiles=profiles;this.accountName=accountName;this.theme=theme;
            Text="Checkout ownership";Font=new Font("Segoe UI",10);BackColor=theme.Surface;ForeColor=theme.Text;
            AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
            ClientSize=new Size(880,490);MinimumSize=new Size(720,440);StartPosition=FormStartPosition.CenterParent;
            var layout=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(20),RowCount=5,ColumnCount=1};
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,48));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute,54));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,52));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,48));
            explanation.Text="A checkout stays with its account while work runs in the background. Request a handoff, then complete it after the work stops.";
            explanation.Dock=DockStyle.Fill;explanation.ForeColor=theme.Secondary;layout.Controls.Add(explanation);
            grid.Dock=DockStyle.Fill;grid.BackgroundColor=theme.Surface;grid.BorderStyle=BorderStyle.FixedSingle;
            grid.ReadOnly=true;grid.AllowUserToAddRows=false;grid.AllowUserToDeleteRows=false;grid.AllowUserToResizeRows=false;
            grid.RowHeadersVisible=false;grid.MultiSelect=false;grid.SelectionMode=DataGridViewSelectionMode.FullRowSelect;grid.AutoGenerateColumns=false;
            grid.Columns.Add(new DataGridViewTextBoxColumn {Name="Folder",HeaderText="Checkout or folder",AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill,MinimumWidth=220});
            grid.Columns.Add(new DataGridViewTextBoxColumn {Name="Account",HeaderText="Owner",Width=145});
            grid.Columns.Add(new DataGridViewTextBoxColumn {Name="State",HeaderText="Activity",Width=225});
            grid.DefaultCellStyle.BackColor=theme.Surface;grid.DefaultCellStyle.ForeColor=theme.Text;
            grid.DefaultCellStyle.SelectionBackColor=theme.Hover;grid.DefaultCellStyle.SelectionForeColor=theme.Text;
            grid.ColumnHeadersDefaultCellStyle.BackColor=theme.Surface;grid.ColumnHeadersDefaultCellStyle.ForeColor=theme.Text;
            grid.ColumnHeadersDefaultCellStyle.SelectionBackColor=theme.Subtle;grid.ColumnHeadersDefaultCellStyle.SelectionForeColor=theme.Text;grid.GridColor=theme.Border;
            grid.EnableHeadersVisualStyles=false;grid.SelectionChanged+=(s,e)=>{if(!applying) {operationMessage=null;UpdateActions();}};layout.Controls.Add(grid);
            var choose=new FlowLayoutPanel {Dock=DockStyle.Fill,WrapContents=false,Padding=new Padding(0,12,0,0)};
            choose.Controls.Add(new Label {Text="Hand off to",AutoSize=true,Margin=new Padding(0,6,12,0)});
            target.DropDownStyle=ComboBoxStyle.DropDownList;target.BackColor=theme.Surface;target.ForeColor=theme.Text;target.Width=280;target.SelectedIndexChanged+=(s,e)=>UpdateActions();choose.Controls.Add(target);layout.Controls.Add(choose);
            target.FlatStyle=FlatStyle.Flat;target.DrawMode=DrawMode.OwnerDrawFixed;
            target.DrawItem+=(s,e)=>
            {
                using(var brush=new SolidBrush((e.State&DrawItemState.Selected)!=0 ? theme.Hover : theme.Surface)) e.Graphics.FillRectangle(brush,e.Bounds);
                if(e.Index>=0) TextRenderer.DrawText(e.Graphics,Convert.ToString(target.Items[e.Index]),Font,e.Bounds,theme.Text,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
                if((e.State&DrawItemState.Focus)!=0) ControlPaint.DrawFocusRectangle(e.Graphics,e.Bounds,theme.Text,theme.Surface);
            };
            var actions=new FlowLayoutPanel {Dock=DockStyle.Fill,WrapContents=true};
            foreach(var button in new[]{request,complete,cancel,revoke}) {button.AccessibleName=button.Text;button.Width=TextRenderer.MeasureText(button.Text,Font).Width+28;button.Height=34;button.Theme=theme;button.Margin=new Padding(0,0,8,4);actions.Controls.Add(button);}
            request.Click+=(s,e)=>Request();complete.Click+=(s,e)=>Complete();cancel.Click+=(s,e)=>Cancel();revoke.Click+=(s,e)=>Revoke();layout.Controls.Add(actions);
            feedback.Dock=DockStyle.Fill;feedback.AutoEllipsis=true;feedback.ForeColor=theme.Secondary;layout.Controls.Add(feedback);
            Controls.Add(layout);theme.ApplyFrame(this);
            timer.Interval=1500;timer.Tick+=(s,e)=>RefreshStatus();Shown+=(s,e)=>{timer.Start();RefreshStatus();};
            UpdateActions();
        }

        // State loading and operations are kept off the UI thread. The broker
        // independently rechecks every action; this grid never supplies proof.
        private void RefreshStatus()
        {
            if(refreshing || busy || IsDisposed) return;refreshing=true;
            ThreadPool.QueueUserWorkItem(_=>
            {
                BrokerStatus next=null;Exception error=null;
                try {next=protection.Read();}catch(Exception failure) {error=failure;}
                Post(()=>{refreshing=false;if(error!=null) {if(status!=null) {foreach(var id in status.ReadinessErrors.Keys.ToArray()) status.ReadinessErrors[id]=error.Message;if(status.HandoffSourceErrors!=null) foreach(var id in status.HandoffSourceErrors.Keys.ToArray()) status.HandoffSourceErrors[id]=error.Message;}UpdateActions();feedback.Text=error.Message;return;}ApplySnapshot(next);});
            });
        }
        internal void ApplySnapshot(BrokerStatus next)
        {
            var selected=Selected();var root=selected==null ? null : selected.Root;
            status=next;roster=profiles.Read();applying=true;
            try
            {
                grid.Rows.Clear();
                foreach(var lease in status.State.Leases.OrderBy(l=>l.Root,StringComparer.OrdinalIgnoreCase))
                {
                    var row=grid.Rows[grid.Rows.Add(lease.Root,NameFor(lease.Owner),Activity(lease))];row.Tag=lease;
                    foreach(DataGridViewCell cell in row.Cells) cell.ToolTipText=Convert.ToString(cell.Value);
                    if(String.Equals(lease.Root,root,StringComparison.OrdinalIgnoreCase)) row.Selected=true;
                }
                if(root!=null)
                {
                    var row=grid.Rows.Cast<DataGridViewRow>().FirstOrDefault(r=>String.Equals(((CheckoutLease)r.Tag).Root,root,StringComparison.OrdinalIgnoreCase));
                    if(row!=null) grid.CurrentCell=row.Cells[0];
                }
                if(grid.Rows.Count>0 && grid.SelectedRows.Count==0) {grid.CurrentCell=grid.Rows[0].Cells[0];grid.Rows[0].Selected=true;}
            }
            finally {applying=false;}
            UpdateActions();
        }
        private CheckoutLease Selected() {return grid.SelectedRows.Count==0 ? null : grid.SelectedRows[0].Tag as CheckoutLease;}
        private string NameFor(string id)
        {
            var profile=roster.SingleOrDefault(p=>p.Id==id);
            return profile==null ? "Unavailable account" : accountName(profile);
        }
        private string NotReady(string id)
        {
            string error;
            return status!=null && status.ReadinessErrors.TryGetValue(id,out error) ? error : "Account readiness is unavailable.";
        }
        private string SourceNotReady(string id)
        {
            string error;
            if(status!=null && status.HandoffSourceErrors!=null)
                return status.HandoffSourceErrors.TryGetValue(id,out error) ? error : "Account handoff readiness is unavailable.";
            return NotReady(id);
        }
        private List<CheckoutLease> Group(CheckoutLease lease)
        {return status.State.Leases.Where(l=>CheckoutPolicy.Overlaps(l.Root,lease.Root)).ToList();}
        private List<CommandTask> Commands(CheckoutLease lease)
        {return status.State.CommandTasks.Where(t=>CheckoutPolicy.Overlaps(t.Root,lease.Root)).ToList();}
        private string Activity(CheckoutLease lease)
        {
            var group=Group(lease);var tasks=Commands(lease);
            if(group.Any(l=>l.Uncertain)) return "Needs activity review";
            if(lease.PendingTarget!=null) return "Handoff to "+NameFor(lease.PendingTarget);
            if(group.Any(l=>l.Tools.Any(t=>t.Contains("|approval:")))) return "Awaiting approval";
            if(tasks.Any(t=>t.State=="pending" && t.Protocol==null)) return "Needs activity review";
            if(tasks.Any(t=>t.State=="pending")) return "Commands waiting to start";
            if(tasks.Any(t=>!t.Resolved)) return "Commands active or unverified";
            if(HandoffActivityPresentation.Blocker(status,lease.Owner)!=null) return "Process activity needs verification";
            return group.Any(l=>l.Turns.Count>0 || l.Tools.Count>0 || l.Children.Count>0) ? "Working" : "No recorded work";
        }
        private void UpdateActions()
        {
            if(applying) return;
            var lease=Selected();var previous=target.SelectedItem as Choice;
            var choices=roster.Where(p=>lease!=null && p.Id!=lease.Owner).Select(p=>new Choice {Id=p.Id,Name=accountName(p)}).ToList();
            var chosen=lease!=null && lease.PendingTarget!=null ? lease.PendingTarget : previous==null ? null : previous.Id;
            var same=target.Items.Cast<Choice>().Select(c=>c.Id+"|"+c.Name).SequenceEqual(choices.Select(c=>c.Id+"|"+c.Name));
            applying=true;
            try
            {
                if(!same) {target.Items.Clear();foreach(var choice in choices) target.Items.Add(choice);}
                var match=target.Items.Cast<Choice>().FirstOrDefault(c=>c.Id==chosen) ?? target.Items.Cast<Choice>().FirstOrDefault();
                if(target.SelectedItem!=match) target.SelectedItem=match;
            }
            finally {applying=false;}
            var selected=target.SelectedItem as Choice;
            target.Enabled=!busy && lease!=null && lease.PendingTarget==null;
            var ready=lease!=null && selected!=null && SourceNotReady(lease.Owner)==null && NotReady(selected.Id)==null;
            request.Enabled=!busy && ready && lease.PendingTarget==null;
            var processBlocker=lease==null ? null : HandoffActivityPresentation.Blocker(status,lease.Owner);
            complete.Enabled=!busy && ready && processBlocker==null && lease.PendingTarget==selected.Id && Group(lease).All(l=>!l.Uncertain && l.Turns.Count==0 && l.Tools.Count==0 && l.Children.Count==0) && Commands(lease).All(t=>t.Resolved);
            cancel.Enabled=!busy && lease!=null && lease.PendingTarget!=null;
            revoke.Enabled=!busy && lease!=null && Commands(lease).Any(t=>t.Account==lease.Owner && t.State=="pending" && t.Protocol==CommandTask.EnrollmentProtocol);
            if(busy) return;
            var readiness=lease==null ? status==null ? null : status.ReadinessErrors.Values.FirstOrDefault(e=>e!=null) : SourceNotReady(lease.Owner);
            if(readiness==null && selected!=null) readiness=NotReady(selected.Id);
            feedback.Text=readiness ?? processBlocker ?? operationMessage ?? (status==null ? null : status.ReconciliationDiagnostic) ?? (lease==null ? "No checkout ownership has been recorded." : lease.Uncertain ? "Activity needs review before this checkout can be handed off." : "Ownership changes only after work has stopped.");
        }
        private void Run(Func<string> action)
        {
            if(busy) return;busy=true;feedback.Text="Updating checkout ownership…";UpdateActions();
            ThreadPool.QueueUserWorkItem(_=>
            {
                string message;try {message=action();}catch(Exception error) {message=error.Message;}
                Post(()=>{busy=false;operationMessage=message;feedback.Text=message;UpdateActions();RefreshStatus();});
            });
        }
        private void Request()
        {
            var lease=Selected();var choice=target.SelectedItem as Choice;if(lease==null || choice==null) return;
            Run(()=>{protection.Request(lease.Owner,lease.Root,choice.Id);return "Handoff requested. Current work can finish before ownership changes.";});
        }
        private void Complete()
        {
            var lease=Selected();if(lease==null || lease.PendingTarget==null) return;
            var name=NameFor(lease.PendingTarget);
            Run(()=>{protection.Complete(lease.Owner,lease.Root,lease.PendingTarget);return "Checkout handed to "+name+".";});
        }
        private void Cancel()
        {
            var lease=Selected();if(lease==null) return;
            Run(()=>{protection.Cancel(lease.Owner,lease.Root);return "Handoff cancelled. The current account retains ownership.";});
        }
        private void Revoke()
        {
            var lease=Selected();if(lease==null) return;
            var waiting=Commands(lease).Where(t=>t.Account==lease.Owner && t.State=="pending" && t.Protocol==CommandTask.EnrollmentProtocol).ToList();if(waiting.Count==0) return;
            if(MessageBox.Show(this,"Prevent "+waiting.Count+" waiting command(s) in this checkout from starting? You may need to retry them in their chats.","Revoke waiting commands",MessageBoxButtons.OKCancel,MessageBoxIcon.Question)!=DialogResult.OK) return;
            Run(()=>
            {
                var count=0;
                foreach(var task in waiting)
                    try {protection.Revoke(task.Account,task.Id);count++;}
                    catch(Exception error) {throw new System.IO.IOException("Revoked "+count+" waiting command(s). "+error.Message);}
                return "Revoked "+count+" waiting command(s).";
            });
        }
        private void Post(Action action)
        {
            if(IsDisposed || Disposing || !IsHandleCreated) return;
            try {BeginInvoke((Action)(()=>{if(!IsDisposed && !Disposing) action();}));}catch(InvalidOperationException) {}
        }
        protected override void Dispose(bool disposing) {if(disposing) {timer.Stop();timer.Dispose();}base.Dispose(disposing);}
        protected override void OnHandleCreated(EventArgs e) {base.OnHandleCreated(e);if(theme!=null) theme.ApplyFrame(this);}
        protected override bool ShowWithoutActivation {get {return true;}}
    }
}
