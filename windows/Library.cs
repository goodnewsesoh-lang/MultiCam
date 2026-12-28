using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Text;

namespace MultiCam
{
    /// <summary>Saved texts (songs, sermon notes): one small .txt file each, in the MultiCam data folder.</summary>
    public class TextLibrary
    {
        readonly string folder;

        public TextLibrary(string folder) { this.folder = folder; }

        public List<string> Names()
        {
            var names = new List<string>();
            try
            {
                if (Directory.Exists(folder))
                    foreach (var file in Directory.GetFiles(folder, "*.txt"))
                        names.Add(Path.GetFileNameWithoutExtension(file));
            }
            catch (Exception) { }
            names.Sort(StringComparer.CurrentCultureIgnoreCase);
            return names;
        }

        public string Load(string name)
        {
            try { return File.ReadAllText(Path.Combine(folder, Clean(name) + ".txt"), Encoding.UTF8); }
            catch (Exception) { return ""; }
        }

        /// <summary>Saves the text and returns the name it was saved under.</summary>
        public string Save(string name, string text)
        {
            name = Clean(name);
            if (name.Length == 0) throw new InvalidOperationException("Type a title first.");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, name + ".txt"), text ?? "", new UTF8Encoding(false));
            return name;
        }

        public void Delete(string name)
        {
            try { File.Delete(Path.Combine(folder, Clean(name) + ".txt")); } catch (Exception) { }
        }

        public static string Clean(string name)
        {
            var text = new StringBuilder();
            foreach (char c in name ?? "")
                text.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == ' ' ? c : ' ');
            string result = string.Join(" ", text.ToString().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
            return result.Length > 60 ? result.Substring(0, 60).Trim() : result;
        }

        /// <summary>The slides of a song: parts separated by a blank line.</summary>
        public static List<string> Slides(string text)
        {
            var slides = new List<string>();
            var current = new List<string>();
            foreach (var raw in (text ?? "").Replace("\r", "").Split('\n'))
            {
                string line = raw.TrimEnd();
                if (line.Trim().Length == 0)
                {
                    if (current.Count > 0) { slides.Add(string.Join("\n", current.ToArray())); current.Clear(); }
                }
                else current.Add(line.Trim());
            }
            if (current.Count > 0) slides.Add(string.Join("\n", current.ToArray()));
            return slides;
        }

        /// <summary>The points of sermon notes: one per line. "Heading | point" gives a heading of its own.</summary>
        public static List<string> Points(string text)
        {
            var points = new List<string>();
            foreach (var raw in (text ?? "").Replace("\r", "").Split('\n'))
                if (raw.Trim().Length > 0) points.Add(raw.Trim());
            return points;
        }
    }

    /// <summary>The order of service: a list of "heading | second line" items for the lower third.</summary>
    public class OrderOfService
    {
        readonly string file;
        public readonly List<string[]> Items = new List<string[]>();

        public OrderOfService(string folder)
        {
            file = Path.Combine(folder, "order-of-service.txt");
            bool loaded = false;
            try
            {
                if (File.Exists(file))
                {
                    foreach (var line in File.ReadAllLines(file, Encoding.UTF8))
                    {
                        if (line.Trim().Length == 0) continue;
                        int bar = line.IndexOf('|');
                        Items.Add(bar < 0 ? new[] { line.Trim(), "" } : new[] { line.Substring(0, bar).Trim(), line.Substring(bar + 1).Trim() });
                    }
                    loaded = true;
                }
            }
            catch (Exception) { }
            if (!loaded)
                foreach (var heading in new[] { "Praise and Worship", "Testimonies", "Offering", "The Word", "Announcements", "Closing Prayer" })
                    Items.Add(new[] { heading, "" });
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                var lines = new List<string>();
                foreach (var item in Items) lines.Add(item[0] + "|" + item[1]);
                File.WriteAllLines(file, lines.ToArray(), new UTF8Encoding(false));
            }
            catch (Exception) { }
        }
    }

    /// <summary>Saved church logos: copies of the pictures the user chose, kept as PNG.</summary>
    public class LogoLibrary
    {
        readonly string folder;

        public LogoLibrary(string folder) { this.folder = folder; }

        public List<string> Names()
        {
            var names = new List<string>();
            try
            {
                if (Directory.Exists(folder))
                    foreach (var file in Directory.GetFiles(folder, "*.png"))
                        names.Add(Path.GetFileNameWithoutExtension(file));
            }
            catch (Exception) { }
            names.Sort(StringComparer.CurrentCultureIgnoreCase);
            return names;
        }

        /// <summary>Copies the picture into the library and returns the name it got.</summary>
        public string Import(string path)
        {
            string name = TextLibrary.Clean(Path.GetFileNameWithoutExtension(path));
            if (name.Length == 0) name = "Logo";
            Directory.CreateDirectory(folder);
            string target = name;
            for (int n = 2; File.Exists(Path.Combine(folder, target + ".png")); n++) target = name + " " + n;
            using (var source = Image.FromFile(path))
            {
                double scale = Math.Min(1.0, 800.0 / Math.Max(source.Width, source.Height));
                int w = Math.Max(1, (int)Math.Round(source.Width * scale));
                int h = Math.Max(1, (int)Math.Round(source.Height * scale));
                using (var copy = new Bitmap(w, h, PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(copy))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.DrawImage(source, 0, 0, w, h);
                    }
                    copy.Save(Path.Combine(folder, target + ".png"), ImageFormat.Png);
                }
            }
            return target;
        }

        public void Remove(string name)
        {
            try { File.Delete(Path.Combine(folder, TextLibrary.Clean(name) + ".png")); } catch (Exception) { }
        }

        public Bitmap Load(string name)
        {
            try
            {
                using (var stream = new FileStream(Path.Combine(folder, TextLibrary.Clean(name) + ".png"), FileMode.Open, FileAccess.Read))
                using (var image = Image.FromStream(stream))
                    return new Bitmap(image);
            }
            catch (Exception) { return null; }
        }
    }
}
