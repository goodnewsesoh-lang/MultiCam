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
        Bitmap textLayer;
        bool textDirty = true;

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

        public void ShowLower(int kind, string heading, string body)
        {
            lock (gate)
            {
                lowerKind = kind;
                lowerHeading = (heading ?? "").Trim();
                lowerBody = (body ?? "").Trim();
                lowerOn = lowerHeading.Length > 0 || lowerBody.Length > 0;
                textDirty = true;
            }
        }

        public void HideLower() { lock (gate) { lowerOn = false; textDirty = true; } }

        public void ToggleLower()
        {
            lock (gate)
            {
                if (lowerOn) lowerOn = false;
                else if (lowerHeading.Length > 0 || lowerBody.Length > 0) lowerOn = true;
                textDirty = true;
            }
        }

        /// <summary>Call after the accent colour changed.</summary>
        public void StyleChanged() { lock (gate) textDirty = true; }

        /// <summary>Call after the logo, its place, size or see-through setting changed.</summary>
        public void LogoChanged() { lock (gate) logoDirty = true; }

        public bool LogoAvailable { get { lock (gate) { if (logoDirty) BuildLogo(); return logoDraw != null; } } }

        // ---------------------------------------------------------------- drawing

        /// <summary>Draws everything onto the finished camera picture. The logo goes away on the black screen.</summary>
        public void Draw(Graphics g, bool black)
        {
            lock (gate)
            {
                if (lyricsOn || lowerOn)
                {
                    if (textDirty) BuildText();
                    if (textLayer != null) g.DrawImageUnscaled(textLayer, 0, 0);
                }
                if (!black && settings.LogoOn)
                {
                    if (logoDirty) BuildLogo();
                    if (logoDraw != null) g.DrawImageUnscaled(logoDraw, logoX, logoY);
                }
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
            if (textLayer == null) textLayer = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(textLayer))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                float s = height / 480f;
                float bottom = height - 22 * s;
                if (lyricsOn && lyrics.Length > 0) bottom = DrawLyrics(g, s, bottom) - 12 * s;
                if (lowerOn) DrawLower(g, s, bottom);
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
            Color accent = AccentColors[Math.Max(0, Math.Min(AccentColors.Length - 1, settings.AccentIndex))];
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
                if (heading.Length > 0)
                {
                    using (var font = new Font("Segoe UI", headingSize, FontStyle.Bold, GraphicsUnit.Pixel))
                        headingMeasured = g.MeasureString(headingText, font, (int)textLimit, format);
                }

                float contentWidth = Math.Max(bodyMeasured.Width, headingMeasured.Width);
                float barWidth = bar ? width - 2 * margin : Math.Min(width - 2 * margin, Math.Max(150 * s, contentWidth + 2 * pad + stripe + 8 * s));
                float barHeight = 2 * pad + bodyMeasured.Height + (heading.Length > 0 ? headingMeasured.Height + 2 * s : 0);
                var rect = new RectangleF(margin, bottom - barHeight, barWidth, barHeight);

                using (var path = RoundedRect(rect, 8 * s))
                using (var fill = new SolidBrush(Color.FromArgb(224, 12, 16, 28)))
                {
                    g.FillPath(fill, path);
                    var old = g.Clip;
                    g.SetClip(path, CombineMode.Intersect);
                    using (var brush = new SolidBrush(accent)) g.FillRectangle(brush, rect.X, rect.Y, stripe, rect.Height);
                    g.Clip = old;
                }

                float x = rect.X + stripe + pad;
                float y = rect.Y + pad;
                if (heading.Length > 0)
                {
                    using (var font = new Font("Segoe UI", headingSize, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var brush = new SolidBrush(accent))
                        g.DrawString(headingText, font, brush, new RectangleF(x, y, textLimit, headingMeasured.Height), format);
                    y += headingMeasured.Height + 2 * s;
                }
                using (var font = new Font("Segoe UI", bodySize, single ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
                    g.DrawString(body, font, Brushes.White, new RectangleF(x, y, textLimit, bodyMeasured.Height + 2), format);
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
                if (textLayer != null) textLayer.Dispose();
                logoSource = null; logoDraw = null; textLayer = null;
            }
        }
    }
}
