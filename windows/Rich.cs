using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;

namespace MultiCam
{
    /// <summary>
    /// Words laid out in lines with some of them in another colour. Used for verse numbers, and for emails and
    /// [[marked words]] in the bars. Markup: verse number = \u0001 12 \u0002, coloured words = [[ ... ]].
    /// </summary>
    public static class Rich
    {
        public const char VerseStart = '\u0001', VerseEnd = '\u0002';

        public class Word
        {
            public string Text;
            public int Kind;               // 0 plain, 1 verse number, 2 coloured
            public bool Break;             // a line break, not a word
            public bool GlueNext;          // stays on the same line as the word after it
            public float X, Y, W;
        }

        static StringFormat Typographic { get { return StringFormat.GenericTypographic; } }

        /// <summary>Removes the markup, keeping the words.</summary>
        public static string Plain(string markup)
        {
            if (markup == null) return "";
            return markup.Replace("[[", "").Replace("]]", "").Replace(VerseStart.ToString(), "").Replace(VerseEnd.ToString(), "");
        }

        public static List<Word> Parse(string markup)
        {
            var words = new List<Word>();
            var current = new System.Text.StringBuilder();
            bool verse = false, mark = false;
            int kind = 0;
            Action flush = delegate
            {
                if (current.Length == 0) return;
                string text = current.ToString();
                current.Length = 0;
                int k = kind;
                if (k == 0 && (text.IndexOf('@') > 0 || text.StartsWith("http", StringComparison.OrdinalIgnoreCase) || text.StartsWith("www.", StringComparison.OrdinalIgnoreCase)))
                    k = 2;
                words.Add(new Word { Text = text, Kind = k });
            };
            markup = markup ?? "";
            for (int i = 0; i < markup.Length; i++)
            {
                char c = markup[i];
                if (c == VerseStart) { flush(); verse = true; kind = 1; continue; }
                if (c == VerseEnd) { flush(); verse = false; kind = mark ? 2 : 0; if (words.Count > 0) words[words.Count - 1].GlueNext = true; continue; }
                if (c == '[' && i + 1 < markup.Length && markup[i + 1] == '[') { flush(); mark = true; if (!verse) kind = 2; i++; continue; }
                if (c == ']' && i + 1 < markup.Length && markup[i + 1] == ']') { flush(); mark = false; if (!verse) kind = 0; i++; continue; }
                if (c == '\n') { flush(); words.Add(new Word { Break = true }); continue; }
                if (char.IsWhiteSpace(c)) { flush(); continue; }
                current.Append(c);
            }
            flush();
            return words;
        }

        /// <summary>Measures and places the words. Returns the height of all the lines.</summary>
        public static float Layout(Graphics g, List<Word> words, Font font, Font bold, Font verseFont, float maxWidth, bool centre, out int lines)
        {
            float space = Math.Max(font.Size * 0.28f, 2f);
            float lineHeight = font.GetHeight(g) * 1.05f;
            foreach (var w in words)
            {
                if (w.Break) continue;
                var f = w.Kind == 1 ? verseFont : w.Kind == 2 ? bold : font;
                w.W = g.MeasureString(w.Text, f, 100000, Typographic).Width;
            }

            lines = 0;
            float x = 0, y = 0;
            int lineStart = 0;
            Action<int> finish = delegate (int end)
            {
                float width = 0;
                for (int k = lineStart; k < end; k++) if (!words[k].Break) width = Math.Max(width, words[k].X + words[k].W);
                float shift = centre ? (maxWidth - width) / 2 : 0;
                if (shift < 0) shift = 0;
                for (int k = lineStart; k < end; k++) words[k].X += shift;
            };

            bool any = false;
            for (int i = 0; i < words.Count; i++)
            {
                var w = words[i];
                if (w.Break)
                {
                    finish(i);
                    x = 0; y += lineHeight; lineStart = i + 1; any = false;
                    continue;
                }
                float need = w.W;
                if (w.GlueNext && i + 1 < words.Count && !words[i + 1].Break) need += verseFont.Size * 0.12f + words[i + 1].W;
                if (any && x + space + need > maxWidth)
                {
                    finish(i);
                    x = 0; y += lineHeight; lineStart = i; any = false;
                }
                if (any) x += space;
                w.X = x; w.Y = y;
                x += w.W;
                if (w.GlueNext) x += verseFont.Size * 0.12f - space;      // the next word follows with no gap, apart from a hair
                any = true;
                if (!any) lines++;
            }
            finish(words.Count);

            // count the lines
            float lastY = -1;
            lines = 0;
            foreach (var w in words)
            {
                if (w.Break) continue;
                if (w.Y != lastY) { lines++; lastY = w.Y; }
            }
            float bottomY = 0;
            foreach (var w in words) if (!w.Break) bottomY = Math.Max(bottomY, w.Y + lineHeight);
            return bottomY;
        }

        public static void Draw(Graphics g, List<Word> words, Font font, Font bold, Font verseFont, float x0, float y0,
                                Color plain, Color verseColor, Color markColor, int shadowAlpha, float shadow)
        {
            float lineHeight = font.GetHeight(g) * 1.05f;
            using (var shadowBrush = new SolidBrush(Color.FromArgb(shadowAlpha, 0, 0, 0)))
            using (var plainBrush = new SolidBrush(plain))
            using (var verseBrush = new SolidBrush(verseColor))
            using (var markBrush = new SolidBrush(markColor))
            {
                foreach (var w in words)
                {
                    if (w.Break) continue;
                    var f = w.Kind == 1 ? verseFont : w.Kind == 2 ? bold : font;
                    var brush = w.Kind == 1 ? verseBrush : w.Kind == 2 ? markBrush : plainBrush;
                    float y = y0 + w.Y + (w.Kind == 1 ? -lineHeight * 0.12f : 0f);
                    if (shadowAlpha > 0) g.DrawString(w.Text, f, shadowBrush, x0 + w.X + shadow, y + shadow, Typographic);
                    g.DrawString(w.Text, f, brush, x0 + w.X, y, Typographic);
                }
            }
        }
    }
}
