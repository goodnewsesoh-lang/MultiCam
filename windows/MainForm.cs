using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MultiCam
{
    public class MainForm : Form
    {
        const int WM_HOTKEY = 0x0312;
        const uint MOD_ALT = 1, MOD_CONTROL = 2;

        [DllImport("user32.dll")]
        static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

        [DllImport("user32.dll")]
        static extern bool UnregisterHotKey(IntPtr window, int id);

        readonly Studio studio;
        readonly Settings settings;
        readonly Canvas canvas;
        readonly Timer refresh = new Timer();

        public MainForm(Studio studio, Settings settings)
        {
            this.studio = studio;
            this.settings = settings;
            Text = "MultiCam";
            BackColor = Theme.Background;
            ClientSize = new Size(1180, 720);
            MinimumSize = new Size(960, 600);
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;
            TopMost = settings.OnTop;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }

            canvas = new Canvas(studio, settings) { Dock = DockStyle.Fill };
            Controls.Add(canvas);

            refresh.Interval = 80;
            refresh.Tick += delegate { if (WindowState != FormWindowState.Minimized) canvas.Invalidate(); };
            refresh.Start();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            WindowState = FormWindowState.Maximized;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // Ctrl+Alt+number works even while EasyWorship is in front.
            for (int i = 0; i <= 9; i++) RegisterHotKey(Handle, i, MOD_CONTROL | MOD_ALT, (uint)(Keys.D0 + i));
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            for (int i = 0; i <= 9; i++) UnregisterHotKey(Handle, i);
            base.OnHandleDestroyed(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY) Number(m.WParam.ToInt32());
            base.WndProc(ref m);
        }

        void Number(int n)
        {
            if (n == 0) studio.ToggleBlack();
            else studio.Select(studio.BySlot(n));
            canvas.Invalidate();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData >= Keys.D0 && keyData <= Keys.D9) { Number(keyData - Keys.D0); return true; }
            if (keyData >= Keys.NumPad0 && keyData <= Keys.NumPad9) { Number(keyData - Keys.NumPad0); return true; }
            if (keyData == Keys.B) { Number(0); return true; }
            if (keyData == Keys.F) { canvas.ToggleFade(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing && studio.ReceiverConnected &&
                MessageBox.Show(this, "EasyWorship is using the camera. Close MultiCam anyway?", "MultiCam",
                                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                e.Cancel = true;
            else
                refresh.Stop();
            base.OnFormClosing(e);
        }
    }

    static class Theme
    {
        public static readonly Color Background = Color.FromArgb(14, 16, 22);
        public static readonly Color Panel = Color.FromArgb(24, 28, 38);
        public static readonly Color PanelHover = Color.FromArgb(36, 42, 56);
        public static readonly Color Line = Color.FromArgb(48, 55, 72);
        public static readonly Color Text = Color.FromArgb(236, 239, 245);
        public static readonly Color Muted = Color.FromArgb(139, 149, 170);
        public static readonly Color Live = Color.FromArgb(239, 56, 74);
        public static readonly Color Good = Color.FromArgb(46, 204, 133);
        public static readonly Color Warn = Color.FromArgb(245, 176, 54);
        public static readonly Color Accent = Color.FromArgb(76, 125, 255);
    }

    /// <summary>The whole screen is drawn here: header, program monitor, multiview and buttons.</summary>
    public class Canvas : Control
    {
        class Hit
        {
            public Rectangle Area;
            public Action Click;
            public Phone Phone;
        }

        readonly Studio studio;
        readonly Settings settings;
        readonly List<Hit> hits = new List<Hit>();
        Point mouse = new Point(-1, -1);
        List<PhoneServer.LocalAddress> addresses = new List<PhoneServer.LocalAddress>();
        DateTime addressesRead = DateTime.MinValue;

        readonly Font title = new Font("Segoe UI", 17f, FontStyle.Bold);
        readonly Font big = new Font("Segoe UI", 13f, FontStyle.Bold);
        readonly Font normal = new Font("Segoe UI", 10f);
        readonly Font bold = new Font("Segoe UI", 10f, FontStyle.Bold);
        readonly Font small = new Font("Segoe UI", 8.5f);
        readonly Font number = new Font("Segoe UI", 15f, FontStyle.Bold);

        public Canvas(Studio studio, Settings settings)
        {
            this.studio = studio;
            this.settings = settings;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        public void ToggleFade()
        {
            studio.Fade = !studio.Fade;
            settings.Fade = studio.Fade;
            settings.Save();
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            mouse = e.Location;
            Cursor = hits.Exists(h => h.Area.Contains(mouse)) ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            mouse = new Point(-1, -1);
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            var hit = hits.FindLast(h => h.Area.Contains(e.Location));
            if (hit == null) return;
            if (e.Button == MouseButtons.Left && hit.Click != null) hit.Click();
            if (e.Button == MouseButtons.Right && hit.Phone != null) Menu(hit.Phone, e.Location);
            Invalidate();
        }

        void Menu(Phone phone, Point at)
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("Put on air", null, delegate { studio.Select(phone); });
            var remove = menu.Items.Add("Remove from list", null, delegate { studio.Remove(phone); });
            remove.Enabled = !phone.Online;
            menu.Show(this, at);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Render(e.Graphics, ClientSize);
        }

        public void Render(Graphics g, Size size)
        {
            hits.Clear();
            g.Clear(Theme.Background);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.InterpolationMode = InterpolationMode.Low;
            g.PixelOffsetMode = PixelOffsetMode.Half;

            var phones = studio.Phones();
            DrawHeader(g, size, phones);

            const int top = 72, bottom = 84, pad = 16;
            int bodyHeight = size.Height - top - bottom;
            int programWidth = (int)(size.Width * 0.58);
            DrawProgram(g, new Rectangle(pad, top, programWidth - pad, bodyHeight));
            DrawCameras(g, new Rectangle(programWidth + pad, top, size.Width - programWidth - pad * 2, bodyHeight), phones);
            DrawButtons(g, new Rectangle(pad, size.Height - bottom + 16, size.Width - pad * 2, bottom - 32));
        }

        void DrawHeader(Graphics g, Size size, List<Phone> phones)
        {
            // logo: a small multiview with one camera on air
            for (int i = 0; i < 4; i++)
                Fill(g, new Rectangle(18 + (i % 2) * 15, 18 + (i / 2) * 15, 13, 13), 3, i == 1 ? Theme.Live : Theme.Accent);
            DrawText(g, "MultiCam", title, Theme.Text, new Rectangle(58, 12, 180, 42), StringAlignment.Near);

            if ((DateTime.Now - addressesRead).TotalSeconds > 3)
            {
                addresses = PhoneServer.LocalAddresses();
                addressesRead = DateTime.Now;
            }
            string address = addresses.Count == 0 ? "not connected to a network" : addresses[0].Address.ToString();
            if (addresses.Count > 1) address += "   or   " + addresses[1].Address;
            DrawText(g, "LAPTOP ADDRESS", small, Theme.Muted, new Rectangle(240, 10, 420, 18), StringAlignment.Near);
            DrawText(g, address, big, Theme.Text, new Rectangle(240, 28, 440, 28), StringAlignment.Near);

            string camera = !studio.CameraRunning ? "Camera output is off"
                          : studio.ReceiverConnected ? "EasyWorship connected" : "Waiting for EasyWorship";
            Color color = !studio.CameraRunning ? Theme.Live : studio.ReceiverConnected ? Theme.Good : Theme.Warn;
            Chip(g, new Rectangle(size.Width - 226, 18, 210, 34), camera, color);
            int online = phones.FindAll(p => p.Online).Count;
            Chip(g, new Rectangle(size.Width - 362, 18, 124, 34), online + (online == 1 ? " camera" : " cameras"),
                 online > 0 ? Theme.Good : Theme.Muted);
        }

        void DrawProgram(Graphics g, Rectangle area)
        {
            var program = studio.Program;
            bool black = studio.Black;
            Fill(g, area, 10, Theme.Panel);

            string caption;
            if (black) caption = "BLACK SCREEN";
            else if (program == null) caption = "NOTHING ON AIR  -  click a camera";
            else if (!program.Online) caption = "CAMERA " + program.Slot + " LOST  -  holding last picture";
            else caption = "ON AIR  -  " + program.Slot + "  " + program.Name;
            Color color = program != null && !black ? (program.Online ? Theme.Live : Theme.Warn) : Theme.Muted;
            Dot(g, area.X + 16, area.Y + 16, color);
            DrawText(g, caption, big, Theme.Text, new Rectangle(area.X + 34, area.Y + 6, area.Width - 44, 30), StringAlignment.Near);

            var inner = new Rectangle(area.X + 12, area.Y + 44, area.Width - 24, area.Height - 56);
            var picture = Phone.Fit(new Size(studio.Width, studio.Height), inner);
            studio.DrawOutput(g, picture);
            if (program != null && !black)
                using (var pen = new Pen(color, 3)) g.DrawRectangle(pen, picture);
        }

        void DrawCameras(Graphics g, Rectangle area, List<Phone> phones)
        {
            if (phones.Count == 0)
            {
                Fill(g, area, 10, Theme.Panel);
                var inner = Rectangle.Inflate(area, -24, -24);
                DrawText(g, "Add your first camera", big, Theme.Text, new Rectangle(inner.X, inner.Y, inner.Width, 30), StringAlignment.Near);
                string[] steps = {
                    "1.  Connect this laptop and the phones to the same Wi-Fi or hotspot.",
                    "2.  Open MultiCam Camera on a phone.",
                    "3.  The phone appears here. Click it to put it on air.",
                    "If a phone keeps searching, tap Settings on it and type the laptop address shown at the top." };
                int y = inner.Y + 46;
                foreach (var step in steps)
                {
                    var box = new Rectangle(inner.X, y, inner.Width, 48);
                    using (var brush = new SolidBrush(Theme.Muted)) g.DrawString(step, normal, brush, box);
                    y += 54;
                }
                return;
            }

            int columns = phones.Count <= 2 ? 1 : phones.Count <= 8 ? 2 : 3;
            int rows = Math.Max((phones.Count + columns - 1) / columns, columns == 1 ? 2 : 3);
            int gap = 10;
            int w = (area.Width - gap * (columns - 1)) / columns;
            int h = (area.Height - gap * (rows - 1)) / rows;
            var program = studio.Program;

            for (int i = 0; i < phones.Count; i++)
            {
                var phone = phones[i];
                var tile = new Rectangle(area.X + (i % columns) * (w + gap), area.Y + (i / columns) * (h + gap), w, h);
                bool onAir = phone == program && !studio.Black;
                Fill(g, tile, 8, tile.Contains(mouse) ? Theme.PanelHover : Theme.Panel);

                var picture = new Rectangle(tile.X + 4, tile.Y + 4, tile.Width - 8, tile.Height - 34);
                if (!phone.Draw(g, picture))
                    DrawText(g, "Starting...", normal, Theme.Muted, picture, StringAlignment.Center);
                if (!phone.Online)
                {
                    using (var shade = new SolidBrush(Color.FromArgb(180, 10, 12, 18))) g.FillRectangle(shade, picture);
                    DrawText(g, "Reconnecting...", bold, Theme.Warn, picture, StringAlignment.Center);
                }

                var badge = new Rectangle(tile.X + 10, tile.Y + 10, 34, 34);
                Fill(g, badge, 7, onAir ? Theme.Live : Color.FromArgb(200, 14, 16, 22));
                DrawText(g, phone.Slot.ToString(), number, Color.White, badge, StringAlignment.Center);

                var label = new Rectangle(tile.X + 10, tile.Bottom - 28, tile.Width - 90, 24);
                DrawText(g, phone.Name, bold, Theme.Text, label, StringAlignment.Near);
                DrawText(g, onAir ? "ON AIR" : phone.Online ? Math.Round(phone.Fps) + " fps" : "offline", small,
                     onAir ? Theme.Live : Theme.Muted, new Rectangle(tile.Right - 80, label.Y, 70, 24), StringAlignment.Far);

                if (phone == program)
                    using (var pen = new Pen(onAir ? Theme.Live : Theme.Muted, 3))
                    using (var path = Round(tile, 8)) g.DrawPath(pen, path);

                var selected = phone;
                hits.Add(new Hit { Area = tile, Phone = phone, Click = () => studio.Select(selected) });
            }
        }

        void DrawButtons(Graphics g, Rectangle area)
        {
            int x = area.X;
            x = DrawButton(g, x, area, 130, studio.Black ? "SHOW CAMERA" : "BLACK  (0)", studio.Black ? Theme.Live : Theme.Panel, studio.ToggleBlack);
            x = DrawButton(g, x, area, 140, studio.Fade ? "Switch: Fade" : "Switch: Cut", Theme.Panel, ToggleFade);
            x += 18;
            x = DrawButton(g, x, area, 120, "Flip camera", Theme.Panel, () => studio.CommandProgram('S'));
            x = DrawButton(g, x, area, 90, "Zoom  -", Theme.Panel, () => studio.CommandProgram('-'));
            x = DrawButton(g, x, area, 90, "Zoom  +", Theme.Panel, () => studio.CommandProgram('+'));

            int right = area.Right;
            right -= 170;
            DrawButton(g, right, area, 170, "Output: " + settings.Width + " x " + settings.Height, Theme.Panel, ChangeSize);
            if (right - 140 > x)
            {
                right -= 140;
                DrawButton(g, right, area, 130, settings.OnTop ? "On top: Yes" : "On top: No", Theme.Panel, delegate
                {
                    settings.OnTop = !settings.OnTop;
                    settings.Save();
                    var form = FindForm();
                    if (form != null) form.TopMost = settings.OnTop;
                });
            }
        }

        void ChangeSize()
        {
            bool larger = settings.Width == 640;
            var next = larger ? "1024 x 768" : "640 x 480";
            if (MessageBox.Show(FindForm(), "Change the output to " + next + "?\n\nIt applies after you close and open MultiCam, then EasyWorship. " +
                                (larger ? "The larger size uses more of the laptop's power." : ""),
                                "MultiCam", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            settings.Width = larger ? 1024 : 640;
            settings.Height = larger ? 768 : 480;
            settings.Save();
        }

        int DrawButton(Graphics g, int x, Rectangle area, int width, string label, Color color, Action click)
        {
            var box = new Rectangle(x, area.Y, width, area.Height);
            Fill(g, box, 8, box.Contains(mouse) && color == Theme.Panel ? Theme.PanelHover : color);
            using (var pen = new Pen(Theme.Line))
            using (var path = Round(box, 8)) g.DrawPath(pen, path);
            DrawText(g, label, bold, Theme.Text, box, StringAlignment.Center);
            hits.Add(new Hit { Area = box, Click = click });
            return x + width + 10;
        }

        void Chip(Graphics g, Rectangle box, string label, Color color)
        {
            Fill(g, box, 17, Theme.Panel);
            Dot(g, box.X + 14, box.Y + 12, color);
            DrawText(g, label, normal, Theme.Text, new Rectangle(box.X + 30, box.Y, box.Width - 36, box.Height), StringAlignment.Near);
        }

        static void Dot(Graphics g, int x, int y, Color color)
        {
            using (var brush = new SolidBrush(color)) g.FillEllipse(brush, x, y, 10, 10);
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

        static void Fill(Graphics g, Rectangle r, int radius, Color color)
        {
            using (var brush = new SolidBrush(color))
            using (var path = Round(r, radius)) g.FillPath(brush, path);
        }

        static void DrawText(Graphics g, string text, Font font, Color color, Rectangle box, StringAlignment align)
        {
            using (var brush = new SolidBrush(color))
            using (var format = new StringFormat())
            {
                format.Alignment = align;
                format.LineAlignment = StringAlignment.Center;
                format.Trimming = StringTrimming.EllipsisCharacter;
                format.FormatFlags = StringFormatFlags.NoWrap;
                g.DrawString(text, font, brush, box, format);
            }
        }
    }
}
