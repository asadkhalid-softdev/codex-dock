using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CodexDock
{
    internal enum WorkspaceRowKind { Project, Section, Chat, Heading, Message }

    internal sealed class WorkspaceRow
    {
        internal string Key;
        internal string Title;
        internal string Detail;
        internal string Activity;
        internal string Avatar;
        internal WorkspaceRowKind Kind;
        internal WorkspaceChat Chat;
        internal string Project;
        internal string Section;
        internal string Group;
        internal bool Collapsed;
        internal bool CanOpen { get { return Group != null || Kind == WorkspaceRowKind.Project || Kind == WorkspaceRowKind.Section || Kind == WorkspaceRowKind.Chat; } }
        public override string ToString()
        { return String.Join(", ", new[] {Title, Detail, Activity, Group == null ? null : Collapsed ? "Collapsed" : "Expanded"}.Where(value => !String.IsNullOrEmpty(value))); }
        internal bool SameAppearance(WorkspaceRow other)
        {
            return Key == other.Key && Title == other.Title && Detail == other.Detail && Activity == other.Activity && Avatar == other.Avatar && Kind == other.Kind && Collapsed == other.Collapsed;
        }
    }

    internal sealed class WorkspaceList : ListBox
    {
        private readonly Font strong = new Font("Segoe UI Semibold", 10);
        private readonly Font secondary = new Font("Segoe UI", 9);
        private readonly ToolTip tooltip = new ToolTip { InitialDelay = 650, ShowAlways = true };
        private readonly BufferedGraphicsContext paintBuffers = new BufferedGraphicsContext();
        private readonly Dictionary<string, Image> photos = new Dictionary<string, Image>();
        private int hover = -1;
        internal CodexTheme Theme = new CodexTheme(false);
        internal event Action<WorkspaceRow> ActivateRow;
        internal event Action<WorkspaceRow, Point> OpenRowMenu;

        internal WorkspaceList(string name)
        {
            AccessibleName = name;
            AccessibleRole = AccessibleRole.List;
            BorderStyle = BorderStyle.None;
            DrawMode = DrawMode.OwnerDrawVariable;
            Dock = DockStyle.Fill;
            IntegralHeight = false;
            Font = new Font("Segoe UI", 10);
            HorizontalScrollbar = false;
            MouseLeave += (sender, args) => SetHover(-1);
        }

        internal void SetRows(IList<WorkspaceRow> rows)
        {
            if (rows.Count == Items.Count && rows.Select((row, i) => row.SameAppearance((WorkspaceRow)Items[i])).All(equal => equal))
            {
                for (var i = 0; i < rows.Count; i++) ((WorkspaceRow)Items[i]).Chat = rows[i].Chat;
                return;
            }
            var selected = SelectedItem as WorkspaceRow;
            var top = Items.Count == 0 || TopIndex < 0 || TopIndex >= Items.Count ? null : Items[TopIndex] as WorkspaceRow;
            var oldTop = TopIndex;
            var used = new HashSet<string>(rows.Where(row => row.Avatar != null).Select(row => row.Avatar));
            foreach (var path in photos.Keys.Where(path => !used.Contains(path)).ToArray())
            { if (photos[path] != null) photos[path].Dispose(); photos.Remove(path); }
            SetHover(-1);
            BeginUpdate();
            try
            {
                Items.Clear();
                Items.AddRange(rows.Cast<object>().ToArray());
                if (selected != null) SelectedIndex = Find(rows, selected.Key);
                if (rows.Count != 0)
                {
                    var first = top == null ? -1 : Find(rows, top.Key);
                    TopIndex = first >= 0 ? first : Math.Max(0, Math.Min(oldTop, rows.Count - 1));
                }
            }
            finally { EndUpdate(); }
        }

        private static int Find(IList<WorkspaceRow> rows, string key)
        { for (var i = 0; i < rows.Count; i++) if (rows[i].Key == key) return i; return -1; }

        internal void SelectKey(string key)
        { for (var i = 0; i < Items.Count; i++) if (((WorkspaceRow)Items[i]).Key == key) { if (SelectedIndex != i) SelectedIndex = i; return; } }

        private int Px(int value) { return value * DeviceDpi / 96; }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            WorkspacePanel.ApplyNativeTheme(this, Theme);
        }

        protected override void OnMeasureItem(MeasureItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count) return;
            var row = (WorkspaceRow)Items[e.Index];
            e.ItemHeight = Px(row.Kind == WorkspaceRowKind.Chat ? (row.Activity == null ? 63 : 85) :
                row.Kind == WorkspaceRowKind.Message ? 66 : row.Kind == WorkspaceRowKind.Heading ? 36 : 43);
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count || e.Bounds.Width <= 0 || e.Bounds.Height <= 0) return;
            var maximum = paintBuffers.MaximumBuffer;
            if (e.Bounds.Width >= maximum.Width || e.Bounds.Height >= maximum.Height)
                paintBuffers.MaximumBuffer = new Size(Math.Max(maximum.Width, e.Bounds.Width + 1), Math.Max(maximum.Height, e.Bounds.Height + 1));
            using (var buffer = paintBuffers.Allocate(e.Graphics, e.Bounds))
            {
                buffer.Graphics.ResetTransform();
                DrawRow(buffer.Graphics, new Rectangle(Point.Empty, e.Bounds.Size), e.Index, e.State);
                buffer.Render(e.Graphics);
            }
        }

        private void DrawRow(Graphics graphics, Rectangle rowBounds, int index, DrawItemState state)
        {
            var row = (WorkspaceRow)Items[index];
            var selected = (state & DrawItemState.Selected) != 0 && row.CanOpen;
            var background = BackColor;
            using (var fill = new SolidBrush(background)) graphics.FillRectangle(fill, rowBounds);
            var bounds = Rectangle.Inflate(rowBounds, -Px(2), -Px(2));
            if (bounds.Width < Px(40) || bounds.Height < Px(18)) return;
            var accent = Theme.Dark ? Color.FromArgb(150, 188, 255) : Color.FromArgb(22, 79, 181);
            var highlight = Theme.Dark ? Color.FromArgb(37, 55, 82) : Color.FromArgb(231, 240, 255);
            if (selected || row.Activity != null || (hover == index && row.CanOpen))
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var path = CodexTheme.Round(bounds, Px(8)))
                using (var fill = new SolidBrush(selected || row.Activity != null ? highlight : Theme.Hover)) graphics.FillPath(fill, path);
            }
            if (row.Kind == WorkspaceRowKind.Chat) DrawChat(graphics, bounds, row, accent);
            else if (row.Kind == WorkspaceRowKind.Message)
            {
                var inset = Rectangle.Inflate(bounds, -Px(12), -Px(6));
                TextRenderer.DrawText(graphics, row.Title, Font, inset, Theme.Secondary, TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            else
            {
                var isHeading = row.Kind == WorkspaceRowKind.Heading;
                var left = bounds.Left + Px(isHeading ? 9 : 13);
                var icon = new Rectangle(left, bounds.Top + (bounds.Height - Px(16)) / 2, Px(16), Px(16));
                if (row.Group != null) DrawChevron(graphics, icon, row.Collapsed, Theme.Secondary);
                else if (!isHeading) DrawGlyph(graphics, icon, row.Kind, selected ? accent : Theme.Secondary);
                left += Px(row.Group != null ? 20 : isHeading ? 0 : 25);
                DrawLine(graphics, row.Title, strong, new Rectangle(left, bounds.Top, bounds.Right - left - Px(8), bounds.Height), isHeading ? Theme.Secondary : Theme.Text);
            }
            if (Focused && selected && (state & DrawItemState.Focus) != 0)
                ControlPaint.DrawFocusRectangle(graphics, Rectangle.Inflate(bounds, -Px(3), -Px(3)), accent, background);
        }

        private void DrawChat(Graphics graphics, Rectangle bounds, WorkspaceRow row, Color accent)
        {
            var icon = new Rectangle(bounds.Left + Px(12), bounds.Top + Px(12), Px(17), Px(16));
            DrawGlyph(graphics, icon, row.Kind, Theme.Secondary);
            var left = icon.Right + Px(10);
            var width = bounds.Right - left - Px(12);
            DrawLine(graphics, row.Title, strong, new Rectangle(left, bounds.Top + Px(5), width, Px(25)), Theme.Text);
            DrawLine(graphics, row.Detail, secondary, new Rectangle(left, bounds.Top + Px(30), width, Px(20)), Theme.Secondary);
            if (row.Activity == null) return;
            var avatar = new Rectangle(left, bounds.Top + Px(53), Px(20), Px(20));
            var activityLeft = left;
            if (row.Avatar != null)
            {
                DrawAvatar(graphics, avatar, row.Avatar, accent);
                activityLeft = avatar.Right + Px(7);
            }
            DrawLine(graphics, row.Activity, secondary, new Rectangle(activityLeft, avatar.Top - Px(1), bounds.Right - activityLeft - Px(12), Px(22)), accent);
        }

        private void DrawAvatar(Graphics graphics, Rectangle box, string path, Color accent)
        {
            Image photo;
            if (!photos.TryGetValue(path, out photo))
            {
                try { using (var file = Image.FromFile(path)) photo = new Bitmap(file); }
                catch (Exception) { }
                photos[path] = photo;
            }
            if (photo != null)
            {
                using (var shape = new GraphicsPath())
                {
                    shape.AddEllipse(box);
                    var before = graphics.Save();
                    graphics.SetClip(shape, CombineMode.Intersect);
                    graphics.DrawImage(photo, box);
                    graphics.Restore(before);
                }
            }
            else using (var fill = new SolidBrush(Theme.Border)) graphics.FillEllipse(fill, box);
            using (var fill = new SolidBrush(accent)) graphics.FillEllipse(fill, box.Right - Px(6), box.Bottom - Px(6), Px(7), Px(7));
        }

        private static void DrawLine(Graphics graphics, string value, Font font, Rectangle box, Color color)
        {
            if (!String.IsNullOrEmpty(value) && box.Width > 0)
                TextRenderer.DrawText(graphics, value, font, box, color,
                    TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }

        private static void DrawChevron(Graphics graphics, Rectangle box, bool collapsed, Color color)
        {
            var x = box.Left + box.Width / 2;
            var y = box.Top + box.Height / 2;
            var radius = Math.Max(2, box.Width / 5);
            using (var pen = new Pen(color, Math.Max(1f, box.Width / 11f)))
                graphics.DrawLines(pen, collapsed ? new[] { new Point(x - radius, y - radius), new Point(x + radius, y), new Point(x - radius, y + radius) } :
                    new[] { new Point(x - radius, y - radius / 2), new Point(x, y + radius), new Point(x + radius, y - radius / 2) });
        }

        private static void DrawGlyph(Graphics graphics, Rectangle box, WorkspaceRowKind kind, Color color)
        {
            using (var pen = new Pen(color, Math.Max(1f, box.Width / 12f)))
            {
                var x = box.Left; var y = box.Top; var right = box.Right - 1; var bottom = box.Bottom - 1;
                if (kind == WorkspaceRowKind.Project)
                    graphics.DrawPolygon(pen, new[] { new Point(x, y + 3), new Point(x + 6, y + 3), new Point(x + 8, y + 6),
                        new Point(right, y + 6), new Point(right, bottom), new Point(x, bottom) });
                else if (kind == WorkspaceRowKind.Section)
                    for (var i = 4; i <= 12; i += 4) graphics.DrawLine(pen, x + 2, y + i, right - 1, y + i);
                else
                {
                    graphics.DrawRectangle(pen, x, y, box.Width - 2, box.Height - 5);
                    graphics.DrawLine(pen, x + 4, bottom - 4, x + 2, bottom);
                    graphics.DrawLine(pen, x + 2, bottom, x + 8, bottom - 4);
                }
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PaintRect { internal int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        private static extern bool InvalidateRect(IntPtr window, ref PaintRect bounds, bool erase);

        private void InvalidateHoverRow(int index)
        {
            if (!IsHandleCreated || index < 0 || index >= Items.Count || !((WorkspaceRow)Items[index]).CanOpen) return;
            var row = Rectangle.Intersect(ClientRectangle, GetItemRectangle(index));
            if (row.IsEmpty) return;
            var bounds = new PaintRect { Left = row.Left, Top = row.Top, Right = row.Right, Bottom = row.Bottom };
            InvalidateRect(Handle, ref bounds, false);
        }

        private void SetHover(int index)
        {
            if (index == hover) return;
            var previous = hover;
            hover = index;
            var row = index >= 0 ? (WorkspaceRow)Items[index] : null;
            Cursor = row != null && row.CanOpen ? Cursors.Hand : Cursors.Default;
            var tip = row == null ? null : row.ToString();
            if (tooltip.GetToolTip(this) != (tip ?? "")) tooltip.SetToolTip(this, tip);
            InvalidateHoverRow(previous);
            InvalidateHoverRow(index);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            SetHover(RowAt(e.Location));
        }

        protected override void WndProc(ref Message message)
        {
            const int leftButtonDown = 0x0201;
            const int leftButtonDoubleClick = 0x0203;
            if (message.Msg == leftButtonDown || message.Msg == leftButtonDoubleClick)
            {
                var coordinates = unchecked((int)message.LParam.ToInt64());
                var location = new Point(unchecked((short)coordinates), coordinates >> 16);
                // A blank press must not move the native selection to the nearest row.
                if (RowAt(location) < 0) return;
            }
            base.WndProc(ref message);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            var index = RowAt(e.Location);
            if (index < 0) return;
            var row = (WorkspaceRow)Items[index];
            if (e.Button == MouseButtons.Left && row.CanOpen && ActivateRow != null) ActivateRow(row);
            if (e.Button == MouseButtons.Right && OpenRowMenu != null)
            { SelectedIndex = index; OpenRowMenu(row, PointToScreen(e.Location)); }
        }

        private int RowAt(Point location)
        {
            if (!ClientRectangle.Contains(location)) return -1;
            // The native list box returns the nearest item, even below the final row.
            var index = IndexFromPoint(location);
            return index >= 0 && index < Items.Count && GetItemRectangle(index).Contains(location) ? index : -1;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            var row = SelectedItem as WorkspaceRow;
            if (row == null) return;
            if (e.KeyCode == Keys.Enter && row.CanOpen && ActivateRow != null)
            { e.Handled = true; e.SuppressKeyPress = true; ActivateRow(row); }
            if ((e.KeyCode == Keys.Apps || e.Shift && e.KeyCode == Keys.F10) && OpenRowMenu != null)
            { e.Handled = true; OpenRowMenu(row, PointToScreen(new Point(8, GetItemRectangle(SelectedIndex).Bottom))); }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                foreach (var photo in photos.Values) if (photo != null) photo.Dispose();
                tooltip.Dispose();
                paintBuffers.Dispose();
                strong.Dispose();
                secondary.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
