using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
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
        readonly Recorder recorder;
        readonly Canvas canvas;
        readonly FakeDashboard dashboard;
        readonly RealViewer realViewer;
        readonly ModeBar modeBar;
        readonly Panel content = new Panel { Dock = DockStyle.Fill };
        readonly Timer refresh = new Timer();

        public MainForm(Studio studio, Settings settings, Recorder recorder)
        {
            this.studio = studio;
            this.settings = settings;
            this.recorder = recorder;
            Text = "MultiCam";
            BackColor = Theme.Background;
            ClientSize = new Size(1180, 720);
            MinimumSize = new Size(1000, 600);
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;
            TopMost = settings.OnTop;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }

            canvas = new Canvas(studio, settings, recorder) { Dock = DockStyle.Fill };
            dashboard = new FakeDashboard { Dock = DockStyle.Fill, Visible = false };
            realViewer = new RealViewer(settings) { Dock = DockStyle.Fill, Visible = false };
            content.Controls.Add(realViewer);
            content.Controls.Add(dashboard);
            content.Controls.Add(canvas);

            modeBar = new ModeBar { Dock = DockStyle.Top };
            modeBar.ModeChanged += SwitchMode;
            modeBar.SetMode(AppMode.Studio);

            Controls.Add(content);
            Controls.Add(modeBar);

            refresh.Interval = 80;
            refresh.Tick += delegate
            {
                if (WindowState == FormWindowState.Minimized) return;
                if (modeBar.Mode == AppMode.Studio) canvas.Invalidate();
            };
            refresh.Start();
        }

        void SwitchMode(AppMode mode)
        {
            if (mode == AppMode.Real && modeBar.Mode != AppMode.Real)
            {
                if (!PasswordGate.Unlock(this, settings)) return;
            }
            canvas.Visible = mode == AppMode.Studio;
            dashboard.Visible = mode == AppMode.Dashboard;
            realViewer.Visible = mode == AppMode.Real;
            modeBar.SetMode(mode);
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
            // These shortcuts drive the Studio canvas only; leave plain typing alone in the other two modes.
            if (modeBar.Mode != AppMode.Studio) return base.ProcessCmdKey(ref msg, keyData);
            // While a message is being typed, the keys belong to the text box.
            if (canvas.TypingInBox) return base.ProcessCmdKey(ref msg, keyData);
            if (keyData >= Keys.D0 && keyData <= Keys.D9) { Number(keyData - Keys.D0); return true; }
            if (keyData >= Keys.NumPad0 && keyData <= Keys.NumPad9) { Number(keyData - Keys.NumPad0); return true; }
            if (keyData == Keys.B) { Number(0); return true; }
            if (keyData == Keys.F) { canvas.ToggleFade(); return true; }
            if (keyData == Keys.L) { canvas.ToggleLogo(); return true; }
            if (keyData == Keys.H) { canvas.Layers().ToggleLyrics(); return true; }
            if (keyData == Keys.T) { canvas.Layers().ToggleLower(); return true; }
            if (keyData == Keys.Right || keyData == Keys.Down || keyData == Keys.PageDown) { if (canvas.Step(1)) return true; }
            if (keyData == Keys.Left || keyData == Keys.Up || keyData == Keys.PageUp) { if (canvas.Step(-1)) return true; }
            if (keyData == Keys.S) { canvas.TakeSnapshot(null); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                if (recorder.Running &&
                    MessageBox.Show(this, "Recording is running. Stop recording and close MultiCam?", "MultiCam",
                                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    e.Cancel = true;
                else if (studio.ReceiverConnected &&
                    MessageBox.Show(this, "EasyWorship is using the camera. Close MultiCam anyway?", "MultiCam",
                                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    e.Cancel = true;
            }
            if (!e.Cancel)
            {
                refresh.Stop();
                Cursor = Cursors.WaitCursor;
                recorder.StopAndWait(20000);    // finishes the video file so that it can be played
            }
            base.OnFormClosing(e);
        }
    }

    static class Theme
    {
        public static readonly Color Background = Color.FromArgb(14, 16, 22);
        public static readonly Color Panel = Color.FromArgb(24, 28, 38);
        public static readonly Color PanelHover = Color.FromArgb(36, 42, 56);
        public static readonly Color Chip = Color.FromArgb(40, 46, 62);
        public static readonly Color Line = Color.FromArgb(48, 55, 72);
        public static readonly Color Text = Color.FromArgb(236, 239, 245);
        public static readonly Color Muted = Color.FromArgb(139, 149, 170);
        public static readonly Color Live = Color.FromArgb(239, 56, 74);
        public static readonly Color Good = Color.FromArgb(46, 204, 133);
        public static readonly Color Warn = Color.FromArgb(245, 176, 54);
        public static readonly Color Accent = Color.FromArgb(76, 125, 255);
    }

    /// <summary>The whole screen is drawn here: header, program monitor, multiview, side panel and buttons.</summary>
    public partial class Canvas : Control
    {
        enum Tab { Messages, Picture, Record, Logo, Lyrics, Lower, Sermon, Bible, Timer, Slides }

        class Hit
        {
            public Rectangle Area;
            public Action Click;
            public Phone Phone;
            public Action<int> Drag;
            public Action<Point> DragPoint;
            public Action DragEnd;
            public Action<Point> Right;
        }

        /// <summary>Lays out small buttons left to right and starts a new row when one does not fit.</summary>
        class Flow
        {
            public int X, Y, Left, Right;
            public const int RowHeight = 30, Gap = 8;

            public Flow(int left, int top, int width)
            {
                Left = X = left;
                Y = top;
                Right = left + width;
            }

            public Rectangle Next(int width)
            {
                if (X > Left && X + width > Right) { X = Left; Y += RowHeight + Gap; }
                var r = new Rectangle(X, Y, Math.Min(width, Right - Left), RowHeight);
                X += width + Gap;
                return r;
            }

            public int Bottom { get { return Y + RowHeight; } }
        }

        readonly Studio studio;
        readonly Settings settings;
        readonly Recorder recorder;
        readonly List<Hit> hits = new List<Hit>();
        readonly TextBox input;
        readonly Stopwatch dragClock = Stopwatch.StartNew();
        Hit dragging;
        Point mouse = new Point(-1, -1);
        Tab tab = Tab.Messages;
        int sendSlot;       // 0 means all cameras
        int pictureSlot;    // 0 means the camera that is on air
        List<PhoneServer.LocalAddress> addresses = new List<PhoneServer.LocalAddress>();
        DateTime addressesRead = DateTime.MinValue;

        Rectangle programRect, camsRect, panelRect, barRect;

        readonly Font title = new Font("Segoe UI", 17f, FontStyle.Bold);
        readonly Font big = new Font("Segoe UI", 13f, FontStyle.Bold);
        readonly Font normal = new Font("Segoe UI", 10f);
        readonly Font bold = new Font("Segoe UI", 10f, FontStyle.Bold);
        readonly Font small = new Font("Segoe UI", 8.5f);
        readonly Font smallBold = new Font("Segoe UI", 8.5f, FontStyle.Bold);
        readonly Font number = new Font("Segoe UI", 15f, FontStyle.Bold);

        public Canvas(Studio studio, Settings settings, Recorder recorder)
        {
            this.studio = studio;
            this.settings = settings;
            this.recorder = recorder;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);

            input = new TextBox
            {
                BorderStyle = BorderStyle.None,
                BackColor = Color.FromArgb(10, 12, 18),
                ForeColor = Theme.Text,
                Font = new Font("Segoe UI", 11f),
                MaxLength = MessageCenter.MaxLength,
                Visible = false
            };
            input.KeyDown += delegate (object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    SendTyped();
                }
                else if (e.KeyCode == Keys.Escape)
                {
                    e.SuppressKeyPress = true;
                    input.Clear();
                    Focus();
                }
            };
            Controls.Add(input);
            InitGraphicsTabs();
        }

        public bool TypingInBox { get { return (input.Visible && input.Focused) || TypingInGraphicsBox; } }

        public void ToggleFade()
        {
            if (studio.Transition != 0) { lastTransition = studio.Transition; studio.Transition = 0; }
            else studio.Transition = lastTransition == 0 ? 1 : lastTransition;
            settings.Transition = studio.Transition;
            settings.Fade = studio.Transition != 0;
            settings.Save();
            Invalidate();
        }

        // ---------------------------------------------------------------- mouse

        protected override void OnMouseMove(MouseEventArgs e)
        {
            mouse = e.Location;
            if (dragging != null && dragging.Drag != null) dragging.Drag(e.X);
            if (dragging != null && dragging.DragPoint != null) dragging.DragPoint(e.Location);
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
            Focus();    // so that the number keys switch cameras again after typing
            var hit = hits.FindLast(h => h.Area.Contains(e.Location));
            if (hit == null) return;
            if (e.Button == MouseButtons.Left)
            {
                if (hit.Drag != null || hit.DragPoint != null)
                {
                    dragging = hit;
                    if (hit.Drag != null) hit.Drag(e.X);
                    if (hit.DragPoint != null) hit.DragPoint(e.Location);
                }
                else if (hit.Click != null) hit.Click();
            }
            if (e.Button == MouseButtons.Right)
            {
                if (hit.Right != null) hit.Right(e.Location);
                else if (hit.Phone != null) PhoneMenu(hit.Phone, e.Location);
            }
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (dragging != null)
            {
                var done = dragging;
                dragging = null;
                if (done.DragEnd != null) done.DragEnd();
                Invalidate();
            }
            base.OnMouseUp(e);
        }

        void PhoneMenu(Phone phone, Point at)
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("Put on air", null, delegate { studio.Select(phone); });
            var snap = menu.Items.Add("Snapshot this camera", null, delegate { TakeSnapshot(phone); });
            snap.Enabled = phone.HasFrame;
            var photo = menu.Items.Add("Take a photo on this phone", null, delegate { studio.TakePhotoOn(phone); });
            photo.Enabled = phone.Link != null && phone.Link.Version >= 3;
            menu.Items.Add("Send a message", null, delegate { sendSlot = phone.Slot; SetTab(Tab.Messages); FocusInput(); });
            menu.Items.Add("Rename this camera...", null, delegate { RenameCamera(phone); });
            menu.Items.Add("Adjust picture", null, delegate { pictureSlot = phone.Slot; SetTab(Tab.Picture); });
            var remove = menu.Items.Add("Remove from list", null, delegate { studio.Remove(phone); });
            remove.Enabled = !phone.Online;
            menu.Show(this, at);
        }

        void FocusInput()
        {
            Invalidate();
            Update();      // draws the panel, which also shows the text box
            if (input.Visible) input.Focus();
        }

        void SetTab(Tab next)
        {
            tab = next;
            if (next != Tab.Messages)
            {
                input.Visible = false;
                Focus();
            }
            Invalidate();
        }

        // ---------------------------------------------------------------- actions

        void SendTyped()
        {
            SendNow(input.Text);
            input.Clear();
        }

        void SendNow(string text)
        {
            Phone target = sendSlot == 0 ? null : studio.BySlot(sendSlot);
            if (sendSlot != 0 && target == null) return;
            studio.Messages.Send(target, text);
            Invalidate();
        }

        string notice = "";
        bool noticeBad;
        DateTime noticeAt = DateTime.MinValue;
        DateTime flashAt = DateTime.MinValue;
        public string SnapshotFolder = Snapshots.DefaultFolder;

        /// <summary>phone null means the picture that is on air.</summary>
        public void TakeSnapshot(Phone phone)
        {
            try
            {
                string path = Snapshots.Save(studio, phone, SnapshotFolder);
                notice = "Snapshot saved: " + Path.GetFileName(path);
                noticeBad = false;
                flashAt = DateTime.Now;
            }
            catch (Exception e)
            {
                notice = "Snapshot failed: " + e.Message;
                noticeBad = true;
            }
            noticeAt = DateTime.Now;
            Invalidate();
        }

        void OpenSnapshotFolder()
        {
            try
            {
                Directory.CreateDirectory(SnapshotFolder);
                Process.Start("explorer.exe", "\"" + SnapshotFolder + "\"");
            }
            catch (Exception) { }
        }

        void ToggleRecording()
        {
            if (recorder.Running) recorder.Stop();
            else recorder.Start();
            Invalidate();
        }

        void ChangeSize()
        {
            bool larger = settings.Width == 640;
            var next = larger ? "1024 x 768" : "640 x 480";
            if (MessageBox.Show(FindForm(), "Change the output to " + next + "?\n\nIt applies after you close and open MultiCam, then EasyWorship. " +
                                (larger ? "The larger size uses more of the laptop's power and makes bigger recordings." : ""),
                                "MultiCam", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            settings.Width = larger ? 1024 : 640;
            settings.Height = larger ? 768 : 480;
            settings.Save();
        }

        // ---------------------------------------------------------------- drawing

        protected override void OnPaint(PaintEventArgs e)
        {
            Render(e.Graphics, ClientSize);
        }

        void ComputeLayout(Size size)
        {
            const int top = 72, bottom = 84, pad = 16, gap = 12;
            int bodyHeight = size.Height - top - bottom;
            int programWidth = (int)(size.Width * 0.37) - pad;
            int camsWidth = (int)(size.Width * 0.25);
            programRect = new Rectangle(pad, top, programWidth, bodyHeight);
            camsRect = new Rectangle(programRect.Right + gap, top, camsWidth, bodyHeight);
            panelRect = new Rectangle(camsRect.Right + gap, top, size.Width - camsRect.Right - gap - pad, bodyHeight);
            barRect = new Rectangle(pad, size.Height - bottom + 16, size.Width - pad * 2, bottom - 32);
        }

        public void Render(Graphics g, Size size)
        {
            hits.Clear();
            scrollers.Clear();
            g.Clear(Theme.Background);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.InterpolationMode = InterpolationMode.Low;
            g.PixelOffsetMode = PixelOffsetMode.Half;

            ComputeLayout(size);
            var phones = studio.Phones();
            DrawHeader(g, size, phones);
            DrawProgram(g, programRect);
            DrawCameras(g, camsRect, phones);
            DrawPanel(g, panelRect, phones);
            DrawButtons(g, barRect);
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
            DrawPill(g, new Rectangle(size.Width - 226, 18, 210, 34), camera, color);
            int online = phones.FindAll(p => p.Online).Count;
            DrawPill(g, new Rectangle(size.Width - 362, 18, 124, 34), online + (online == 1 ? " camera" : " cameras"),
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

            double flash = (DateTime.Now - flashAt).TotalMilliseconds;
            if (flash >= 0 && flash < 250)
                using (var brush = new SolidBrush(Color.FromArgb((int)(150 * (1 - flash / 250)), Color.White)))
                    g.FillRectangle(brush, picture);

            if ((DateTime.Now - noticeAt).TotalSeconds < 6 && notice.Length > 0)
            {
                var bar = new Rectangle(picture.X, picture.Bottom - 34, picture.Width, 34);
                using (var brush = new SolidBrush(Color.FromArgb(210, 10, 12, 18))) g.FillRectangle(brush, bar);
                int link = noticeBad ? 0 : 110;
                DrawText(g, notice, normal, noticeBad ? Theme.Warn : Theme.Good,
                         new Rectangle(bar.X + 10, bar.Y, bar.Width - 20 - link, bar.Height), StringAlignment.Near);
                if (link > 0)
                {
                    var open = new Rectangle(bar.Right - link - 6, bar.Y + 4, link, bar.Height - 8);
                    Fill(g, open, 6, Theme.Chip);
                    DrawText(g, "Open folder", normal, Theme.Text, open, StringAlignment.Center);
                    hits.Add(new Hit { Area = open, Click = OpenSnapshotFolder });
                }
            }
        }

        void DrawCameras(Graphics g, Rectangle area, List<Phone> phones)
        {
            if (phones.Count == 0)
            {
                Fill(g, area, 10, Theme.Panel);
                var inner = Rectangle.Inflate(area, -20, -20);
                DrawText(g, "Add your first camera", big, Theme.Text, new Rectangle(inner.X, inner.Y, inner.Width, 30), StringAlignment.Near);
                string[] steps = {
                    "1.  Connect this laptop and the phones to the same Wi-Fi or hotspot.",
                    "2.  Open MultiCam Camera on a phone.",
                    "3.  The phone appears here. Click it to put it on air.",
                    "If a phone keeps searching, tap Settings on it and type the laptop address shown at the top." };
                int y = inner.Y + 46;
                foreach (var step in steps)
                {
                    Paragraph(g, step, normal, Theme.Muted, new Rectangle(inner.X, y, inner.Width, 64));
                    y += 70;
                }
                return;
            }

            int columns = phones.Count <= 3 ? 1 : phones.Count <= 8 ? 2 : 3;
            int rows = Math.Max((phones.Count + columns - 1) / columns, columns == 1 ? 3 : 4);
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

                if (phone.Online) DrawStatus(g, phone, picture);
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

        /// <summary>Battery and Wi-Fi of the phone, small, in the top right corner of its picture.</summary>
        void DrawStatus(Graphics g, Phone phone, Rectangle picture)
        {
            int battery = phone.Battery, bars = phone.WifiBars;
            if (battery > 100 && bars > 4) return;
            bool charging = phone.Charging;
            Color batteryColor = charging ? Theme.Good : battery <= 10 ? Theme.Live : battery <= 20 ? Theme.Warn : Color.White;
            Color wifiColor = bars <= 1 ? (bars == 0 ? Theme.Live : Theme.Warn) : Color.White;
            string text = battery <= 100 ? (charging ? "+" : "") + battery + "%" : "";
            int width = (text.Length > 0 ? 50 : 0) + (bars <= 4 ? 30 : 0) + 12;
            var box = new Rectangle(picture.Right - width - 6, picture.Y + 6, width, 24);
            Fill(g, box, 6, Color.FromArgb(190, 14, 16, 22));
            int x = box.X + 6;
            if (text.Length > 0)
            {
                DrawText(g, text, smallBold, batteryColor, new Rectangle(x, box.Y, 50, box.Height), StringAlignment.Center);
                x += 50;
            }
            if (bars <= 4)
                for (int i = 0; i < 4; i++)
                {
                    int h = 5 + i * 4;
                    using (var brush = new SolidBrush(i < bars ? wifiColor : Color.FromArgb(90, 255, 255, 255)))
                        g.FillRectangle(brush, x + i * 7, box.Bottom - 5 - h, 5, h);
                }
        }

        // ---------------------------------------------------------------- side panel

        void DrawPanel(Graphics g, Rectangle area, List<Phone> phones)
        {
            Fill(g, area, 10, Theme.Panel);

            // tabs, two rows of five
            string[] names = { "Messages", "Picture", "Record", "Logo", "Lyrics", "Lower", "Sermon", "Bible", "Timer", "Slides" };
            int tabWidth = area.Width / 5;
            for (int i = 0; i < names.Length; i++)
            {
                var box = new Rectangle(area.X + (i % 5) * tabWidth, area.Y + (i / 5) * 32, tabWidth, 32);
                bool active = (int)tab == i;
                DrawText(g, names[i], bold, active ? Theme.Text : Theme.Muted, box, StringAlignment.Center);
                if (active) using (var brush = new SolidBrush(Theme.Accent)) g.FillRectangle(brush, box.X + 14, box.Bottom - 3, box.Width - 28, 3);
                if (i == 2 && recorder.Running) Dot(g, box.X + 10, box.Y + 11, Theme.Live);
                if (i == 4 && studio.Overlays.LyricsVisible) Dot(g, box.X + 10, box.Y + 11, Theme.Good);
                if ((i == 5 || i == 6 || i == 7) && studio.Overlays.LowerVisible && LowerSource == i) Dot(g, box.X + 10, box.Y + 11, Theme.Good);
                if (i == 8 && studio.Overlays.TimerVisible) Dot(g, box.X + 10, box.Y + 11, Theme.Good);
                if (i == 9 && studio.Overlays.SlideVisible) Dot(g, box.X + 10, box.Y + 11, Theme.Good);
                var next = (Tab)i;
                hits.Add(new Hit { Area = box, Click = () => SetTab(next) });
            }
            using (var pen = new Pen(Theme.Line)) g.DrawLine(pen, area.X + 10, area.Y + 66, area.Right - 10, area.Y + 66);

            var body = new Rectangle(area.X + 14, area.Y + 78, area.Width - 28, area.Height - 90);
            BeginBoxes();
            bool messages = tab == Tab.Messages;
            if (messages) DrawMessages(g, body, phones);
            if (tab == Tab.Picture) DrawPicture(g, body, phones);
            if (tab == Tab.Record) DrawRecord(g, body);
            if (tab == Tab.Logo) DrawLogoTab(g, body);
            if (tab == Tab.Lyrics) DrawLyricsTab(g, body);
            if (tab == Tab.Lower) DrawLowerTab(g, body);
            if (tab == Tab.Sermon) DrawSermonTab(g, body);
            if (tab == Tab.Bible) DrawBibleTab(g, body);
            if (tab == Tab.Timer) DrawTimerTab(g, body);
            if (tab == Tab.Slides) DrawSlidesTab(g, body);
            EndBoxes(messages);
        }

        void DrawMessages(Graphics g, Rectangle body, List<Phone> phones)
        {
            int y = body.Y;
            DrawText(g, "SEND TO", smallBold, Theme.Muted, new Rectangle(body.X, y, body.Width, 18), StringAlignment.Near);
            y += 22;

            if (sendSlot != 0 && !phones.Exists(p => p.Slot == sendSlot)) sendSlot = 0;
            var flow = new Flow(body.X, y, body.Width);
            Chip(g, flow, "All cameras", sendSlot == 0, true, () => sendSlot = 0, null);
            foreach (var phone in phones)
            {
                int slot = phone.Slot;
                Chip(g, flow, slot + "  " + Shorten(phone.Name, 14), sendSlot == slot, phone.Online, () => sendSlot = slot, null);
            }
            y = flow.Bottom + 14;

            var box = new Rectangle(body.X, y, body.Width - 88, 40);
            Fill(g, box, 8, Color.FromArgb(10, 12, 18));
            var textBounds = new Rectangle(box.X + 12, box.Y + 9, box.Width - 24, 24);
            if (input.Bounds != textBounds) input.Bounds = textBounds;
            if (!input.Visible) input.Visible = true;
            var sendBox = new Rectangle(box.Right + 8, y, 80, 40);
            Fill(g, sendBox, 8, Theme.Accent);
            DrawText(g, "Send", bold, Color.White, sendBox, StringAlignment.Center);
            hits.Add(new Hit { Area = sendBox, Click = SendTyped });
            y += 54;

            DrawText(g, "QUICK MESSAGES   (right-click one to edit)", smallBold, Theme.Muted, new Rectangle(body.X, y, body.Width, 18), StringAlignment.Near);
            y += 22;
            flow = new Flow(body.X, y, body.Width);
            foreach (var quick in studio.Messages.Quick.ToArray())
            {
                string text = quick;
                Chip(g, flow, text, false, true, () => SendNow(text), pt => QuickMenu(text, pt));
            }
            bool canSave = input.Text.Trim().Length > 0;
            Chip(g, flow, "+ Save typed text", false, canSave, SaveQuick, null);
            y = flow.Bottom + 16;

            DrawText(g, "SENT", smallBold, Theme.Muted, new Rectangle(body.X, y, body.Width, 18), StringAlignment.Near);
            y += 22;
            foreach (var message in studio.Messages.Recent(20))
            {
                if (y + 46 > body.Bottom) break;
                DrawText(g, message.Time.ToString("HH:mm") + "   To " + message.Target + ":   " + message.Text, normal, Theme.Text,
                         new Rectangle(body.X, y, body.Width, 20), StringAlignment.Near);
                int x = body.X + 40;
                if (message.To.Length == 0)
                    DrawText(g, "No camera is connected", small, Theme.Live, new Rectangle(x, y + 20, body.Width - 40, 18), StringAlignment.Near);
                foreach (var d in message.To)
                {
                    string status = d.Status;
                    if (status == "Sending" && (DateTime.Now - message.Time).TotalSeconds > 8) status = "No reply";
                    Color color = status == "Seen" ? Theme.Good
                                : status == "Delivered" ? Theme.Accent
                                : status == "Can't do it" ? Theme.Warn
                                : status == "Sending" ? Theme.Muted : Theme.Live;
                    string label = d.Slot + " " + Shorten(d.Name, 10) + ": " + status;
                    int width = (int)Math.Ceiling(g.MeasureString(label, small).Width) + 6;
                    if (x + width > body.Right) break;
                    DrawText(g, label, small, color, new Rectangle(x, y + 20, width, 18), StringAlignment.Near);
                    x += width + 10;
                }
                y += 46;
            }
        }

        void QuickMenu(string text, Point at)
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("Edit (move to the box)", null, delegate
            {
                studio.Messages.Quick.Remove(text);
                studio.Messages.SaveQuick();
                input.Text = text;
                FocusInput();
                input.SelectionStart = input.Text.Length;
            });
            menu.Items.Add("Remove", null, delegate
            {
                studio.Messages.Quick.Remove(text);
                studio.Messages.SaveQuick();
            });
            menu.Show(this, at);
        }

        void SaveQuick()
        {
            string text = input.Text.Trim();
            if (text.Length == 0 || studio.Messages.Quick.Contains(text)) return;
            studio.Messages.Quick.Add(text);
            studio.Messages.SaveQuick();
        }

        void DrawPicture(Graphics g, Rectangle body, List<Phone> phones)
        {
            if (phones.Count == 0)
            {
                Paragraph(g, "Connect a camera first. Then you can adjust its brightness and colour from here.", normal, Theme.Muted, body);
                return;
            }

            Phone target = pictureSlot != 0 ? phones.Find(p => p.Slot == pictureSlot) : null;
            if (target == null)
            {
                target = studio.Program;
                if (target == null || !phones.Contains(target)) target = phones[0];
            }

            int y = body.Y;
            DrawText(g, "ADJUST CAMERA", smallBold, Theme.Muted, new Rectangle(body.X, y, body.Width, 18), StringAlignment.Near);
            y += 22;
            var flow = new Flow(body.X, y, body.Width);
            foreach (var phone in phones)
            {
                int slot = phone.Slot;
                string label = (phone == studio.Program ? "● " : "") + slot + "  " + Shorten(phone.Name, 14);
                Chip(g, flow, label, phone == target, true, () => pictureSlot = slot, null);
            }
            y = flow.Bottom + 16;

            var link = target.Link;
            bool oldApp = link != null && link.Version < 2;
            if (oldApp)
            {
                Paragraph(g, "This phone has the old app. Install the new MultiCam Camera app on it to use these controls.", normal, Theme.Warn,
                          new Rectangle(body.X, y, body.Width, 60));
                return;
            }

            var profile = studio.Profiles.Get(target.Id);
            bool canBrightness = target.Can(Phone.CapBrightness);

            DrawText(g, "BRIGHTNESS", smallBold, Theme.Muted, new Rectangle(body.X, y, 200, 18), StringAlignment.Near);
            DrawText(g, canBrightness ? (profile.Brightness > 0 ? "+" : "") + profile.Brightness : "not supported by this phone", smallBold,
                     canBrightness ? Theme.Text : Theme.Warn, new Rectangle(body.Right - 220, y, 220, 18), StringAlignment.Far);
            y += 22;
            var track = new Rectangle(body.X + 12, y + 8, body.Width - 24, 6);
            Fill(g, track, 3, Theme.Chip);
            int center = track.X + track.Width / 2;
            int thumbX = track.X + (profile.Brightness + 100) * track.Width / 200;
            if (canBrightness)
            {
                using (var brush = new SolidBrush(Theme.Accent))
                    g.FillRectangle(brush, Math.Min(center, thumbX), track.Y, Math.Abs(thumbX - center), track.Height);
                using (var pen = new Pen(Theme.Muted)) g.DrawLine(pen, center, track.Y - 4, center, track.Bottom + 4);
                using (var brush = new SolidBrush(Color.White)) g.FillEllipse(brush, thumbX - 11, track.Y + 3 - 11, 22, 22);
                var slider = Rectangle.Inflate(track, 14, 14);
                var chosen = target;
                hits.Add(new Hit
                {
                    Area = slider,
                    Drag = x =>
                    {
                        int value = (int)Math.Round((x - track.X) * 200.0 / track.Width) - 100;
                        value = (int)Math.Round(value / 5.0) * 5;
                        if (Math.Abs(value) <= 4) value = 0;
                        value = Settings.Clamp(value, -100, 100);
                        bool send = dragClock.ElapsedMilliseconds > 70;
                        if (send) dragClock.Restart();
                        studio.SetBrightness(chosen, value, false, send);
                    },
                    DragEnd = () => studio.SetBrightness(chosen, studio.Profiles.Get(chosen.Id).Brightness, true)
                });
            }
            y += 38;

            DrawText(g, "COLOUR (WHITE BALANCE)", smallBold, Theme.Muted, new Rectangle(body.X, y, body.Width, 18), StringAlignment.Near);
            y += 22;
            flow = new Flow(body.X, y, body.Width);
            for (int i = 0; i < CameraProfile.WhiteBalanceNames.Length; i++)
            {
                int mode = i;
                var chosen = target;
                Chip(g, flow, CameraProfile.WhiteBalanceNames[i], profile.WhiteBalance == i, target.CanWhiteBalance(i),
                     () => studio.SetWhiteBalance(chosen, mode), null);
            }
            y = flow.Bottom + 16;

            DrawText(g, "LOCKS (stop the picture from changing by itself)", smallBold, Theme.Muted, new Rectangle(body.X, y, body.Width, 18), StringAlignment.Near);
            y += 22;
            flow = new Flow(body.X, y, body.Width);
            var phoneForLocks = target;
            Chip(g, flow, "Brightness", profile.LockExposure, target.Can(Phone.CapExposureLock),
                 () => studio.SetLock(phoneForLocks, 'X', !studio.Profiles.Get(phoneForLocks.Id).LockExposure), null);
            Chip(g, flow, "Colour", profile.LockWhite, target.Can(Phone.CapWhiteLock),
                 () => studio.SetLock(phoneForLocks, 'Y', !studio.Profiles.Get(phoneForLocks.Id).LockWhite), null);
            Chip(g, flow, "Focus", profile.LockFocus, target.Can(Phone.CapFocusLock),
                 () => studio.SetLock(phoneForLocks, 'F', !studio.Profiles.Get(phoneForLocks.Id).LockFocus), null);
            y = flow.Bottom + 16;

            DrawText(g, "PRESETS", smallBold, Theme.Muted, new Rectangle(body.X, y, body.Width, 18), StringAlignment.Near);
            y += 22;
            flow = new Flow(body.X, y, body.Width);
            string[] presets = { "Dark church", "Bright hall", "Stage lights" };
            for (int i = 0; i < presets.Length; i++)
            {
                int preset = i;
                var chosen = target;
                Chip(g, flow, presets[i], false, true, () => studio.ApplyPreset(chosen, preset), null);
            }
            var resetPhone = target;
            Chip(g, flow, "Reset all", false, true, () => studio.ResetProfile(resetPhone), null);
            y = flow.Bottom + 16;

            DrawText(g, "THIS CAMERA", smallBold, Theme.Muted, new Rectangle(body.X, y, body.Width, 18), StringAlignment.Near);
            y += 22;
            flow = new Flow(body.X, y, body.Width);
            var commandPhone = target;
            Chip(g, flow, "Light", false, target.Can(Phone.CapTorch), () => studio.ToggleTorch(commandPhone), null);
            Chip(g, flow, "Flip", false, true, () => studio.CommandPhone(commandPhone, 'S'), null);
            Chip(g, flow, "Zoom -", false, target.Can(Phone.CapZoom), () => studio.CommandPhone(commandPhone, '-'), null);
            Chip(g, flow, "Zoom +", false, target.Can(Phone.CapZoom), () => studio.CommandPhone(commandPhone, '+'), null);
            y = flow.Bottom + 14;

            if (!oldApp && link != null && link.Version >= 3 || target.Online == false)
            {
                DrawText(g, "CAMERAMAN'S OWN CONTROLS", smallBold, Theme.Muted, new Rectangle(body.X, y, body.Width, 18), StringAlignment.Near);
                y += 22;
                flow = new Flow(body.X, y, body.Width);
                bool locked = profile.Locked;
                Chip(g, flow, locked ? "Locked by laptop" : "Cameraman can adjust", locked, true, () => studio.SetLocked(commandPhone, !commandPhone_locked(commandPhone)), null);
                Chip(g, flow, "Take a photo", false, link != null && link.Version >= 3, () => studio.TakePhotoOn(commandPhone), null);
                y = flow.Bottom + 14;
            }

            if (y + 40 < body.Bottom)
                Paragraph(g, target.Online
                    ? "Settings are saved for each phone. Greyed buttons are not supported by that phone."
                    : "This camera is offline. Changes are saved and applied when it connects.",
                    small, Theme.Muted, new Rectangle(body.X, y, body.Width, 40));
        }

        bool commandPhone_locked(Phone p) { return studio.Profiles.Get(p.Id).Locked; }

        void DrawRecord(Graphics g, Rectangle body)
        {
            int y = body.Y;
            string problem = recorder.Unavailable;
            if (problem != null)
            {
                Paragraph(g, problem, normal, Theme.Live, new Rectangle(body.X, y, body.Width, 80));
                return;
            }

            bool running = recorder.Running;
            var button = new Rectangle(body.X, y, body.Width, 52);
            Fill(g, button, 10, running ? Theme.Live : Theme.Accent);
            DrawText(g, recorder.Stopping ? "Finishing the video file..." : running ? "■  Stop recording" : "●  Start recording", big, Color.White,
                     button, StringAlignment.Center);
            if (!recorder.Stopping) hits.Add(new Hit { Area = button, Click = ToggleRecording });
            y += 62;

            if (running)
            {
                var elapsed = recorder.Elapsed;
                DrawText(g, "Recording   " + Clock(elapsed), big, Theme.Text, new Rectangle(body.X, y, body.Width, 26), StringAlignment.Near);
                y += 28;
                string current = recorder.CurrentFile;
                if (current != null)
                    DrawText(g, Path.GetFileName(current) + "   (" + FileSize(current) + ")", small, Theme.Muted,
                             new Rectangle(body.X, y, body.Width, 18), StringAlignment.Near);
                y += 26;
            }
            else if (recorder.Error != null)
            {
                Paragraph(g, recorder.Error, normal, Theme.Live, new Rectangle(body.X, y, body.Width, 48));
                y += 54;
            }

            DrawText(g, "QUALITY", smallBold, Theme.Muted, new Rectangle(body.X, y, body.Width, 18), StringAlignment.Near);
            y += 22;
            var flow = new Flow(body.X, y, body.Width);
            for (int i = 0; i < Recorder.QualityNames.Length; i++)
            {
                int quality = i;
                int mb = (int)(Math.Round(recorder.MegabytesPerHour(i) / 10.0) * 10);
                Chip(g, flow, Recorder.QualityNames[i] + "   about " + mb + " MB per hour", settings.RecordQuality == i, !running,
                     () => { settings.RecordQuality = quality; settings.Save(); }, null);
            }
            y = flow.Bottom + 16;

            DrawText(g, "START A NEW FILE EVERY", smallBold, Theme.Muted, new Rectangle(body.X, y, body.Width, 18), StringAlignment.Near);
            y += 22;
            flow = new Flow(body.X, y, body.Width);
            foreach (int minutes in new[] { 5, 10, 20 })
            {
                int m = minutes;
                Chip(g, flow, m + " minutes", settings.PartMinutes == m, !running, () => { settings.PartMinutes = m; settings.Save(); }, null);
            }
            y = flow.Bottom + 6;
            DrawText(g, "If the power goes off, only the file being recorded is lost.", small, Theme.Muted,
                     new Rectangle(body.X, y, body.Width, 18), StringAlignment.Near);
            y += 30;

            long free = recorder.FreeSpace();
            string space = "Free space: unknown";
            Color spaceColor = Theme.Text;
            if (free >= 0)
            {
                double hours = free / (recorder.Bitrate(settings.RecordQuality) / 8.0) / 3600.0;
                space = "Free space: " + (free / 1073741824.0).ToString("0.0") + " GB   (about " + (hours >= 10 ? ((int)hours).ToString() : hours.ToString("0.0")) + " hours)";
                if (free < 1073741824L) spaceColor = Theme.Live;
                else if (free < 2147483648L) spaceColor = Theme.Warn;
            }
            DrawText(g, space, normal, spaceColor, new Rectangle(body.X, y, body.Width, 22), StringAlignment.Near);
            y += 30;

            var folder = new Rectangle(body.X, y, 150, 34);
            Fill(g, folder, 8, Theme.Chip);
            DrawText(g, "Open recordings folder", bold, Theme.Text, folder, StringAlignment.Center);
            hits.Add(new Hit { Area = folder, Click = OpenFolder });
            y += 46;

            var files = recorder.Files();
            if (files.Count > 0)
            {
                DrawText(g, "THIS SESSION", smallBold, Theme.Muted, new Rectangle(body.X, y, body.Width, 18), StringAlignment.Near);
                y += 22;
                for (int i = files.Count - 1; i >= 0 && y + 20 <= body.Bottom - 44; i--)
                {
                    bool open = files[i] == recorder.CurrentFile;
                    DrawText(g, Path.GetFileName(files[i]), small, Theme.Text, new Rectangle(body.X, y, body.Width - 130, 18), StringAlignment.Near);
                    DrawText(g, open ? "recording..." : FileSize(files[i]), small, open ? Theme.Live : Theme.Muted,
                             new Rectangle(body.Right - 120, y, 120, 18), StringAlignment.Far);
                    y += 20;
                }
            }

            Paragraph(g, "Records what is on air in MultiCam, without sound. Lyrics and scriptures from EasyWorship are not included.",
                      small, Theme.Muted, new Rectangle(body.X, body.Bottom - 38, body.Width, 38));
        }

        void OpenFolder()
        {
            try
            {
                Directory.CreateDirectory(recorder.Folder);
                Process.Start("explorer.exe", "\"" + recorder.Folder + "\"");
            }
            catch (Exception) { }
        }

        static string FileSize(string path)
        {
            try { return (new FileInfo(path).Length / 1048576.0).ToString("0") + " MB"; }
            catch (Exception) { return ""; }
        }

        static string Clock(TimeSpan t)
        {
            return ((int)t.TotalHours).ToString("00") + ":" + t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00");
        }

        static string Shorten(string text, int length)
        {
            return text.Length <= length ? text : text.Substring(0, length - 1) + "…";
        }

        // ---------------------------------------------------------------- bottom bar

        void DrawButtons(Graphics g, Rectangle area)
        {
            int x = area.X;
            x = DrawButton(g, x, area, 130, studio.Black ? "SHOW CAMERA" : "BLACK  (0)", studio.Black ? Theme.Live : Theme.Panel, studio.ToggleBlack);
            x = DrawButton(g, x, area, 190, "Switch: " + Studio.TransitionNames[Math.Max(0, Math.Min(6, studio.Transition))] + "  ▾", Theme.Panel, TransitionMenu);
            x = DrawButton(g, x, area, 130, "Snapshot  (S)", Theme.Panel, delegate { TakeSnapshot(null); });

            int right = area.Right;
            right -= 180;
            string record = recorder.Running ? "● REC  " + Clock(recorder.Elapsed) : "● Record";
            DrawButton(g, right, area, 180, record, recorder.Running ? Theme.Live : Theme.Panel, ToggleRecording);
            right -= 180;
            if (right > x)
            {
                DrawButton(g, right, area, 170, "Output: " + settings.Width + " x " + settings.Height, Theme.Panel, ChangeSize);
                right -= 140;
                if (right > x)
                    DrawButton(g, right, area, 130, settings.OnTop ? "On top: Yes" : "On top: No", Theme.Panel, delegate
                    {
                        settings.OnTop = !settings.OnTop;
                        settings.Save();
                        var form = FindForm();
                        if (form != null) form.TopMost = settings.OnTop;
                    });
            }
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

        // ---------------------------------------------------------------- small helpers

        void Chip(Graphics g, Flow flow, string text, bool selected, bool enabled, Action click, Action<Point> right)
        {
            int width = (int)Math.Ceiling(g.MeasureString(text, normal).Width) + 24;
            var box = flow.Next(width);
            Color fill = selected ? Theme.Accent : (enabled && box.Contains(mouse)) ? Theme.PanelHover : Theme.Chip;
            Fill(g, box, 8, fill);
            DrawText(g, text, normal, enabled ? (selected ? Color.White : Theme.Text) : Color.FromArgb(90, 98, 118), box, StringAlignment.Center);
            if (enabled) hits.Add(new Hit { Area = box, Click = click, Right = right });
        }

        void DrawPill(Graphics g, Rectangle box, string label, Color color)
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

        static void Paragraph(Graphics g, string text, Font font, Color color, Rectangle box)
        {
            using (var brush = new SolidBrush(color)) g.DrawString(text, font, brush, box);
        }
    }
}
