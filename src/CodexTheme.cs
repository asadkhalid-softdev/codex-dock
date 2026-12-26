using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CodexDock
{
    internal sealed class CodexTheme
    {
        public readonly bool Dark;
        public readonly Color Surface,Subtle,Text,Secondary,Border,Hover,Action,ActionText;
        public CodexTheme(bool dark)
        {
            Dark=dark;
            Surface=ColorTranslator.FromHtml(dark ? "#212121" : "#FFFFFF");
            Subtle=ColorTranslator.FromHtml(dark ? "#171717" : "#F9F9F9");
            Text=ColorTranslator.FromHtml(dark ? "#ECECEC" : "#0D0D0D");
            Secondary=ColorTranslator.FromHtml(dark ? "#B4B4B4" : "#6E6E6E");
            Border=ColorTranslator.FromHtml(dark ? "#424242" : "#E5E5E5");
            Hover=ColorTranslator.FromHtml(dark ? "#303030" : "#F3F3F3");
            Action=ColorTranslator.FromHtml(dark ? "#ECECEC" : "#0D0D0D");
            ActionText=ColorTranslator.FromHtml(dark ? "#0D0D0D" : "#FFFFFF");
        }
        public static CodexTheme Read()
        {
            string preference=null;
            try
            {
                var path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex",".codex-global-state.json");
                if(File.Exists(path)) preference=FindPreference(new JavaScriptSerializer {MaxJsonLength=16*1024*1024}.DeserializeObject(File.ReadAllText(path)),0);
            } catch { }
            if(preference=="dark" || preference=="light") return new CodexTheme(preference=="dark");
            try
            {
                using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    return new CodexTheme(key!=null && Convert.ToInt32(key.GetValue("AppsUseLightTheme",1))==0);
            } catch { return new CodexTheme(false); }
        }
        private static string FindPreference(object value,int depth)
        {
            if(depth>8) return null;
            var dictionary=value as Dictionary<string,object>;
            if(dictionary!=null)
            foreach(var pair in dictionary)
            {
                var key=pair.Key.ToLowerInvariant(); var text=pair.Value as string;
                if((key=="theme" || key=="appearance" || key=="colortheme" || key=="color-scheme") && (text=="light" || text=="dark" || text=="system")) return text;
                var nested=FindPreference(pair.Value,depth+1); if(nested!=null) return nested;
            }
            return null;
        }
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
        public void ApplyFrame(Form form)
        {
            if(!form.IsHandleCreated) return;
            try
            {
                var dark=Dark ? 1 : 0; DwmSetWindowAttribute(form.Handle,20,ref dark,4);
                var caption=ColorRef(Surface); var text=ColorRef(Text); var rounded=2;
                DwmSetWindowAttribute(form.Handle,35,ref caption,4); DwmSetWindowAttribute(form.Handle,36,ref text,4); DwmSetWindowAttribute(form.Handle,33,ref rounded,4);
            } catch(DllNotFoundException) { }
        }
        private static int ColorRef(Color value) { return value.R|(value.G<<8)|(value.B<<16); }
        public static GraphicsPath Round(RectangleF rectangle,float radius)
        {
            var path=new GraphicsPath(); var diameter=Math.Min(radius*2,Math.Min(rectangle.Width,rectangle.Height));
            path.AddArc(rectangle.X,rectangle.Y,diameter,diameter,180,90);
            path.AddArc(rectangle.Right-diameter,rectangle.Y,diameter,diameter,270,90);
            path.AddArc(rectangle.Right-diameter,rectangle.Bottom-diameter,diameter,diameter,0,90);
            path.AddArc(rectangle.X,rectangle.Bottom-diameter,diameter,diameter,90,90); path.CloseFigure(); return path;
        }
    }

    internal sealed class CodexButton : Control
    {
        public CodexTheme Theme;
        public bool Primary;
        public bool Borderless;
        public bool MoreGlyph;
        private bool hovered;
        private bool pressed;
        public CodexButton()
        {
            Cursor=Cursors.Hand;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
            SetStyle(ControlStyles.Selectable,true);
            AccessibleRole=AccessibleRole.PushButton; Height=36; TabStop=true;
            MouseEnter+=(s,e)=>{hovered=true;Invalidate();}; MouseLeave+=(s,e)=>{hovered=false;Invalidate();};
        }
        protected override void OnMouseDown(MouseEventArgs e) { if(e.Button==MouseButtons.Left) {Focus();pressed=true;Invalidate();} base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) {pressed=false;Invalidate();base.OnMouseUp(e);}
        protected override void OnMouseCaptureChanged(EventArgs e) {pressed=false;Invalidate();base.OnMouseCaptureChanged(e);}
        protected override void OnMouseClick(MouseEventArgs e) {if(e.Button==MouseButtons.Left) base.OnMouseClick(e);}
        protected override void OnKeyDown(KeyEventArgs e) { if(e.Modifiers==Keys.None && (e.KeyCode==Keys.Enter || e.KeyCode==Keys.Space)) {e.Handled=true;e.SuppressKeyPress=true;PerformClick();} base.OnKeyDown(e); }
        protected override void OnGotFocus(EventArgs e) {base.OnGotFocus(e);Invalidate();}
        protected override void OnLostFocus(EventArgs e) {base.OnLostFocus(e);Invalidate();}
        public void PerformClick() {if(Enabled) OnClick(EventArgs.Empty);}
        protected override AccessibleObject CreateAccessibilityInstance() {return new ButtonAccessibility(this);}
        private sealed class ButtonAccessibility : ControlAccessibleObject
        {
            private readonly CodexButton owner;
            public ButtonAccessibility(CodexButton owner) : base(owner) {this.owner=owner;}
            public override string DefaultAction {get{return "Press";}}
            public override void DoDefaultAction() {owner.PerformClick();}
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var theme=Theme??new CodexTheme(false); e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            var rectangle=new RectangleF(1,1,Width-3,Height-3);
            var background=Borderless && Parent!=null ? Parent.BackColor : theme.Surface;
            using(var path=CodexTheme.Round(rectangle,10*DeviceDpi/96f))
            using(var fill=new SolidBrush(!Enabled ? theme.Subtle : Primary ? (pressed || hovered ? theme.Secondary : theme.Action) : pressed ? theme.Subtle : hovered ? theme.Hover : background))
            { e.Graphics.FillPath(fill,path); if(!Primary && !Borderless) using(var pen=new Pen(theme.Border)) e.Graphics.DrawPath(pen,path); }
            var foreground=!Enabled ? theme.Secondary : Primary ? theme.ActionText : theme.Text;
            if(MoreGlyph)
            {
                var scale=DeviceDpi/96f;
                using(var brush=new SolidBrush(foreground)) for(var i=-1;i<=1;i++) e.Graphics.FillEllipse(brush,Width/2f+i*5*scale-scale,Height/2f-scale,2*scale,2*scale);
            }
            else TextRenderer.DrawText(e.Graphics,Text,Font,ClientRectangle,foreground,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
            if(Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics,Rectangle.Inflate(ClientRectangle,-5,-5),theme.Text,theme.Surface);
        }
        protected override void OnPaintBackground(PaintEventArgs e) { e.Graphics.Clear(Parent!=null ? Parent.BackColor : (Theme??new CodexTheme(false)).Surface); }
    }

    internal sealed class CodexMenuRenderer : ToolStripProfessionalRenderer
    {
        private readonly CodexTheme theme;
        public CodexMenuRenderer(CodexTheme theme) : base(new MenuColors(theme)) {this.theme=theme;RoundedEdges=false;}
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) {e.TextColor=e.Item.Enabled ? theme.Text : theme.Secondary;base.OnRenderItemText(e);}
        private sealed class MenuColors : ProfessionalColorTable
        {
            private readonly CodexTheme theme;
            public MenuColors(CodexTheme theme) {this.theme=theme;UseSystemColors=false;}
            public override Color ToolStripDropDownBackground {get{return theme.Surface;}}
            public override Color ImageMarginGradientBegin {get{return theme.Surface;}}
            public override Color ImageMarginGradientMiddle {get{return theme.Surface;}}
            public override Color ImageMarginGradientEnd {get{return theme.Surface;}}
            public override Color MenuBorder {get{return theme.Border;}}
            public override Color MenuItemSelected {get{return theme.Hover;}}
            public override Color MenuItemBorder {get{return theme.Hover;}}
            public override Color MenuItemSelectedGradientBegin {get{return theme.Hover;}}
            public override Color MenuItemSelectedGradientEnd {get{return theme.Hover;}}
            public override Color SeparatorDark {get{return theme.Border;}}
            public override Color SeparatorLight {get{return theme.Surface;}}
        }
    }
}
