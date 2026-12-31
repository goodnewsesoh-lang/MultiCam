using System;
using System.Drawing;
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

        // church logo on the on-air picture
        public string LogoName = "";
        public int LogoCorner = 1;       // 0 top left, 1 top right, 2 bottom left, 3 bottom right
        public int LogoSize = 14;        // percent of the picture width
        public int LogoOpacity = 100;    // percent
        public bool LogoOn = true;
        public int AccentIndex;          // colour of the lower third and sermon bar: 0 to 4 are the ready colours, 5 is AccentCustom
        public int AccentCustom = 0x568CFF;           // RGB

        // lower third, sermon bar and scripture bar
        public int BarColor = 0x0C101C;               // RGB of the bar behind the white text
        public int BarOpacity = 88;                   // percent
        public int BarHeadColor = -1;                 // RGB of the heading, -1 = same as the accent
        public bool BarHeadItalic, BarHeadUnderline, BarHeadCenter;
        public bool LowerMiddle;                      // lower third in the middle of the screen (the scripture bar stays at the bottom)
        public int AnimStyle = 1;                     // bars coming and going: 0 none, 1 slide from the left, 2 slide up, 3 fade
        public int AnimMs = 450;

        // announcement slide
        public int AnnounceColor = 0x141C38;          // RGB
        public int SplitPercent = 50;                 // beside the camera: how much of the screen the text takes (30 to 70)
        public bool SplitFit;                         // beside the camera: show the whole camera picture (with bars) instead of filling the space
        public bool AnnounceSplit;                    // the announcement sits beside the camera
        public int AnnounceOpacity = 100;             // percent, less than 100 lets the camera show through
        public int AnnounceHeadColor = -1;            // -1 = same as the accent
        public bool AnnounceHeadItalic, AnnounceHeadUnderline;

        // switching between cameras: 0 cut, 1 fade, 2 dip to black, 3 wipe right, 4 wipe left, 5 slide, 6 zoom
        public int Transition;
        public int TransitionMs = 400;

        public static Color FromRgb(int rgb) { return Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }
        public static int ToRgb(Color c) { return (c.R << 16) | (c.G << 8) | c.B; }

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
                    if (line == "fade=1") { s.Fade = true; if (s.Transition == 0) s.Transition = 1; }
                    if (line == "ontop=1") s.OnTop = true;
                    if (line.StartsWith("quality=")) s.RecordQuality = Clamp(ToInt(line.Substring(8), 1), 0, 2);
                    if (line.StartsWith("logo=")) s.LogoName = line.Substring(5).Trim();
                    if (line.StartsWith("logocorner=")) s.LogoCorner = Clamp(ToInt(line.Substring(11), 1), 0, 3);
                    if (line.StartsWith("logosize=")) s.LogoSize = Clamp(ToInt(line.Substring(9), 14), 5, 40);
                    if (line.StartsWith("logoopacity=")) s.LogoOpacity = Clamp(ToInt(line.Substring(12), 100), 20, 100);
                    if (line == "logoon=0") s.LogoOn = false;
                    if (line.StartsWith("accent=")) s.AccentIndex = Clamp(ToInt(line.Substring(7), 0), 0, 5);
                    int eq = line.IndexOf('=');
                    if (eq > 0)
                    {
                        string key = line.Substring(0, eq), value = line.Substring(eq + 1).Trim();
                        int n = ToInt(value, int.MinValue);
                        bool on = value == "1";
                        switch (key)
                        {
                            case "accentcustom": if (n >= 0) s.AccentCustom = n & 0xFFFFFF; break;
                            case "barcolor": if (n >= 0) s.BarColor = n & 0xFFFFFF; break;
                            case "baropacity": if (n != int.MinValue) s.BarOpacity = Clamp(n, 10, 100); break;
                            case "barheadcolor": if (n != int.MinValue) s.BarHeadColor = n < 0 ? -1 : n & 0xFFFFFF; break;
                            case "barheaditalic": s.BarHeadItalic = on; break;
                            case "barheadunderline": s.BarHeadUnderline = on; break;
                            case "barheadcenter": s.BarHeadCenter = on; break;
                            case "lowermiddle": s.LowerMiddle = on; break;
                            case "animstyle": if (n != int.MinValue) s.AnimStyle = Clamp(n, 0, 3); break;
                            case "animms": if (n != int.MinValue) s.AnimMs = Clamp(n, 100, 2000); break;
                            case "announcecolor": if (n >= 0) s.AnnounceColor = n & 0xFFFFFF; break;
                            case "announceopacity": if (n != int.MinValue) s.AnnounceOpacity = Clamp(n, 0, 100); break;
                            case "announceheadcolor": if (n != int.MinValue) s.AnnounceHeadColor = n < 0 ? -1 : n & 0xFFFFFF; break;
                            case "announceheaditalic": s.AnnounceHeadItalic = on; break;
                            case "announceheadunderline": s.AnnounceHeadUnderline = on; break;
                            case "splitpercent": if (n != int.MinValue) s.SplitPercent = Clamp(n, 30, 70); break;
                            case "splitfit": s.SplitFit = on; break;
                            case "announcesplit": s.AnnounceSplit = on; break;
                            case "transition": if (n != int.MinValue) { s.Transition = Clamp(n, 0, 6); s.Fade = s.Transition != 0; } break;
                            case "transitionms": if (n != int.MinValue) s.TransitionMs = Clamp(n, 100, 3000); break;
                        }
                    }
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
                    "fade=" + (Transition != 0 ? "1" : "0"),
                    "ontop=" + (OnTop ? "1" : "0"),
                    "quality=" + RecordQuality,
                    "part=" + PartMinutes,
                    "logo=" + (LogoName ?? ""),
                    "logocorner=" + LogoCorner,
                    "logosize=" + LogoSize,
                    "logoopacity=" + LogoOpacity,
                    "logoon=" + (LogoOn ? "1" : "0"),
                    "accent=" + AccentIndex,
                    "accentcustom=" + AccentCustom,
                    "barcolor=" + BarColor,
                    "baropacity=" + BarOpacity,
                    "barheadcolor=" + BarHeadColor,
                    "barheaditalic=" + (BarHeadItalic ? "1" : "0"),
                    "barheadunderline=" + (BarHeadUnderline ? "1" : "0"),
                    "barheadcenter=" + (BarHeadCenter ? "1" : "0"),
                    "lowermiddle=" + (LowerMiddle ? "1" : "0"),
                    "animstyle=" + AnimStyle,
                    "animms=" + AnimMs,
                    "announcecolor=" + AnnounceColor,
                    "announceopacity=" + AnnounceOpacity,
                    "announceheadcolor=" + AnnounceHeadColor,
                    "announceheaditalic=" + (AnnounceHeadItalic ? "1" : "0"),
                    "announceheadunderline=" + (AnnounceHeadUnderline ? "1" : "0"),
                    "splitpercent=" + SplitPercent,
                    "splitfit=" + (SplitFit ? "1" : "0"),
                    "announcesplit=" + (AnnounceSplit ? "1" : "0"),
                    "transition=" + Transition,
                    "transitionms=" + TransitionMs });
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
