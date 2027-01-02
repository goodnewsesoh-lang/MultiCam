using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace MultiCam
{
    /// <summary>
    /// A real camera feed decoded through ffmpeg.exe (RTSP or HTTP MJPEG/ONVIF stream URL).
    /// Only ever shows a camera the user has entered a real address and, where needed, login for -
    /// this does not discover, scan, or connect to anything on its own.
    /// </summary>
    public class FfmpegCamera : IDisposable
    {
        public const int Width = 480, Height = 270;
        const int FrameBytes = Width * Height * 3;

        public string Name;
        public string Url;
        public volatile bool Connected;
        public volatile string LastError;

        readonly object frameLock = new object();
        Bitmap frame;
        Process process;
        Thread reader;
        volatile bool stop;

        public Bitmap CopyFrame() { lock (frameLock) return frame == null ? null : new Bitmap(frame); }

        public bool Draw(Graphics g, Rectangle area)
        {
            lock (frameLock)
            {
                if (frame == null) return false;
                g.DrawImage(frame, area);
                return true;
            }
        }

        public void Start(string ffmpegPath)
        {
            Stop();
            stop = false;
            Connected = false;
            LastError = null;
            reader = new Thread(() => Run(ffmpegPath)) { IsBackground = true, Name = "cam-" + Name };
            reader.Start();
        }

        void Run(string ffmpegPath)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = ffmpegPath,
                    // -rtsp_transport tcp helps with cameras/routers that drop UDP; -an: no audio needed.
                    Arguments = "-rtsp_transport tcp -i \"" + Url + "\" -an -f rawvideo -pix_fmt bgr24 -vf scale=" + Width + ":" + Height + " -",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                process = Process.Start(psi);
                process.ErrorDataReceived += delegate { };     // drain to avoid the pipe filling up; kept silent
                process.BeginErrorReadLine();

                var stream = process.StandardOutput.BaseStream;
                byte[] buffer = new byte[FrameBytes];
                while (!stop)
                {
                    int read = 0;
                    while (read < FrameBytes)
                    {
                        int n = stream.Read(buffer, read, FrameBytes - read);
                        if (n <= 0) { LastError = "The camera stream ended or could not be opened."; Connected = false; return; }
                        read += n;
                        if (stop) return;
                    }
                    var bmp = new Bitmap(Width, Height, PixelFormat.Format24bppRgb);
                    var bits = bmp.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
                    Marshal.Copy(buffer, 0, bits.Scan0, FrameBytes);
                    bmp.UnlockBits(bits);
                    lock (frameLock)
                    {
                        if (frame != null) frame.Dispose();
                        frame = bmp;
                    }
                    Connected = true;
                }
            }
            catch (Exception e)
            {
                LastError = e.Message;
                Connected = false;
            }
        }

        public void Stop()
        {
            stop = true;
            try { if (process != null && !process.HasExited) process.Kill(); } catch (Exception) { }
            var t = reader;
            if (t != null) t.Join(500);
            process = null;
        }

        public void Dispose()
        {
            Stop();
            lock (frameLock) { if (frame != null) frame.Dispose(); frame = null; }
        }
    }

    /// <summary>
    /// Grid of real camera slots. Each slot is empty (a placeholder) until the user enters its real
    /// address, which they get from their own camera/NVR settings or from whoever manages the cameras.
    /// </summary>
    public class RealViewer : Control
    {
        public const int SlotCount = 3;

        class Hit { public Rectangle Area; public Action Click; }

        readonly List<Hit> hits = new List<Hit>();
        readonly FfmpegCamera[] cameras = new FfmpegCamera[SlotCount];
        readonly Settings settings;
        readonly System.Windows.Forms.Timer refresh = new System.Windows.Forms.Timer();
        Point mouse = new Point(-1, -1);
        string ffmpegPath;

        readonly Font bold = new Font("Segoe UI", 11f, FontStyle.Bold);
        readonly Font normal = new Font("Segoe UI", 9.5f);
        readonly Font small = new Font("Segoe UI", 8.5f);

        public RealViewer(Settings settings)
        {
            this.settings = settings;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Theme.Background;

            for (int i = 0; i < SlotCount; i++) cameras[i] = new FfmpegCamera();
            ffmpegPath = FindFfmpeg();
            LoadFromSettings();

            refresh.Interval = 150;
            refresh.Tick += delegate { Invalidate(); };
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); refresh.Start(); }
        protected override void OnHandleDestroyed(EventArgs e)
        {
            refresh.Stop();
            foreach (var c in cameras) c.Stop();
            base.OnHandleDestroyed(e);
        }

        static string FindFfmpeg()
        {
            string local = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ffmpeg.exe");
            if (File.Exists(local)) return local;
            return "ffmpeg.exe";   // fall back to PATH; Start() will fail with a clear error if it is not found
        }

        void LoadFromSettings()
        {
            for (int i = 0; i < SlotCount; i++)
            {
                cameras[i].Name = settings.RealCamName != null && i < settings.RealCamName.Length ? settings.RealCamName[i] : "";
                cameras[i].Url = settings.RealCamUrl != null && i < settings.RealCamUrl.Length ? settings.RealCamUrl[i] : "";
                if (!string.IsNullOrEmpty(cameras[i].Url)) cameras[i].Start(ffmpegPath);
            }
        }

        void SaveToSettings()
        {
            settings.RealCamName = new string[SlotCount];
            settings.RealCamUrl = new string[SlotCount];
            for (int i = 0; i < SlotCount; i++)
            {
                settings.RealCamName[i] = cameras[i].Name ?? "";
                settings.RealCamUrl[i] = cameras[i].Url ?? "";
            }
            settings.Save();
        }

        // ---------------------------------------------------------------- mouse

        protected override void OnMouseMove(MouseEventArgs e)
        {
            mouse = e.Location;
            Cursor = hits.Exists(h => h.Area.Contains(mouse)) ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e) { mouse = new Point(-1, -1); Invalidate(); }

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
            DrawText(g, "REAL CAMERAS", bold, Theme.Text, header, StringAlignment.Near);
            DrawText(g, "Live feeds from cameras you have permission to access. Empty until you add one.",
                     small, Theme.Muted, new Rectangle(header.X, header.Y + 22, header.Width, 18), StringAlignment.Near);

            bool haveFfmpeg = File.Exists(ffmpegPath) || LooksLikeOnPath();
            var body = new Rectangle(16, 64, ClientSize.Width - 32, ClientSize.Height - 80);
            if (!haveFfmpeg)
            {
                Fill(g, body, 10, Theme.Panel);
                var inner = Rectangle.Inflate(body, -24, -24);
                DrawText(g, "ffmpeg.exe was not found", bold, Theme.Warn, new Rectangle(inner.X, inner.Y, inner.Width, 26), StringAlignment.Near);
                Paragraph(g, "Download ffmpeg (a free, widely used tool) and place ffmpeg.exe in the same folder as MultiCam.exe, " +
                              "or install it so it is on your system PATH. Then restart MultiCam.",
                          normal, Theme.Muted, new Rectangle(inner.X, inner.Y + 32, inner.Width, 60));
                return;
            }

            int columns = 3;
            int gap = 12;
            int w = (body.Width - gap * (columns - 1)) / columns;
            int h = body.Height;
            for (int i = 0; i < SlotCount; i++)
            {
                var tile = new Rectangle(body.X + i * (w + gap), body.Y, w, h);
                DrawSlot(g, tile, i);
            }
        }

        bool LooksLikeOnPath()
        {
            // Best-effort: if FindFfmpeg() fell back to the bare name, trust that ffmpeg.exe will be resolved
            // via PATH at process-start time; Start() surfaces a clear error per slot if it is not.
            return ffmpegPath == "ffmpeg.exe";
        }

        void DrawSlot(Graphics g, Rectangle tile, int index)
        {
            var cam = cameras[index];
            Fill(g, tile, 10, Theme.Panel);
            bool configured = !string.IsNullOrEmpty(cam.Url);

            var picture = new Rectangle(tile.X + 8, tile.Y + 8, tile.Width - 16, tile.Height - 64);
            Fill(g, picture, 8, Color.Black);

            if (!configured)
            {
                DrawText(g, "No camera added", normal, Theme.Muted, picture, StringAlignment.Center);
            }
            else if (cam.Connected)
            {
                var clip = g.Save();
                using (var path = Round(picture, 8)) g.SetClip(path);
                if (!cam.Draw(g, picture)) DrawText(g, "Connecting...", normal, Theme.Muted, picture, StringAlignment.Center);
                g.Restore(clip);
            }
            else
            {
                string msg = cam.LastError ?? "Connecting...";
                Paragraph(g, msg, small, cam.LastError != null ? Theme.Warn : Theme.Muted, Rectangle.Inflate(picture, -10, -10));
            }

            var label = new Rectangle(tile.X + 10, picture.Bottom + 8, tile.Width - 20, 20);
            DrawText(g, configured ? cam.Name : "Slot " + (index + 1), normal, Theme.Text, label, StringAlignment.Near);

            var btn = new Rectangle(tile.X + 10, tile.Bottom - 34, tile.Width - 20, 26);
            Fill(g, btn, 7, Theme.Chip);
            DrawText(g, configured ? "Edit camera" : "Add camera", small, Theme.Text, btn, StringAlignment.Center);
            hits.Add(new Hit { Area = btn, Click = () => EditSlot(index) });
        }

        void EditSlot(int index)
        {
            var cam = cameras[index];
            var result = CameraDialog.Show(FindForm(), cam.Name, cam.Url);
            if (result == null) return;
            cam.Stop();
            cam.Name = result.Value.Name;
            cam.Url = result.Value.Url;
            if (!string.IsNullOrEmpty(cam.Url)) cam.Start(ffmpegPath);
            SaveToSettings();
            Invalidate();
        }

        // ---------------------------------------------------------------- helpers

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

        static void Paragraph(Graphics g, string text, Font font, Color color, Rectangle box)
        {
            using (var brush = new SolidBrush(color)) g.DrawString(text, font, brush, box);
        }
    }

    /// <summary>Small dialog asking for a camera's name and its real RTSP/HTTP address.</summary>
    static class CameraDialog
    {
        public struct Result { public string Name; public string Url; }

        public static Result? Show(IWin32Window owner, string name, string url)
        {
            using (var form = new Form())
            {
                form.Text = "Camera details";
                form.FormBorderStyle = FormBorderStyle.FixedDialog;
                form.StartPosition = FormStartPosition.CenterParent;
                form.MaximizeBox = form.MinimizeBox = false;
                form.ShowInTaskbar = false;
                form.ClientSize = new Size(460, 210);

                var nameLabel = new Label { Text = "Name for this camera (e.g. Main Hall)", Left = 14, Top = 12, Width = 430, Height = 20 };
                var nameBox = new TextBox { Left = 14, Top = 34, Width = 430, MaxLength = 40, Text = name ?? "" };

                var urlLabel = new Label
                {
                    Text = "Camera address (RTSP or HTTP stream URL from your camera/NVR settings)",
                    Left = 14, Top = 68, Width = 430, Height = 34
                };
                var urlBox = new TextBox { Left = 14, Top = 104, Width = 430, MaxLength = 300, Text = url ?? "" };

                var hint = new Label
                {
                    Text = "Example: rtsp://user:password@192.168.1.10:554/stream1\nGet this from the camera or NVR app/settings, or ask whoever manages it.",
                    Left = 14, Top = 130, Width = 430, Height = 34, ForeColor = Color.Gray
                };

                var ok = new Button { Text = "Save", Left = 256, Top = 172, Width = 90, DialogResult = DialogResult.OK };
                var clear = new Button { Text = "Remove", Left = 352, Top = 172, Width = 90, DialogResult = DialogResult.Abort };
                var cancel = new Button { Text = "Cancel", Left = 14, Top = 172, Width = 90, DialogResult = DialogResult.Cancel };

                form.Controls.AddRange(new Control[] { nameLabel, nameBox, urlLabel, urlBox, hint, ok, clear, cancel });
                form.AcceptButton = ok;
                form.CancelButton = cancel;

                var dr = form.ShowDialog(owner);
                if (dr == DialogResult.OK) return new Result { Name = nameBox.Text.Trim(), Url = urlBox.Text.Trim() };
                if (dr == DialogResult.Abort) return new Result { Name = "", Url = "" };
                return null;
            }
        }
    }
}
