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

        static string FilePath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                    "MultiCam", "settings.txt");
            }
        }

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
                }
            }
            catch (Exception) { /* first run: use defaults */ }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllLines(FilePath, new[] {
                    "size=" + Width + "x" + Height,
                    "fade=" + (Fade ? "1" : "0"),
                    "ontop=" + (OnTop ? "1" : "0") });
            }
            catch (Exception) { /* settings are a convenience only */ }
        }
    }
}
