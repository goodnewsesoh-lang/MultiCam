using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MultiCam
{
    public enum AppMode { Studio, Dashboard, Real }

    public struct ModeBarItem
    {
        public AppMode Mode;
        public string Label;
        public ModeBarItem(AppMode mode, string label) { Mode = mode; Label = label; }
    }

    /// <summary>A thin strip across the top letting the user switch between modes. Which modes it
    /// offers is passed in by whoever hosts it, so the public build and the personal build can each
    /// show only the modes that belong to them.</summary>
    public class ModeBar : Control
    {
        class Hit { public Rectangle Area; public Action Click; }

        readonly List<Hit> hits = new List<Hit>();
        readonly Font bold = new Font("Segoe UI", 10f, FontStyle.Bold);
        readonly ModeBarItem[] items;
        public AppMode Mode { get; private set; }
        public event Action<AppMode> ModeChanged;

        public ModeBar(params ModeBarItem[] modes)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Theme.Background;
            Height = 44;
            items = modes;
        }

        public void SetMode(AppMode mode)
        {
            Mode = mode;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            var hit = hits.FindLast(h => h.Area.Contains(e.Location));
            if (hit != null) hit.Click();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            Cursor = hits.Exists(h => h.Area.Contains(e.Location)) ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            hits.Clear();
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Background);

            int x = 16, y = 6, h = Height - 12;
            foreach (var item in items)
            {
                int width = (int)g.MeasureString(item.Label, bold).Width + 28;
                var box = new Rectangle(x, y, width, h);
                bool active = Mode == item.Mode;
                using (var brush = new SolidBrush(active ? Theme.Accent : Theme.Panel))
                using (var path = Round(box, 8)) g.FillPath(brush, path);
                using (var brush = new SolidBrush(active ? Color.White : Theme.Muted))
                using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(item.Label, bold, brush, box, format);
                var chosen = item.Mode;
                hits.Add(new Hit { Area = box, Click = () => { if (ModeChanged != null) ModeChanged(chosen); } });
                x += width + 10;
            }

            using (var pen = new Pen(Theme.Line)) g.DrawLine(pen, 0, Height - 1, Width, Height - 1);
        }

        static GraphicsPath Round(Rectangle r, int radius)
        {
            int d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
