using System;
using System.IO;

namespace MultiCam
{
    public class Settings
    {
        public int Width = 640;
        public int Height = 480;
        public bool Fade;
        public bool OnTop;
        public int RecordQuality = 1;    // 0 small, 1 good, 2 better
        public int PartMinutes = 10;     // 5, 10 or 20

        public static string DataFolder
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MultiCam");
            }
        }

        static string FilePath { get { return Path.Combine(DataFolder, "settings.txt"); } }

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                foreach (var line in File.ReadAllLines(FilePath))
                {
                    if (line == "size=1024x768") { s.Width = 1024; s.Height = 768; }
                    if (line == "fade=1") s.Fade = true;
                    if (line == "ontop=1") s.OnTop = true;
                    if (line.StartsWith("quality=")) s.RecordQuality = Clamp(ToInt(line.Substring(8), 1), 0, 2);
                    if (line.StartsWith("part="))
                    {
                        int minutes = ToInt(line.Substring(5), 10);
                        s.PartMinutes = (minutes == 5 || minutes == 20) ? minutes : 10;
                    }
                }
            }
            catch (Exception) { /* first run: use defaults */ }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(DataFolder);
                File.WriteAllLines(FilePath, new[] {
                    "size=" + Width + "x" + Height,
                    "fade=" + (Fade ? "1" : "0"),
                    "ontop=" + (OnTop ? "1" : "0"),
                    "quality=" + RecordQuality,
                    "part=" + PartMinutes });
            }
            catch (Exception) { /* settings are a convenience only */ }
        }

        public static int ToInt(string text, int fallback)
        {
            int value;
            return int.TryParse(text, out value) ? value : fallback;
        }

        public static int Clamp(int value, int low, int high)
        {
            return value < low ? low : value > high ? high : value;
        }
    }
}
