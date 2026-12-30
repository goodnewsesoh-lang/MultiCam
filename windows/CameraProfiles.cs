using System;
using System.Collections.Generic;
using System.IO;

namespace MultiCam
{
    /// <summary>How one phone's picture is set up. Saved on the laptop for each phone.</summary>
    public class CameraProfile
    {
        public int Brightness;      // -100 to 100, 0 is normal
        public int WhiteBalance;    // 0 auto, 1 daylight, 2 cloudy, 3 bulb, 4 fluorescent
        public bool LockExposure;
        public bool LockWhite;
        public bool LockFocus;
        public string Nick = "";    // the name the laptop shows for this camera instead of the phone's own
        public bool Locked;         // the cameraman may not change his own picture controls

        public static readonly string[] WhiteBalanceNames = { "Auto", "Daylight", "Cloudy", "Bulb", "Fluorescent" };

        public void Reset()
        {
            Brightness = 0;
            WhiteBalance = 0;
            LockExposure = LockWhite = LockFocus = false;
        }
    }

    public class ProfileStore
    {
        readonly object gate = new object();
        readonly Dictionary<string, CameraProfile> profiles = new Dictionary<string, CameraProfile>();
        readonly string file;

        public ProfileStore(string file)
        {
            this.file = file;
            try
            {
                foreach (var line in File.ReadAllLines(file))
                {
                    var p = line.Split('|');
                    if (p.Length < 6 || p[0].Length == 0) continue;
                    profiles[p[0]] = new CameraProfile
                    {
                        Brightness = Settings.Clamp(Settings.ToInt(p[1], 0), -100, 100),
                        WhiteBalance = Settings.Clamp(Settings.ToInt(p[2], 0), 0, 4),
                        LockExposure = p[3] == "1",
                        LockWhite = p[4] == "1",
                        LockFocus = p[5] == "1",
                        Locked = p.Length > 6 && p[6] == "1",
                        Nick = p.Length > 7 ? p[7] : ""
                    };
                }
            }
            catch (Exception) { /* nothing saved yet */ }
        }

        /// <summary>The profile of a phone. Change it only through Studio so it is saved and sent.</summary>
        public CameraProfile Get(string id)
        {
            lock (gate)
            {
                CameraProfile profile;
                if (!profiles.TryGetValue(id, out profile))
                {
                    profile = new CameraProfile();
                    profiles[id] = profile;
                }
                return profile;
            }
        }

        public void Save()
        {
            try
            {
                var lines = new List<string>();
                lock (gate)
                    foreach (var pair in profiles)
                    {
                        var p = pair.Value;
                        lines.Add(string.Join("|", new[] { pair.Key, p.Brightness.ToString(), p.WhiteBalance.ToString(),
                            p.LockExposure ? "1" : "0", p.LockWhite ? "1" : "0", p.LockFocus ? "1" : "0", p.Locked ? "1" : "0", (p.Nick ?? "").Replace("|", " ") }));
                    }
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllLines(file, lines.ToArray());
            }
            catch (Exception) { /* the settings still work for this session */ }
        }
    }
}
