using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace MultiCam
{
    /// <summary>
    /// Graphics drawn on top of the on-air picture: church logo, song lyrics, and the lower third / sermon bar.
    /// The text layer is drawn once when something changes, then copied onto every frame.
    /// </summary>
    public class Overlays : IDisposable
    {
        public static readonly string[] AccentNames = { "Blue", "Gold", "Red", "Green", "White" };
        public static readonly Color[] AccentColors =
        {
            Color.FromArgb(86, 140, 255), Color.FromArgb(244, 184, 48), Color.FromArgb(236, 64, 80),
            Color.FromArgb(52, 208, 140), Color.FromArgb(240, 240, 240)
        };

        /// <summary>The accent colour (stripe and heading of the bars): one of the ready colours or the one the user picked.</summary>
        public static Color AccentOf(Settings settings)
        {
            if (settings.AccentIndex >= AccentColors.Length) return Settings.FromRgb(settings.AccentCustom);
            return AccentColors[Math.Max(0, settings.AccentIndex)];
        }

        readonly object gate = new object();
        readonly int width, height;
        readonly Settings settings;
        public readonly LogoLibrary Logos;

        // logo
        Bitmap logoSource;
        string logoSourceName;
        Bitmap logoDraw;
        int logoX, logoY;
        bool logoDirty = true;

        // text
        string lyrics = "";
        bool lyricsOn;
        int lowerKind;                    // 0 lower third, 1 wide bar
        string lowerHeading = "", lowerBody = "";
        bool lowerOn;
        Bitmap lyricsLayer, lowerLayer;
        bool lowerMiddleNow;                // the lower third that is on screen sits in the middle
        bool lowerIn;                       // the bar is coming in (true) or going out (false)
        DateTime lowerStart = DateTime.MinValue;
        bool textDirty = true;

        // countdown timer
        bool timerOn, timerRunning;
        public bool TimerSmall;
        DateTime timerEnd;
        double timerLeft;                 // seconds, while paused
        string timerLabel = "";
        Bitmap timerLayer;
        string timerShown = "";
        int timerX, timerY;

        // slide (a picture or an announcement, filling the whole frame)
        Bitmap slideLayer;
        string slideName = "";

        public Overlays(int width, int height, Settings settings)
        {
            this.width = width;
            this.height = height;
            this.settings = settings;
            Logos = new LogoLibrary(System.IO.Path.Combine(Settings.DataFolder, "Logos"));
        }

        // ---------------------------------------------------------------- what is on screen

        public bool LyricsVisible { get { lock (gate) return lyricsOn; } }
        public string LyricsText { get { lock (gate) return lyrics; } }
        public bool LowerVisible { get { lock (gate) return lowerOn; } }
        public string LowerHeading { get { lock (gate) return lowerHeading; } }
        public string LowerBody { get { lock (gate) return lowerBody; } }
        public int LowerKind { get { lock (gate) return lowerKind; } }

        public bool TimerVisible { get { lock (gate) return timerOn; } }
        public bool TimerRunning { get { lock (gate) return timerOn && timerRunning; } }
        public int TimerSeconds { get { lock (gate) return TimerLeftLocked(); } }
        public bool SlideVisible { get { lock (gate) return slideLayer != null; } }
        public string SlideName { get { lock (gate) return slideName; } }

        int TimerLeftLocked()
        {
            double left = timerRunning ? (timerEnd - DateTime.UtcNow).TotalSeconds : timerLeft;
            return Math.Max(0, (int)Math.Ceiling(left - 0.001));
        }

        /// <summary>Starts a countdown and shows it on the picture.</summary>
        public void TimerStart(int seconds, string label)
        {
            lock (gate)
            {
                timerLabel = label ?? "";
                timerLeft = Math.Max(0, seconds);
                timerEnd = DateTime.UtcNow.AddSeconds(timerLeft);
                timerRunning = true;
                timerOn = true;
                timerShown = "\u0001";
            }
        }

        public void TimerPause()
        {
            lock (gate)
            {
                if (!timerRunning) return;
                timerLeft = Math.Max(0, (timerEnd - DateTime.UtcNow).TotalSeconds);
                timerRunning = false;
            }
        }

        public void TimerResume()
        {
            lock (gate)
            {
                if (timerRunning || !timerOn) return;
                timerEnd = DateTime.UtcNow.AddSeconds(timerLeft);
                timerRunning = true;
            }
        }

        /// <summary>Takes the timer off the picture.</summary>
        public void TimerHide() { lock (gate) { timerOn = false; timerRunning = false; } }

        public void TimerLook() { lock (gate) timerShown = "\u0001"; }

        /// <summary>Shows a picture file full frame (kept in proportion on a black background).</summary>
        public void ShowSlideImage(string path)
        {
            using (var source = new Bitmap(path))
            {
                var layer = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(layer))
                {
                    g.Clear(Color.Black);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    double scale = Math.Min((double)width / source.Width, (double)height / source.Height);
                    int w = (int)(source.Width * scale), h = (int)(source.Height * scale);
                    g.DrawImage(source, (width - w) / 2, (height - h) / 2, w, h);
                }
                lock (gate) { announceHeading = null; slideSplit = false; }
                SetSlide(layer, System.IO.Path.GetFileNameWithoutExtension(path));
            }
        }

        string announceHeading, announceText;          // what the announcement on screen says (null: none)
        bool announceSplit;                            // the announcement is beside the camera instead of covering it
        bool slideSplit;                               // the slide on screen is beside the camera

        /// <summary>Shows an announcement: a heading and some words on a coloured background that can be see-through.</summary>
        public void ShowAnnouncement(string heading, string text, bool split = false)
        {
            announceHeading = (heading ?? "").Trim();
            announceText = (text ?? "").Trim();
            announceSplit = split;
            SetSlide(RenderAnnouncement(announceHeading, announceText, split), announceHeading.Length > 0 ? announceHeading : "Announcement");
            lock (gate) slideSplit = split;
        }

        public bool SlideSplit { get { lock (gate) return slideLayer != null && slideSplit; } }

        /// <summary>Changes a slide that is on screen between covering the camera and sitting beside it.</summary>
        public void SetAnnouncementSplit(bool split)
        {
            string heading, text;
            lock (gate) { if (slideLayer == null || announceHeading == null) return; heading = announceHeading; text = announceText; }
            ShowAnnouncement(heading, text, split);
        }

        /// <summary>Draws the announcement again after its colours or heading style changed.</summary>
        public void RefreshAnnouncement()
        {
            string heading, text;
            bool split;
            lock (gate) { if (slideLayer == null || announceHeading == null) return; heading = announceHeading; text = announceText; split = announceSplit; }
            var layer = RenderAnnouncement(heading, text, split);
            lock (gate)
            {
                if (slideLayer == null || announceHeading == null) { layer.Dispose(); return; }
                slideLayer.Dispose();
                slideLayer = layer;
                slideSplit = split;
            }
        }

        Bitmap RenderAnnouncement(string heading, string text, bool split)
        {
            var layer = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            Color accent = AccentOf(settings);
            Color headColor = settings.AnnounceHeadColor >= 0 ? Settings.FromRgb(settings.AnnounceHeadColor) : accent;
            var headStyle = FontStyle.Bold | (settings.AnnounceHeadItalic ? FontStyle.Italic : 0) | (settings.AnnounceHeadUnderline ? FontStyle.Underline : 0);
            using (var g = Graphics.FromImage(layer))
            {
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);
                int alpha = settings.AnnounceOpacity * 255 / 100;
                float s = height / 480f;
                var panel = split ? new Rectangle(width - SplitPanelWidth, 0, SplitPanelWidth, height) : new Rectangle(0, 0, width, height);
                if (alpha > 0)
                    using (var brush = new SolidBrush(Color.FromArgb(alpha, Settings.FromRgb(settings.AnnounceColor))))
                        g.FillRectangle(brush, panel);
                if (split)
                    using (var brush = new SolidBrush(accent))
                        g.FillRectangle(brush, panel.X, 0, Math.Max(3, (int)(4 * s)), height);
                float margin = (split ? 26 : 50) * s;
                var frame = new RectangleF(panel.X + margin, margin, panel.Width - 2 * margin, height - 2 * margin);
                using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    float headSize = heading.Length > 0 ? 44 * s : 0;
                    float headHeight = 0;
                    if (heading.Length > 0)
                    {
                        while (true)
                        {
                            using (var font = new Font("Segoe UI", headSize, headStyle, GraphicsUnit.Pixel))
                            {
                                var m = g.MeasureString(heading, font, (int)frame.Width, format);
                                if (m.Height <= frame.Height * 0.3f || headSize < 16 * s) { headHeight = m.Height; break; }
                            }
                            headSize -= 2 * s;
                        }
                    }
                    float gap = heading.Length > 0 && text.Length > 0 ? 24 * s : 0;
                    float bodySize = 34 * s, bodyHeight = 0;
                    if (text.Length > 0)
                    {
                        float room = frame.Height - headHeight - gap;
                        while (true)
                        {
                            using (var font = new Font("Segoe UI", bodySize, FontStyle.Regular, GraphicsUnit.Pixel))
                            {
                                var m = g.MeasureString(text, font, (int)frame.Width, format);
                                if (m.Height <= room || bodySize < 12 * s) { bodyHeight = Math.Min(m.Height, room); break; }
                            }
                            bodySize -= 2 * s;
                        }
                    }
                    float top = frame.Y + (frame.Height - headHeight - gap - bodyHeight) / 2;
                    // a soft dark edge keeps the words readable when the camera shows through
                    float shadow = Math.Max(1.5f, 2 * s);
                    using (var edge = new SolidBrush(Color.FromArgb(alpha < 200 ? 170 : 90, 0, 0, 0)))
                    {
                        if (heading.Length > 0)
                            using (var font = new Font("Segoe UI", headSize, headStyle, GraphicsUnit.Pixel))
                                g.DrawString(heading, font, edge, new RectangleF(frame.X + shadow, top + shadow, frame.Width, headHeight), format);
                        if (text.Length > 0)
                            using (var font = new Font("Segoe UI", bodySize, FontStyle.Regular, GraphicsUnit.Pixel))
                                g.DrawString(text, font, edge, new RectangleF(frame.X + shadow, top + headHeight + gap + shadow, frame.Width, bodyHeight + 2), format);
                    }
                    if (heading.Length > 0)
                    {
                        using (var font = new Font("Segoe UI", headSize, headStyle, GraphicsUnit.Pixel))
                        using (var brush = new SolidBrush(headColor))
                            g.DrawString(heading, font, brush, new RectangleF(frame.X, top, frame.Width, headHeight), format);
                        using (var brush = new SolidBrush(accent))
                            g.FillRectangle(brush, frame.X + frame.Width / 2f - 40 * s, top + headHeight + gap / 2 - 2 * s, 80 * s, 4 * s);
                    }
                    if (text.Length > 0)
                        using (var font = new Font("Segoe UI", bodySize, FontStyle.Regular, GraphicsUnit.Pixel))
                            g.DrawString(text, font, Brushes.White, new RectangleF(frame.X, top + headHeight + gap, frame.Width, bodyHeight + 2), format);
                }
            }
            return layer;
        }

        void SetSlide(Bitmap layer, string name)
        {
            lock (gate)
            {
                if (slideLayer != null) slideLayer.Dispose();
                slideLayer = layer;
                slideName = name;
            }
        }

        public void HideSlide()
        {
            lock (gate)
            {
                if (slideLayer != null) slideLayer.Dispose();
                slideLayer = null;
                slideName = "";
                announceHeading = null;
            }
        }

        public void ShowLyrics(string text)
        {
            lock (gate)
            {
                lyrics = (text ?? "").Replace("\r", "").Trim('\n', ' ');
                lyricsOn = lyrics.Length > 0;
                textDirty = true;
            }
        }

        public void HideLyrics() { lock (gate) { lyricsOn = false; textDirty = true; } }

        /// <summary>Hides the lyrics, or shows the last ones again.</summary>
        public void ToggleLyrics()
        {
            lock (gate)
            {
                if (lyricsOn) lyricsOn = false;
                else if (lyrics.Length > 0) lyricsOn = true;
                textDirty = true;
            }
        }

        public void ShowLower(int kind, string heading, string body, bool middle = false)
        {
            lock (gate)
            {
                lowerKind = kind;
                lowerHeading = (heading ?? "").Trim();
                lowerBody = (body ?? "").Trim();
                lowerMiddleNow = middle;
                bool was = lowerOn;
                lowerOn = lowerHeading.Length > 0 || lowerBody.Length > 0;
                if (lowerOn && !was) StartLowerMove(true);
                textDirty = true;
            }
        }

        public void HideLower()
        {
            lock (gate)
            {
                if (lowerOn) StartLowerMove(false);
                lowerOn = false;
                textDirty = true;
            }
        }

        public void ToggleLower()
        {
            lock (gate)
            {
                if (lowerOn) { StartLowerMove(false); lowerOn = false; }
                else if (lowerHeading.Length > 0 || lowerBody.Length > 0) { StartLowerMove(true); lowerOn = true; }
                textDirty = true;
            }
        }

        /// <summary>Moves the bar on screen between the bottom and the middle.</summary>
        public void SetLowerMiddle(bool middle) { lock (gate) { lowerMiddleNow = middle; textDirty = true; } }

        int LowerMs { get { return settings.AnimStyle == 0 ? 0 : settings.AnimMs; } }

        /// <summary>How far the bar has come in: 0 is off the screen, 1 is fully there.</summary>
        float LowerProgress()
        {
            int ms = LowerMs;
            if (ms <= 0) return lowerIn ? 1f : 0f;
            double t = (DateTime.UtcNow - lowerStart).TotalMilliseconds / ms;
            return (float)(lowerIn ? Math.Min(1.0, t) : Math.Max(0.0, 1.0 - t));
        }

        /// <summary>Starts the bar coming in or going out, carrying on from wherever it has got to.</summary>
        void StartLowerMove(bool coming)
        {
            float p = LowerProgress();
            int ms = Math.Max(1, LowerMs);
            lowerIn = coming;
            lowerStart = DateTime.UtcNow.AddMilliseconds(-(coming ? p : 1 - p) * ms);
        }

        /// <summary>Call after the accent colour changed.</summary>
        public void StyleChanged() { lock (gate) textDirty = true; }

        /// <summary>Call after the logo, its place, size or see-through setting changed.</summary>
        public void LogoChanged() { lock (gate) logoDirty = true; }

        public bool LogoAvailable { get { lock (gate) { if (logoDirty) BuildLogo(); return logoDraw != null; } } }

        // ---------------------------------------------------------------- drawing

        /// <summary>Draws everything onto the finished camera picture. The logo goes away on the black screen.</summary>
        public void Draw(Graphics g, bool black, Bitmap camera = null)
        {
            lock (gate)
            {
                if (slideLayer != null && !black)
                {
                    if (slideSplit && camera != null) DrawSplitCamera(g, camera);
                    g.DrawImageUnscaled(slideLayer, 0, 0);
                }
                float move = LowerProgress();
                bool lowerShowing = lowerOn || move > 0f;
                if (lyricsOn || lowerShowing)
                {
                    if (textDirty) BuildText();
                    if (lyricsOn && lyricsLayer != null) g.DrawImageUnscaled(lyricsLayer, 0, 0);
                    if (lowerShowing && lowerLayer != null) DrawLowerLayer(g, move);
                }
                if (timerOn && !black)
                {
                    BuildTimer();
                    if (timerLayer != null) g.DrawImageUnscaled(timerLayer, timerX, timerY);
                }
                if (!black && settings.LogoOn)
                {
                    if (logoDirty) BuildLogo();
                    if (logoDraw != null) g.DrawImageUnscaled(logoDraw, logoX, logoY);
                }
            }
        }

        int SplitPanelWidth { get { return width * Settings.Clamp(settings.SplitPercent, 30, 70) / 100; } }

        /// <summary>Camera picture on the left of the screen, shrunk to leave room for the slide on the right.</summary>
        void DrawSplitCamera(Graphics g, Bitmap camera)
        {
            int cameraWidth = width - SplitPanelWidth;
            g.FillRectangle(Brushes.Black, 0, 0, cameraWidth, height);
            if (settings.SplitFit)
            {
                float scale = cameraWidth / (float)width;
                int h = (int)(height * scale);
                g.InterpolationMode = InterpolationMode.Bilinear;
                g.DrawImage(camera, new Rectangle(0, (height - h) / 2, cameraWidth, h), 0, 0, width, height, GraphicsUnit.Pixel);
            }
            else
            {
                // fill the space: the middle of the picture, the sides are cut off
                int sourceX = (width - cameraWidth) / 2;
                g.DrawImage(camera, new Rectangle(0, 0, cameraWidth, height), sourceX, 0, cameraWidth, height, GraphicsUnit.Pixel);
            }
        }

        void DrawLowerLayer(Graphics g, float p)
        {
            float e = 1f - (float)Math.Pow(1f - p, 3);          // eases to a stop
            int style = settings.AnimStyle;
            if (LowerMs <= 0) style = 0;
            int dx = 0, dy = 0;
            float alpha = 1f;
            if (style == 1) dx = (int)(-(1f - e) * width);
            else if (style == 2) dy = (int)((1f - e) * height * 0.4f);
            else if (style == 3) alpha = e;
            if (style == 2) alpha = Math.Min(1f, e * 1.6f);
            if (alpha >= 0.999f) { g.DrawImageUnscaled(lowerLayer, dx, dy); return; }
            using (var attributes = new ImageAttributes())
            {
                attributes.SetColorMatrix(new ColorMatrix { Matrix33 = alpha });
                g.DrawImage(lowerLayer, new Rectangle(dx, dy, width, height), 0, 0, width, height, GraphicsUnit.Pixel, attributes);
            }
        }

        void BuildTimer()
        {
            int left = TimerLeftLocked();
            string digits = left >= 3600 ? string.Format("{0}:{1:00}:{2:00}", left / 3600, left / 60 % 60, left % 60)
                                         : string.Format("{0:00}:{1:00}", left / 60, left % 60);
            string key = digits + "|" + timerLabel + "|" + TimerSmall + "|" + settings.AccentIndex;
            if (key == timerShown) return;
            timerShown = key;
            float s = height / 480f;
            float digitSize = (TimerSmall ? 40 : 110) * s, labelSize = (TimerSmall ? 15 : 30) * s;
            Color accent = AccentOf(settings);
            using (var scratch = new Bitmap(1, 1))
            using (var m = Graphics.FromImage(scratch))
            using (var digitFont = new Font("Segoe UI", digitSize, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var labelFont = new Font("Segoe UI", labelSize, FontStyle.Regular, GraphicsUnit.Pixel))
            {
                m.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                var d = m.MeasureString(digits, digitFont);
                var l = timerLabel.Length > 0 ? m.MeasureString(timerLabel, labelFont) : SizeF.Empty;
                float pad = (TimerSmall ? 10 : 28) * s;
                int w = (int)(Math.Min(width - 20, Math.Max(d.Width, l.Width) + 2 * pad));
                int h = (int)(d.Height + l.Height + 2 * pad - 8 * s);
                if (timerLayer != null && (timerLayer.Width != w || timerLayer.Height != h)) { timerLayer.Dispose(); timerLayer = null; }
                if (timerLayer == null) timerLayer = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(timerLayer))
                using (var format = new StringFormat { Alignment = StringAlignment.Center })
                {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    using (var brush = new SolidBrush(Color.FromArgb(200, 8, 12, 24)))
                        g.FillRectangle(brush, 0, 0, w, h);
                    using (var brush = new SolidBrush(accent))
                        g.FillRectangle(brush, 0, 0, w, Math.Max(3, (int)(5 * s)));
                    float y = pad - 4 * s;
                    if (timerLabel.Length > 0)
                    {
                        g.DrawString(timerLabel, labelFont, Brushes.White, new RectangleF(0, y, w, l.Height), format);
                        y += l.Height - 4 * s;
                    }
                    using (var brush = new SolidBrush(left == 0 ? Color.FromArgb(255, 120, 120) : Color.White))
                        g.DrawString(digits, digitFont, brush, new RectangleF(0, y, w, d.Height), format);
                }
                if (TimerSmall) { timerX = width - w - (int)(22 * s); timerY = (int)(22 * s); }
                else { timerX = (width - w) / 2; timerY = (height - h) / 2; }
            }
        }

        void BuildLogo()
        {
            logoDirty = false;
            if (logoDraw != null) { logoDraw.Dispose(); logoDraw = null; }
            string name = settings.LogoName;
            if (logoSource == null || logoSourceName != name)
            {
                if (logoSource != null) { logoSource.Dispose(); logoSource = null; }
                logoSourceName = name;
                if (!string.IsNullOrEmpty(name)) logoSource = Logos.Load(name);
            }
            if (logoSource == null) return;

            double scale = Math.Min(width * settings.LogoSize / 100.0 / logoSource.Width, height * 0.30 / logoSource.Height);
            int w = Math.Max(2, (int)Math.Round(logoSource.Width * scale));
            int h = Math.Max(2, (int)Math.Round(logoSource.Height * scale));
            logoDraw = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(logoDraw))
            using (var attributes = new ImageAttributes())
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);
                attributes.SetColorMatrix(new ColorMatrix { Matrix33 = settings.LogoOpacity / 100f });
                g.DrawImage(logoSource, new Rectangle(0, 0, w, h), 0, 0, logoSource.Width, logoSource.Height, GraphicsUnit.Pixel, attributes);
            }
            int margin = (int)Math.Round(14 * height / 480.0);
            bool right = settings.LogoCorner == 1 || settings.LogoCorner == 3;
            bool bottom = settings.LogoCorner >= 2;
            logoX = right ? width - w - margin : margin;
            logoY = bottom ? height - h - margin : margin;
        }

        void BuildText()
        {
            textDirty = false;
            if (lyricsLayer == null) lyricsLayer = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            if (lowerLayer == null) lowerLayer = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            float s = height / 480f;
            float bottom = height - 22 * s;
            using (var g = Graphics.FromImage(lyricsLayer))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                if (lyricsOn && lyrics.Length > 0) bottom = DrawLyrics(g, s, bottom) - 12 * s;
            }
            using (var g = Graphics.FromImage(lowerLayer))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                if (lowerOn || LowerProgress() > 0f) DrawLower(g, s, bottom);
            }
        }

        /// <summary>White text with a dark edge, like subtitles. Returns where the text starts.</summary>
        float DrawLyrics(Graphics g, float s, float bottom)
        {
            float margin = 30 * s;
            float maxWidth = width - 2 * margin;
            float maxHeight = height * 0.34f;
            float size = 34 * s;
            using (var format = new StringFormat(StringFormat.GenericDefault))
            {
                format.Alignment = StringAlignment.Center;
                SizeF measured;
                while (true)
                {
                    using (var font = new Font("Segoe UI", size, FontStyle.Bold, GraphicsUnit.Pixel))
                        measured = g.MeasureString(lyrics, font, (int)maxWidth, format);
                    if (measured.Height <= maxHeight || size <= 13 * s) break;
                    size -= 1f * s;
                }
                var box = new RectangleF(margin, bottom - measured.Height, maxWidth, measured.Height);
                using (var family = new FontFamily("Segoe UI"))
                using (var path = new GraphicsPath())
                {
                    path.AddString(lyrics, family, (int)FontStyle.Bold, size, box, format);
                    using (var pen = new Pen(Color.FromArgb(235, 0, 0, 0), Math.Max(3f, size / 6f)) { LineJoin = LineJoin.Round })
                        g.DrawPath(pen, path);
                    g.FillPath(Brushes.White, path);
                }
                return box.Y;
            }
        }

        void DrawLower(Graphics g, float s, float bottom)
        {
            Color accent = AccentOf(settings);
            bool bar = lowerKind == 1;
            float margin = 22 * s, pad = 12 * s, stripe = 6 * s;
            float textLimit = width - 2 * margin - 2 * pad - stripe;
            string heading = lowerHeading, body = lowerBody;
            bool single = body.Length == 0;          // only one line of text: show it large and white
            if (single) { body = heading; heading = ""; }

            using (var format = new StringFormat(StringFormat.GenericDefault))
            {
                // body text: shrink until it fits in the lines the style allows
                int maxLines = bar ? 4 : 2;
                float bodySize = (single ? 28 : 24) * s;
                SizeF bodyMeasured;
                while (true)
                {
                    using (var font = new Font("Segoe UI", bodySize, single ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
                    {
                        bodyMeasured = g.MeasureString(body, font, (int)textLimit, format);
                        if (bodyMeasured.Height <= font.Height * maxLines + 2 || bodySize <= 13 * s) break;
                    }
                    bodySize -= 1f * s;
                }

                float headingSize = 15 * s;
                SizeF headingMeasured = SizeF.Empty;
                string headingText = heading.ToUpperInvariant();
                var headingStyle = FontStyle.Bold | (settings.BarHeadItalic ? FontStyle.Italic : 0) | (settings.BarHeadUnderline ? FontStyle.Underline : 0);
                Color headingColor = settings.BarHeadColor >= 0 ? Settings.FromRgb(settings.BarHeadColor) : accent;
                if (heading.Length > 0)
                {
                    using (var font = new Font("Segoe UI", headingSize, headingStyle, GraphicsUnit.Pixel))
                        headingMeasured = g.MeasureString(headingText, font, (int)textLimit, format);
                }

                float contentWidth = Math.Max(bodyMeasured.Width, headingMeasured.Width);
                float barWidth = bar ? width - 2 * margin : Math.Min(width - 2 * margin, Math.Max(150 * s, contentWidth + 2 * pad + stripe + 8 * s));
                float barHeight = 2 * pad + bodyMeasured.Height + (heading.Length > 0 ? headingMeasured.Height + 2 * s : 0);
                bool centred = lowerMiddleNow;      // bottom middle: the stripe runs along the bottom and the words are centred
                if (centred)
                {
                    if (!bar) barWidth = Math.Min(width - 2 * margin, Math.Max(150 * s, contentWidth + 2 * pad + 8 * s));
                    barHeight += stripe;
                }
                var rect = new RectangleF(margin, bottom - barHeight, barWidth, barHeight);
                if (centred) rect = new RectangleF((width - barWidth) / 2, bottom - barHeight, barWidth, barHeight);

                using (var path = RoundedRect(rect, 8 * s))
                using (var fill = new SolidBrush(Color.FromArgb(settings.BarOpacity * 255 / 100, Settings.FromRgb(settings.BarColor))))
                {
                    g.FillPath(fill, path);
                    var old = g.Clip;
                    g.SetClip(path, CombineMode.Intersect);
                    using (var brush = new SolidBrush(accent))
                    {
                        if (centred) g.FillRectangle(brush, rect.X, rect.Bottom - stripe, rect.Width, stripe);
                        else g.FillRectangle(brush, rect.X, rect.Y, stripe, rect.Height);
                    }
                    g.Clip = old;
                }

                float x = centred ? rect.X + pad : rect.X + stripe + pad;
                float textWidth = centred ? rect.Width - 2 * pad : textLimit;
                float y = rect.Y + pad;
                if (heading.Length > 0)
                {
                    using (var font = new Font("Segoe UI", headingSize, headingStyle, GraphicsUnit.Pixel))
                    using (var brush = new SolidBrush(headingColor))
                    using (var centre = new StringFormat(format) { Alignment = (settings.BarHeadCenter || centred) ? StringAlignment.Center : StringAlignment.Near })
                    {
                        // the wide bar is centred across the whole bar, the small one across its own text
                        float w = centred ? textWidth : settings.BarHeadCenter ? rect.Width - stripe - 2 * pad : textLimit;
                        g.DrawString(headingText, font, brush, new RectangleF(x, y, Math.Min(w, textLimit), headingMeasured.Height), centre);
                    }
                    y += headingMeasured.Height + 2 * s;
                }
                using (var font = new Font("Segoe UI", bodySize, single ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
                using (var bodyFormat = new StringFormat(format) { Alignment = centred ? StringAlignment.Center : StringAlignment.Near })
                    g.DrawString(body, font, Brushes.White, new RectangleF(x, y, centred ? textWidth : textLimit, bodyMeasured.Height + 2), bodyFormat);
            }
        }

        static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            float d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (logoSource != null) logoSource.Dispose();
                if (logoDraw != null) logoDraw.Dispose();
                if (timerLayer != null) timerLayer.Dispose();
                if (slideLayer != null) slideLayer.Dispose();
                if (lyricsLayer != null) lyricsLayer.Dispose();
                if (lowerLayer != null) lowerLayer.Dispose();
                logoSource = null; logoDraw = null; lyricsLayer = null; lowerLayer = null;
            }
        }
    }
}
