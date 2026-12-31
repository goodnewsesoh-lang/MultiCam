using System;
using System.Collections.Generic;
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

        // other logos: the second one in a corner, and the two along the bottom of the beside-camera screen
        class LogoSlot
        {
            public string Key = "";
            public Bitmap Picture;
            public void Clear() { if (Picture != null) Picture.Dispose(); Picture = null; Key = ""; }
        }
        readonly LogoSlot logo2 = new LogoSlot(), splitA = new LogoSlot(), splitB = new LogoSlot();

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
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                int alpha = settings.AnnounceOpacity * 255 / 100;
                if (alpha > 0)
                    using (var brush = new SolidBrush(Color.FromArgb(alpha, Settings.FromRgb(settings.AnnounceColor))))
                        g.FillRectangle(brush, 0, 0, width, height);
                float s = height / 480f;
                RectangleF frame;
                if (split)
                {
                    var cam = SplitCameraRect();
                    float left = cam.Right + 22 * s, right = width - 28 * s;
                    frame = new RectangleF(left, cam.Y, right - left, cam.Height);
                }
                else
                {
                    float margin = 50 * s;
                    frame = new RectangleF(margin, margin, width - 2 * margin, height - 2 * margin);
                }

                heading = heading ?? "";
                text = text ?? "";
                bool top = settings.HeadPos == 0;
                float headMax = split ? 30 * s : 44 * s;
                using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    float headSize = heading.Length > 0 ? headMax : 0, headHeight = 0;
                    if (heading.Length > 0)
                    {
                        while (true)
                        {
                            using (var font = new Font("Segoe UI", headSize, headStyle, GraphicsUnit.Pixel))
                            {
                                var m = g.MeasureString(heading, font, (int)frame.Width, format);
                                if (m.Height <= frame.Height * 0.3f || headSize < 14 * s) { headHeight = m.Height; break; }
                            }
                            headSize -= 2 * s;
                        }
                    }
                    float gap = heading.Length > 0 && text.Length > 0 ? 16 * s : 0;

                    // the words, with coloured verse numbers
                    float bodySize = (split ? 32 : 36) * s, bodyHeight = 0;
                    List<Rich.Word> words = null;
                    Font bodyFont = null, boldFont = null, verseFont = null;
                    try
                    {
                        if (text.Length > 0)
                        {
                            words = Rich.Parse(text);
                            float room = frame.Height - headHeight - gap;
                            while (true)
                            {
                                if (bodyFont != null) { bodyFont.Dispose(); boldFont.Dispose(); verseFont.Dispose(); }
                                bodyFont = new Font("Segoe UI", bodySize, FontStyle.Regular, GraphicsUnit.Pixel);
                                boldFont = new Font("Segoe UI", bodySize, FontStyle.Bold, GraphicsUnit.Pixel);
                                verseFont = new Font("Segoe UI", bodySize * 0.62f, FontStyle.Bold, GraphicsUnit.Pixel);
                                int lines;
                                float h = Rich.Layout(g, words, bodyFont, boldFont, verseFont, frame.Width, true, out lines);
                                if (h <= room || bodySize < 12 * s) { bodyHeight = Math.Min(h, room); break; }
                                bodySize -= 2 * s;
                            }
                        }

                        float blockTop = frame.Y + (frame.Height - headHeight - gap - bodyHeight) / 2;
                        float headY = top ? blockTop : blockTop + bodyHeight + gap;
                        float bodyY = top ? blockTop + headHeight + gap : blockTop;
                        float shadow = Math.Max(1.5f, 2 * s);
                        int shadowAlpha = alpha < 200 ? 170 : 90;

                        if (heading.Length > 0)
                        {
                            using (var font = new Font("Segoe UI", headSize, headStyle, GraphicsUnit.Pixel))
                            {
                                using (var edge = new SolidBrush(Color.FromArgb(shadowAlpha, 0, 0, 0)))
                                    g.DrawString(heading, font, edge, new RectangleF(frame.X + shadow, headY + shadow, frame.Width, headHeight), format);
                                using (var brush = new SolidBrush(headColor))
                                    g.DrawString(heading, font, brush, new RectangleF(frame.X, headY, frame.Width, headHeight), format);
                            }
                        }
                        if (words != null)
                            Rich.Draw(g, words, bodyFont, boldFont, verseFont, frame.X, bodyY, Color.White,
                                      Settings.FromRgb(settings.VerseNumColor), Settings.FromRgb(settings.HighlightColor), shadowAlpha, shadow);
                    }
                    finally
                    {
                        if (bodyFont != null) { bodyFont.Dispose(); boldFont.Dispose(); verseFont.Dispose(); }
                    }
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
        public void LogoChanged() { lock (gate) { logoDirty = true; logo2.Clear(); splitA.Clear(); splitB.Clear(); } }

        public bool LogoAvailable { get { lock (gate) { if (logoDirty) BuildLogo(); return logoDraw != null; } } }

        // ---------------------------------------------------------------- drawing

        /// <summary>Draws everything onto the finished camera picture. The logo goes away on the black screen.</summary>
        public void Draw(Graphics g, bool black, Bitmap camera = null)
        {
            lock (gate)
            {
                if (slideLayer != null && !black)
                {
                    g.DrawImageUnscaled(slideLayer, 0, 0);
                    if (slideSplit)
                    {
                        if (camera != null) DrawSplitCamera(g, camera);
                        DrawBottomLogos(g, new Rectangle(0, (int)(height * 0.70), width, (int)(height * 0.25)));
                    }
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
                if (!black)
                {
                    if (settings.LogoOn)
                    {
                        if (logoDirty) BuildLogo();
                        if (logoDraw != null) g.DrawImageUnscaled(logoDraw, logoX, logoY);
                    }
                    DrawSecondLogo(g);
                }
            }
        }

        /// <summary>Where the camera sits on the beside-camera screen: a window on the left.</summary>
        Rectangle SplitCameraRect()
        {
            int w = width * Settings.Clamp(settings.SplitCamPercent, 15, 40) / 100;
            return new Rectangle((int)(width * 0.04), (int)(height * 0.08), w, (int)(height * 0.58));
        }

        /// <summary>Camera picture in its window on the left of the beside-camera screen.</summary>
        void DrawSplitCamera(Graphics g, Bitmap camera)
        {
            var r = SplitCameraRect();
            g.FillRectangle(Brushes.Black, r);
            var oldClip = g.Clip;
            g.SetClip(r, CombineMode.Intersect);
            if (settings.SplitFit)
            {
                g.InterpolationMode = InterpolationMode.Bilinear;
                g.DrawImage(camera, Phone.Fit(new Size(width, height), r));
            }
            else
            {
                // fill the window: the middle of the picture, the rest is cut off
                double wanted = (double)r.Width / r.Height, have = (double)width / height;
                int sw, sh;
                if (have > wanted) { sh = height; sw = (int)Math.Round(height * wanted); }
                else { sw = width; sh = (int)Math.Round(width / wanted); }
                g.InterpolationMode = InterpolationMode.Bilinear;
                g.DrawImage(camera, r, (width - sw) / 2, (height - sh) / 2, sw, sh, GraphicsUnit.Pixel);
            }
            g.Clip = oldClip;
            using (var pen = new Pen(Color.FromArgb(90, 255, 255, 255), Math.Max(1f, height / 480f))) g.DrawRectangle(pen, r);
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

        /// <summary>A logo scaled to fit inside w x h, with the see-through setting applied. Kept until the settings change.</summary>
        Bitmap SlotPicture(LogoSlot slot, string name, int w, int h, int opacity)
        {
            if (string.IsNullOrEmpty(name)) { slot.Clear(); return null; }
            string key = name + "|" + w + "|" + h + "|" + opacity;
            if (slot.Key == key) return slot.Picture;
            slot.Clear();
            slot.Key = key;
            using (var source = Logos.Load(name))
            {
                if (source == null) return null;
                double scale = Math.Min(w / (double)source.Width, h / (double)source.Height);
                int pw = Math.Max(2, (int)Math.Round(source.Width * scale)), ph = Math.Max(2, (int)Math.Round(source.Height * scale));
                var picture = new Bitmap(pw, ph, PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(picture))
                using (var attributes = new ImageAttributes())
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.Clear(Color.Transparent);
                    attributes.SetColorMatrix(new ColorMatrix { Matrix33 = opacity / 100f });
                    g.DrawImage(source, new Rectangle(0, 0, pw, ph), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel, attributes);
                }
                slot.Picture = picture;
            }
            return slot.Picture;
        }

        void DrawSecondLogo(Graphics g)
        {
            if (!settings.Logo2On) return;
            var picture = SlotPicture(logo2, settings.Logo2Name, (int)(width * settings.Logo2Size / 100.0), (int)(height * 0.30), settings.Logo2Opacity);
            if (picture == null) return;
            int margin = (int)Math.Round(14 * height / 480.0);
            bool right = settings.Logo2Corner == 1 || settings.Logo2Corner == 3;
            bool bottom = settings.Logo2Corner >= 2;
            g.DrawImageUnscaled(picture, right ? width - picture.Width - margin : margin, bottom ? height - picture.Height - margin : margin);
        }

        /// <summary>The two bottom logos of the beside-camera screen, side by side and centred in the area.</summary>
        public void DrawBottomLogos(Graphics g, Rectangle area)
        {
            lock (gate)
            {
                int h = Math.Min(area.Height, (int)(height * Settings.Clamp(settings.SplitLogoHeight, 6, 30) / 100.0));
                int maxW = (int)(width * 0.3);
                var a = SlotPicture(splitA, settings.SplitLogoA, maxW, h, 100);
                var b = SlotPicture(splitB, settings.SplitLogoB, maxW, h, 100);
                int gap = (int)(24 * height / 480.0);
                int total = (a != null ? a.Width : 0) + (b != null ? b.Width : 0) + (a != null && b != null ? gap : 0);
                int x = area.X + (area.Width - total) / 2;
                int y = area.Y + (area.Height - h) / 2;
                if (a != null) { g.DrawImageUnscaled(a, x, y + (h - a.Height) / 2); x += a.Width + gap; }
                if (b != null) g.DrawImageUnscaled(b, x, y + (h - b.Height) / 2);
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

        static Color TextOn(Color back)
        {
            double luminance = 0.299 * back.R + 0.587 * back.G + 0.114 * back.B;
            return luminance > 150 ? Color.FromArgb(14, 18, 30) : Color.White;
        }

        /// <summary>Style 2: a dark box with white capital letters and a small coloured tag under it (MESSAGE, THEME...).</summary>
        void DrawLowerTag(Graphics g, float s, float bottom)
        {
            string main = (lowerHeading.Length > 0 ? lowerHeading : lowerBody);
            string tag = lowerHeading.Length > 0 ? lowerBody : "";
            main = Rich.Plain(main).ToUpperInvariant();
            tag = Rich.Plain(tag).ToUpperInvariant();
            Color tagColor = Settings.FromRgb(settings.TagColor);
            float margin = 22 * s, pad = 14 * s;
            float maxWidth = width - 2 * margin - 2 * pad;
            using (var format = new StringFormat(StringFormat.GenericDefault))
            {
                float size = 24 * s;
                SizeF measured;
                while (true)
                {
                    using (var font = new Font("Segoe UI", size, FontStyle.Bold, GraphicsUnit.Pixel))
                    {
                        measured = g.MeasureString(main, font, (int)maxWidth, format);
                        if (measured.Height <= font.Height * 2 + 2 || size <= 13 * s) break;
                    }
                    size -= 1f * s;
                }
                float boxWidth = Math.Min(width - 2 * margin, measured.Width + 2 * pad + 6 * s);
                float boxHeight = measured.Height + 2 * pad - 6 * s;

                float tagHeight = 0, tagWidth = 0;
                SizeF tagMeasured = SizeF.Empty;
                using (var tagFont = new Font("Segoe UI", 13 * s, FontStyle.Bold, GraphicsUnit.Pixel))
                {
                    if (tag.Length > 0)
                    {
                        tagMeasured = g.MeasureString(tag, tagFont, 10000, format);
                        tagHeight = tagMeasured.Height + 6 * s;
                        tagWidth = tagMeasured.Width + 22 * s;
                    }
                    float x = lowerMiddleNow ? (width - boxWidth) / 2 : margin;
                    float top = bottom - boxHeight - tagHeight;
                    var box = new RectangleF(x, top, boxWidth, boxHeight);
                    using (var path = RoundedRect(box, 4 * s))
                    using (var fill = new SolidBrush(Color.FromArgb(settings.BarOpacity * 255 / 100, Settings.FromRgb(settings.BarColor))))
                        g.FillPath(fill, path);
                    using (var font = new Font("Segoe UI", size, FontStyle.Bold, GraphicsUnit.Pixel))
                        g.DrawString(main, font, Brushes.White, new RectangleF(x + pad, top + pad - 3 * s, maxWidth, measured.Height + 2), format);
                    if (tag.Length > 0)
                    {
                        var tagBox = new RectangleF(x, top + boxHeight, tagWidth, tagHeight);
                        using (var fill = new SolidBrush(tagColor)) g.FillRectangle(fill, tagBox);
                        using (var brush = new SolidBrush(TextOn(tagColor)))
                        using (var centre = new StringFormat(format) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                            g.DrawString(tag, tagFont, brush, tagBox, centre);
                    }
                }
            }
        }

        /// <summary>Style 3: a long bar across the screen with a coloured tab on top, for information in several lines.</summary>
        void DrawLowerInfo(Graphics g, float s, float bottom)
        {
            string tab = lowerBody.Length > 0 ? Rich.Plain(lowerHeading).ToUpperInvariant() : "";
            string body = lowerBody.Length > 0 ? lowerBody : lowerHeading;
            Color tagColor = Settings.FromRgb(settings.TagColor);
            float margin = 22 * s, pad = 12 * s;
            float barWidth = width - 2 * margin, maxWidth = barWidth - 2 * pad;
            var words = Rich.Parse(body);
            float size = 21 * s, textHeight = 0;
            Font font = null, bold = null, verse = null;
            try
            {
                while (true)
                {
                    if (font != null) { font.Dispose(); bold.Dispose(); verse.Dispose(); }
                    font = new Font("Segoe UI", size, FontStyle.Regular, GraphicsUnit.Pixel);
                    bold = new Font("Segoe UI", size, FontStyle.Bold, GraphicsUnit.Pixel);
                    verse = new Font("Segoe UI", size * 0.62f, FontStyle.Bold, GraphicsUnit.Pixel);
                    int lines;
                    textHeight = Rich.Layout(g, words, font, bold, verse, maxWidth, false, out lines);
                    if (lines <= 4 || size <= 12 * s) break;
                    size -= 1f * s;
                }

                float tabHeight = 0, tabWidth = 0;
                SizeF tabMeasured = SizeF.Empty;
                using (var tabFont = new Font("Segoe UI", 14 * s, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var format = new StringFormat(StringFormat.GenericDefault))
                {
                    if (tab.Length > 0)
                    {
                        tabMeasured = g.MeasureString(tab, tabFont, 10000, format);
                        tabHeight = tabMeasured.Height + 6 * s;
                        tabWidth = Math.Min(barWidth, tabMeasured.Width + 22 * s);
                    }
                    float barHeight = textHeight + 2 * pad - 2 * s;
                    float top = bottom - barHeight - tabHeight;
                    if (tab.Length > 0)
                    {
                        var tabBox = new RectangleF(margin, top, tabWidth, tabHeight);
                        using (var fill = new SolidBrush(tagColor)) g.FillRectangle(fill, tabBox);
                        using (var brush = new SolidBrush(TextOn(tagColor)))
                        using (var centre = new StringFormat(format) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                            g.DrawString(tab, tabFont, brush, tabBox, centre);
                    }
                    var bar = new RectangleF(margin, top + tabHeight, barWidth, barHeight);
                    using (var fill = new SolidBrush(Color.FromArgb(settings.BarOpacity * 255 / 100, Settings.FromRgb(settings.BarColor))))
                        g.FillRectangle(fill, bar);
                    Rich.Draw(g, words, font, bold, verse, bar.X + pad, bar.Y + pad - 1 * s, Color.White,
                              Settings.FromRgb(settings.VerseNumColor), Settings.FromRgb(settings.HighlightColor), 0, 0);
                }
            }
            finally
            {
                if (font != null) { font.Dispose(); bold.Dispose(); verse.Dispose(); }
            }
        }

        void DrawLower(Graphics g, float s, float bottom)
        {
            if (lowerKind == 2) { DrawLowerTag(g, s, bottom); return; }
            if (lowerKind == 3) { DrawLowerInfo(g, s, bottom); return; }
            Color accent = AccentOf(settings);
            bool bar = lowerKind == 1;
            float margin = 22 * s, pad = 12 * s, stripe = 6 * s;
            float textLimit = width - 2 * margin - 2 * pad - stripe;
            string heading = Rich.Plain(lowerHeading), body = Rich.Plain(lowerBody);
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
                logo2.Clear(); splitA.Clear(); splitB.Clear();
                if (timerLayer != null) timerLayer.Dispose();
                if (slideLayer != null) slideLayer.Dispose();
                if (lyricsLayer != null) lyricsLayer.Dispose();
                if (lowerLayer != null) lowerLayer.Dispose();
                logoSource = null; logoDraw = null; lyricsLayer = null; lowerLayer = null;
            }
        }
    }
}
