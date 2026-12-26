using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace CodexDock
{
    // One painted surface keeps hover, focus and photo backgrounds consistent.
    // Only the independently keyboard-accessible options button is a child HWND.
    internal sealed class AccountRow : Control
    {
        private readonly CodexTheme theme;
        private readonly string displayName, email, initial;
        private readonly Action open;
        private readonly Image photo;
        private readonly Font nameFont=new Font("Segoe UI Semibold",11);
        private readonly Font detailFont=new Font("Segoe UI",9);
        private readonly CodexButton more=new CodexButton();
        private readonly ContextMenuStrip menu=new ContextMenuStrip();
        private readonly ToolStripItem quit;
        private string status="Checking window…";
        private bool hovered, pressed, running;

        public AccountRow(Profile profile,AccountView account,CodexTheme theme,Action open,Action refresh,Action stop)
        {
            this.theme=theme; this.open=open;
            displayName=String.IsNullOrWhiteSpace(account.DisplayName) ? profile.Name : account.DisplayName;
            email=String.IsNullOrEmpty(account.Email) ? account.Detail??"Sign in to load this account" : account.Email;
            initial=StringInfo.GetNextTextElement(displayName.Trim()).ToUpperInvariant();
            if(!String.IsNullOrEmpty(account.AvatarPath) && File.Exists(account.AvatarPath))
                try {using(var source=Image.FromFile(account.AvatarPath)) photo=new Bitmap(source);} catch { }
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw|ControlStyles.Selectable,true);
            BackColor=theme.Surface; Cursor=Cursors.Hand; TabStop=true; AccessibleRole=AccessibleRole.PushButton;
            AccessibleName="Open "+displayName+(String.IsNullOrEmpty(account.Email) ? "" : ", "+account.Email);
            more.Theme=theme; more.Borderless=true; more.MoreGlyph=true;
            more.AccessibleName="Account options for "+displayName;
            menu.Renderer=new CodexMenuRenderer(theme);
            menu.BackColor=theme.Surface; menu.ForeColor=theme.Text;
            menu.Items.Add("Refresh account",null,(s,e)=>refresh()); menu.Items.Add(new ToolStripSeparator());
            quit=menu.Items.Add("Quit account",null,(s,e)=>stop());
            more.Click+=(s,e)=>menu.Show(more,new Point(more.Width,more.Height),ToolStripDropDownDirection.BelowLeft);
            more.MouseEnter+=(s,e)=>SetHover(true);
            more.MouseLeave+=(s,e)=>SetHover(ClientRectangle.Contains(PointToClient(Cursor.Position)));
            Controls.Add(more); ApplyMetrics();
        }

        private int Px(int logical) {return (int)Math.Round(logical*DeviceDpi/96.0);}
        private void ApplyMetrics()
        {
            Height=Px(94); Margin=new Padding(0,0,0,Px(8));
            more.Bounds=new Rectangle(Width-Px(48),(Height-Px(32))/2,Px(32),Px(32));
        }
        public void SetRowWidth(int width) {Width=width;ApplyMetrics();}
        protected override void OnDpiChangedAfterParent(EventArgs e) {base.OnDpiChangedAfterParent(e);ApplyMetrics();Invalidate();}
        protected override void OnResize(EventArgs e) {base.OnResize(e);ApplyMetrics();}
        private void SetHover(bool value)
        {
            if(hovered==value) return;
            hovered=value; BackColor=value ? theme.Hover : theme.Surface; Invalidate();more.Invalidate();
        }
        protected override void OnMouseEnter(EventArgs e) {base.OnMouseEnter(e);SetHover(true);}
        protected override void OnMouseLeave(EventArgs e) {base.OnMouseLeave(e);SetHover(ClientRectangle.Contains(PointToClient(Cursor.Position)));}
        protected override void OnMouseDown(MouseEventArgs e) {if(e.Button==MouseButtons.Left) {pressed=true;Focus();Invalidate();}base.OnMouseDown(e);}
        protected override void OnMouseUp(MouseEventArgs e) {pressed=false;Invalidate();base.OnMouseUp(e);}
        protected override void OnMouseCaptureChanged(EventArgs e) {pressed=false;Invalidate();base.OnMouseCaptureChanged(e);}
        protected override void OnMouseClick(MouseEventArgs e) {base.OnMouseClick(e);if(e.Button==MouseButtons.Left) PerformOpen();}
        private void PerformOpen() {if(Enabled) {Focus();open();}}
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if(e.Modifiers==Keys.None && (e.KeyCode==Keys.Enter || e.KeyCode==Keys.Space)) {e.Handled=true;e.SuppressKeyPress=true;PerformOpen();}
            base.OnKeyDown(e);
        }
        protected override void OnGotFocus(EventArgs e) {base.OnGotFocus(e);Invalidate();}
        protected override void OnLostFocus(EventArgs e) {base.OnLostFocus(e);Invalidate();}
        protected override void OnPaintBackground(PaintEventArgs e) {e.Graphics.Clear(Parent==null ? theme.Surface : Parent.BackColor);}
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics; g.SmoothingMode=SmoothingMode.AntiAlias;
            var fill=pressed ? theme.Subtle : hovered ? theme.Hover : theme.Surface;
            using(var path=CodexTheme.Round(new RectangleF(.5f,.5f,Width-1,Height-1),Px(12)))
            using(var brush=new SolidBrush(fill))
            using(var pen=new Pen(theme.Border)) {g.FillPath(brush,path);g.DrawPath(pen,path);}
            var avatar=new Rectangle(Px(16),(Height-Px(44))/2,Px(44),Px(44));
            if(photo!=null)
            {
                var saved=g.Save(); using(var clip=new GraphicsPath()) {clip.AddEllipse(avatar);g.SetClip(clip);}
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.DrawImage(photo,avatar);g.Restore(saved);
            }
            else
            {
                using(var brush=new SolidBrush(theme.Subtle)) g.FillEllipse(brush,avatar);
                TextRenderer.DrawText(g,initial,nameFont,avatar,theme.Text,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix);
            }
            var left=Px(76); var width=Math.Max(0,more.Left-Px(12)-left);
            var flags=TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter;
            TextRenderer.DrawText(g,displayName,nameFont,new Rectangle(left,Px(12),width,Px(24)),theme.Text,flags);
            TextRenderer.DrawText(g,email,detailFont,new Rectangle(left,Px(37),width,Px(20)),theme.Secondary,flags);
            using(var dot=new SolidBrush(running ? theme.Text : theme.Secondary)) g.FillEllipse(dot,left+Px(1),Px(68),Px(5),Px(5));
            TextRenderer.DrawText(g,status,detailFont,new Rectangle(left+Px(13),Px(61),Math.Max(0,width-Px(13)),Px(20)),theme.Secondary,flags);
            if(Focused && ShowFocusCues) using(var focus=new Pen(theme.Text,Math.Max(1,Px(1))))
            using(var path=CodexTheme.Round(new RectangleF(Px(3),Px(3),Width-Px(6),Height-Px(6)),Px(9))) g.DrawPath(focus,path);
            base.OnPaint(e);
        }
        public void SetState(string value,bool isRunning,bool canOpen)
        {
            if(status!=value || running!=isRunning || Enabled!=canOpen) {status=value;running=isRunning;Enabled=canOpen;AccessibleDescription=value;Invalidate();}
            quit.Enabled=canOpen && isRunning;
        }
        protected override AccessibleObject CreateAccessibilityInstance() {return new RowAccessibility(this);}
        private sealed class RowAccessibility : ControlAccessibleObject
        {
            private readonly AccountRow owner;
            public RowAccessibility(AccountRow owner) : base(owner) {this.owner=owner;}
            public override string DefaultAction {get{return "Open account window";}}
            public override void DoDefaultAction() {owner.PerformOpen();}
        }
        protected override void Dispose(bool disposing)
        {if(disposing) {if(photo!=null) photo.Dispose();nameFont.Dispose();detailFont.Dispose();menu.Dispose();}base.Dispose(disposing);}
    }
}
