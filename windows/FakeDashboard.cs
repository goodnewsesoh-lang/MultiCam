using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MultiCam
{
    /// <summary>
    /// A purely cosmetic "movie-style" surveillance wall: simulated camera tiles, a blinking REC dot,
    /// a scrolling alert log, and a fake face-scan effect. Nothing here is a real camera or real
    /// recognition - every tile, name and "match" is make-believe, for looks only.
    /// </summary>
    public class FakeDashboard : Control
    {
        class Hit { public Rectangle Area; public Action Click; }

        static readonly string[] TileNames = {
            "MAIN ENTRANCE", "CAR PARK", "MAIN HALL", "SIDE HALL", "LOBBY", "STAGE LEFT",
            "STAGE RIGHT", "BACK EXIT", "CORRIDOR", "UPSTAIRS", "STORE ROOM", "ROOFTOP",
            "WEST GATE", "EAST GATE", "RECEPTION", "PERIMETER"
        };

        static readonly string[] AlertPhrases = {
            "Motion detected", "Signal stable", "Sensor sweep complete", "No anomalies found",
            "Night vision engaged", "Feed re-synced", "Zone clear", "Routine check passed",
            "Sensitivity recalibrated", "Link heartbeat OK"
        };

        readonly Random rng = new Random();
        readonly Timer animTimer = new Timer();
        readonly List<Hit> hits = new List<Hit>();
        readonly List<string> alerts = new List<string>();
        readonly Bitmap noise;
        int tileCount = 9;
        int enlarged = -1;          // index of the tile shown full-size, -1 = grid view
        Point mouse = new Point(-1, -1);

        // fake face-scan state
        bool scanning;
        DateTime scanStart;
        string scanTarget;
        bool scanDone;
        DateTime scanDoneAt;
        string matchLabel;

        DateTime lastAlertAt = DateTime.Now;
        TimeSpan nextAlertIn;

        public FakeDashboard()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Theme.Background;

            noise = new Bitmap(180, 180);
            for (int y = 0; y < noise.Height; y++)
                for (int x = 0; x < noise.Width; x++)
                {
                    int v = rng.Next(256);
                    noise.SetPixel(x, y, Color.FromArgb(40, v, v, v));
                }

            nextAlertIn = TimeSpan.FromSeconds(3 + rng.NextDouble() * 4);
            animTimer.Interval = 80;
            animTimer.Tick += delegate { Tick(); Invalidate(); };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            animTimer.Start();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            animTimer.Stop();
            base.OnHandleDestroyed(e);
        }

        void Tick()
        {
            if ((DateTime.Now - lastAlertAt) > nextAlertIn)
            {
                lastAlertAt = DateTime.Now;
                nextAlertIn = TimeSpan.FromSeconds(3 + rng.NextDouble() * 6);
                string cam = TileNames[rng.Next(Math.Min(tileCount, TileNames.Length))];
                string phrase = AlertPhrases[rng.Next(AlertPhrases.Length)];
                alerts.Insert(0, DateTime.Now.ToString("HH:mm:ss") + "   " + phrase + " - " + cam);
                if (alerts.Count > 40) alerts.RemoveAt(alerts.Count - 1);
            }

            if (scanning && (DateTime.Now - scanStart).TotalMilliseconds > 2200)
            {
                scanning = false;
                scanDone = true;
                scanDoneAt = DateTime.Now;
                int pct = 80 + rng.Next(18);
                matchLabel = "MATCH FOUND: " + pct + "%   SUBJECT #" + (1000 + rng.Next(9000)) + "   (simulated - not a real search)";
            }
            if (scanDone && (DateTime.Now - scanDoneAt).TotalSeconds > 6) scanDone = false;
        }

        // ---------------------------------------------------------------- mouse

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
            Focus();
            var hit = hits.FindLast(h => h.Area.Contains(e.Location));
            if (hit != null && e.Button == MouseButtons.Left) hit.Click();
            Invalidate();
        }

        // ---------------------------------------------------------------- drawing

        protected override void OnPaint(PaintEventArgs e)
        {
            hits.Clear();
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Background);

            var header = new Rectangle(16, 12, ClientSize.Width - 32, 40);
            DrawHeaderBar(g, header);

            var body = new Rectangle(16, 64, ClientSize.Width - 32 - 260, ClientSize.Height - 64 - 16);
            var sidebar = new Rectangle(body.Right + 12, 64, 248, ClientSize.Height - 64 - 16);

            if (enlarged >= 0) DrawEnlarged(g, body, enlarged);
            else DrawGrid(g, body);

            DrawSidebar(g, sidebar);

            if (scanning || scanDone) DrawScanOverlay(g, body);
        }

        void DrawHeaderBar(Graphics g, Rectangle area)
        {
            using (var f = new Font("Segoe UI", 13f, FontStyle.Bold))
                DrawText(g, "SURVEILLANCE WALL  (display only - not connected to real cameras)", f, Theme.Muted, area, StringAlignment.Near);

            using (var f2 = new Font("Segoe UI", 11f))
                DrawText(g, DateTime.Now.ToString("yyyy-MM-dd   HH:mm:ss"), f2, Theme.Text,
                          new Rectangle(area.Right - 220, area.Y, 220, area.Height), StringAlignment.Far);

            var sizes = new[] { 4, 9, 16 };
            int x = area.Right - 460;
            foreach (var s in sizes)
            {
                var chip = new Rectangle(x, area.Y + 4, 70, 30);
                bool active = tileCount == s;
                Fill(g, chip, 7, active ? Theme.Accent : Theme.Chip);
                using (var f3 = new Font("Segoe UI", 9.5f, FontStyle.Bold))
                    DrawText(g, s + " cams", f3, active ? Color.White : Theme.Text, chip, StringAlignment.Center);
                int chosen = s;
                hits.Add(new Hit { Area = chip, Click = () => { tileCount = chosen; enlarged = -1; } });
                x += 78;
            }
        }

        void DrawGrid(Graphics g, Rectangle area)
        {
            Fill(g, area, 10, Color.FromArgb(8, 9, 13));
            int columns = tileCount <= 4 ? 2 : tileCount <= 9 ? 3 : 4;
            int rows = (tileCount + columns - 1) / columns;
            int gap = 8;
            int w = (area.Width - gap * (columns - 1) - 12) / columns;
            int h = (area.Height - gap * (rows - 1) - 12) / rows;

            for (int i = 0; i < tileCount; i++)
            {
                var tile = new Rectangle(area.X + 6 + (i % columns) * (w + gap), area.Y + 6 + (i / columns) * (h + gap), w, h);
                DrawTile(g, tile, i, false);
                int chosen = i;
                hits.Add(new Hit { Area = tile, Click = () => enlarged = chosen } );
            }
        }

        void DrawEnlarged(Graphics g, Rectangle area, int index)
        {
            Fill(g, area, 10, Color.FromArgb(8, 9, 13));
            var tile = Rectangle.Inflate(area, -10, -10);
            DrawTile(g, tile, index, true);

            var back = new Rectangle(area.X + 16, area.Y + 16, 90, 30);
            Fill(g, back, 7, Theme.Chip);
            DrawText(g, "< Back", bold9, Theme.Text, back, StringAlignment.Center);
            hits.Add(new Hit { Area = back, Click = () => enlarged = -1 });

            var scanBtn = new Rectangle(area.Right - 206, area.Y + 16, 190, 34);
            Fill(g, scanBtn, 8, scanning ? Theme.Warn : Theme.Live);
            DrawText(g, scanning ? "Scanning..." : "Capture & search face", bold9, Color.White, scanBtn, StringAlignment.Center);
            if (!scanning) hits.Add(new Hit { Area = scanBtn, Click = () => StartScan(TileNames[index % TileNames.Length]) });
        }

        readonly Font bold9 = new Font("Segoe UI", 9.5f, FontStyle.Bold);

        void DrawTile(Graphics g, Rectangle tile, int index, bool big)
        {
            Fill(g, tile, 8, Color.Black);
            var clip = g.Save();
            using (var path = Round(tile, 8)) g.SetClip(path);

            // scrolling static noise, tiled
            int offset = (int)((DateTime.Now.Ticks / 150000L + index * 37) % noise.Width);
            for (int yy = tile.Y - offset % noise.Height; yy < tile.Bottom; yy += noise.Height)
                for (int xx = tile.X - offset; xx < tile.Right; xx += noise.Width)
                    g.DrawImageUnscaled(noise, xx, yy);

            // a faint scanning line moving down
            double phase = (DateTime.Now.Millisecond + (DateTime.Now.Second % 3) * 1000) / 3000.0;
            int lineY = tile.Y + (int)(phase * tile.Height);
            using (var pen = new Pen(Color.FromArgb(70, 120, 255, 160), 1.5f))
                g.DrawLine(pen, tile.X, lineY, tile.Right, lineY);

            // vignette
            using (var brush = new SolidBrush(Color.FromArgb(70, 0, 0, 0)))
                g.FillRectangle(brush, tile.X, tile.Bottom - tile.Height / 4, tile.Width, tile.Height / 4);

            g.Restore(clip);

            using (var pen = new Pen(Theme.Line)) g.DrawPath(pen, Round(tile, 8));

            // REC dot, blinking
            bool on = DateTime.Now.Millisecond < 600;
            if (on)
                using (var brush = new SolidBrush(Theme.Live)) g.FillEllipse(brush, tile.X + 10, tile.Y + 10, 9, 9);
            DrawText(g, "REC", small9, Theme.Live, new Rectangle(tile.X + 22, tile.Y + 6, 40, 18), StringAlignment.Near);

            string name = "CAM " + (index + 1).ToString("00") + "  -  " + TileNames[index % TileNames.Length];
            DrawText(g, name, big ? bold11 : small9b, Color.White, new Rectangle(tile.X + 10, tile.Bottom - 26, tile.Width - 90, 20), StringAlignment.Near);
            DrawText(g, DateTime.Now.ToString("HH:mm:ss"), small9, Color.FromArgb(200, 255, 255, 255),
                     new Rectangle(tile.Right - 80, tile.Bottom - 26, 70, 20), StringAlignment.Far);

            if (tile.Contains(mouse) && !big)
                using (var brush = new SolidBrush(Color.FromArgb(18, 255, 255, 255))) g.FillPath(brush, Round(tile, 8));
        }

        readonly Font small9 = new Font("Segoe UI", 8f, FontStyle.Bold);
        readonly Font small9b = new Font("Segoe UI", 9f, FontStyle.Bold);
        readonly Font bold11 = new Font("Segoe UI", 12f, FontStyle.Bold);

        void DrawSidebar(Graphics g, Rectangle area)
        {
            Fill(g, area, 10, Theme.Panel);
            DrawText(g, "ALERT LOG  (simulated)", small9, Theme.Muted, new Rectangle(area.X + 14, area.Y + 12, area.Width - 28, 18), StringAlignment.Near);
            int y = area.Y + 38;
            using (var f = new Font("Segoe UI", 8.5f))
                foreach (var line in alerts)
                {
                    if (y + 32 > area.Bottom - 10) break;
                    using (var brush = new SolidBrush(Theme.Text))
                        g.DrawString(line, f, brush, new RectangleF(area.X + 14, y, area.Width - 28, 30));
                    y += 30;
                }
            if (alerts.Count == 0)
                DrawText(g, "Waiting for activity...", small9, Theme.Muted, new Rectangle(area.X + 14, y, area.Width - 28, 20), StringAlignment.Near);
        }

        void StartScan(string label)
        {
            scanning = true;
            scanDone = false;
            scanStart = DateTime.Now;
            scanTarget = label;
        }

        void DrawScanOverlay(Graphics g, Rectangle area)
        {
            var box = new Rectangle(area.X + area.Width / 2 - 200, area.Bottom - 120, 400, 90);
            Fill(g, box, 10, Color.FromArgb(225, 10, 12, 18));
            if (scanning)
            {
                double t = Math.Min(1.0, (DateTime.Now - scanStart).TotalMilliseconds / 2200.0);
                DrawText(g, "Analyzing face...  (simulated, no real database is searched)", small9b, Theme.Warn,
                         new Rectangle(box.X + 16, box.Y + 14, box.Width - 32, 20), StringAlignment.Near);
                var track = new Rectangle(box.X + 16, box.Y + 44, box.Width - 32, 10);
                Fill(g, track, 5, Theme.Chip);
                var fillRect = new Rectangle(track.X, track.Y, (int)(track.Width * t), track.Height);
                Fill(g, fillRect, 5, Theme.Accent);
            }
            else if (scanDone)
            {
                DrawText(g, matchLabel, small9b, Theme.Good, new Rectangle(box.X + 16, box.Y + 14, box.Width - 32, 20), StringAlignment.Near);
                DrawText(g, "This is a cosmetic effect only - no face recognition or lookup actually happens.",
                         small9, Theme.Muted, new Rectangle(box.X + 16, box.Y + 40, box.Width - 32, 40), StringAlignment.Near);
            }
        }

        // ---------------------------------------------------------------- small helpers (local copies; kept independent of Canvas)

        static void Fill(Graphics g, Rectangle r, int radius, Color color)
        {
            using (var brush = new SolidBrush(color))
            using (var path = Round(r, radius)) g.FillPath(brush, path);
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
