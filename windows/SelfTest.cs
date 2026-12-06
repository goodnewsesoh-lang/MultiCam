using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Threading;

namespace MultiCam
{
    /// <summary>Run by the GitHub build with three imitation phones named Red, Green and Blue.</summary>
    static class SelfTest
    {
        public static int Run(string folder, string logFile, string phoneLog)
        {
            using (var log = new StreamWriter(logFile) { AutoFlush = true })
            {
                try
                {
                    Directory.CreateDirectory(folder);
                    var settings = new Settings();
                    using (var studio = new Studio(settings.Width, settings.Height))
                    using (var server = new PhoneServer(studio))
                    using (var recorder = new Recorder(studio, settings))
                    {
                        Check(log, studio.CameraRunning, "virtual camera starts");
                        Check(log, recorder.Unavailable == null, "this Windows can record video");
                        Screenshot(studio, settings, recorder, Path.Combine(folder, "empty.png"));

                        Check(log, Wait(() => studio.Phones().Count == 3 &&
                              studio.Phones().TrueForAll(p => p.Online && p.FrameCount >= 20), 60), "three phones stream");

                        var red = Find(studio, "Red");
                        var green = Find(studio, "Green");
                        var blue = Find(studio, "Blue");

                        studio.Select(green);
                        Check(log, Wait(() => Dominant(studio) == 1, 5), "switch to green");
                        studio.Fade = true;
                        studio.Select(red);
                        Check(log, Wait(() => Dominant(studio) == 0, 5), "fade to red");
                        studio.ToggleBlack();
                        Check(log, Wait(() => Dominant(studio) == -1, 5), "black");
                        studio.ToggleBlack();
                        Check(log, Wait(() => Dominant(studio) == 0, 5), "back from black");
                        studio.Fade = false;
                        studio.Select(blue);
                        Check(log, Wait(() => Dominant(studio) == 2, 5), "switch to blue");

                        // ----- messages to the cameramen
                        Check(log, Wait(() => red.CapsKnown && red.Can(Phone.CapBrightness) && red.CanWhiteBalance(2), 5),
                              "phones report what their camera can do");
                        var one = studio.Messages.Send(red, "Test hello é");
                        Check(log, one != null && one.To.Length == 1, "message goes to one camera");
                        Check(log, Wait(() => one.To[0].Status == "Seen", 10), "one camera answers OK");
                        var all = studio.Messages.Send(null, "Everyone stand by");
                        Check(log, all.To.Length == 3, "message goes to all cameras");
                        Check(log, Wait(() => Status(all, "Red") == "Seen" && Status(all, "Green") == "Seen" &&
                                              Status(all, "Blue") == "Can't do it", 10), "each camera answers");
                        Check(log, studio.Messages.Send(null, "   ") == null, "an empty message is not sent");

                        // ----- picture settings
                        studio.SetBrightness(red, 40, true);
                        studio.SetWhiteBalance(red, 2);
                        studio.SetLock(red, 'X', true);
                        studio.SetBrightness(blue, -30, true);
                        Check(log, Wait(() => PhoneLog(phoneLog).Contains("Red setting E 40") &&
                                              PhoneLog(phoneLog).Contains("Red setting W 2") &&
                                              PhoneLog(phoneLog).Contains("Red setting X 1"), 10), "picture settings reach the phone");
                        Check(log, PhoneLog(phoneLog).Contains("Red message Test hello é"), "message text arrives intact");

                        // ----- snapshots
                        string pictures = Path.Combine(folder, "pictures");
                        string onAirFile = Snapshots.Save(studio, null, pictures);
                        using (var image = new Bitmap(onAirFile))
                        {
                            Check(log, image.Width == studio.Width && image.Height == studio.Height, "on-air snapshot has the output size");
                            Check(log, ColorOf(Rgb(image.GetPixel(40, 40))) == 2, "on-air snapshot shows the camera on air");
                        }
                        string cameraFile = Snapshots.Save(studio, red, pictures);
                        using (var image = new Bitmap(cameraFile))
                        {
                            Check(log, ColorOf(Rgb(image.GetPixel(image.Width / 2, image.Height / 2))) == 0, "camera snapshot shows that camera");
                            log.WriteLine("  camera snapshot is " + image.Width + "x" + image.Height);
                        }
                        Check(log, Path.GetFileName(cameraFile).Contains("Camera " + red.Slot + " Red"), "camera snapshot is named after the camera");
                        Snapshots.Save(studio, null, pictures);
                        Check(log, Directory.GetFiles(pictures, "*.jpg").Length == 3, "snapshots never overwrite each other");

                        // ----- recording, with a new file every 3 seconds
                        string recordings = Path.Combine(folder, "recordings");
                        recorder.Folder = recordings;
                        recorder.PartSecondsOverride = 3;
                        studio.Select(green);
                        Check(log, Wait(() => Dominant(studio) == 1, 5), "green before recording");
                        Check(log, recorder.Start(), "recording starts");
                        Thread.Sleep(2500);
                        studio.Select(blue);
                        Thread.Sleep(3000);
                        studio.Select(red);
                        Thread.Sleep(2500);
                        Screenshot(studio, settings, recorder, Path.Combine(folder, "recording.png"));
                        recorder.StopAndWait(20000);
                        Check(log, !recorder.Running && recorder.Error == null, "recording stops without an error");

                        var files = recorder.Files();
                        Check(log, files.Count == 3, "three files were written (found " + files.Count + ")");
                        int[] expected = { 1, 2, 0 };
                        int frames = 0;
                        for (int i = 0; i < files.Count; i++)
                        {
                            var probe = new Mc.Probe();
                            int hr = Mc.mcrec_probe(files[i], ref probe);
                            log.WriteLine("  " + Path.GetFileName(files[i]) + ": " + probe.Width + "x" + probe.Height + ", " +
                                          probe.Frames + " frames, " + (probe.Duration / 10000000.0).ToString("0.0") + " s, " +
                                          new FileInfo(files[i]).Length / 1024 + " KB");
                            Check(log, hr == 0 && probe.Width == studio.Width && probe.Height == studio.Height && probe.Frames > 25,
                                  "file " + (i + 1) + " plays");
                            Check(log, ColorOf(probe.TopLeft) == expected[i], "file " + (i + 1) + " starts with the right camera");
                            frames += probe.Frames;
                        }
                        Check(log, frames >= 150 && frames <= 230, "the files hold about 8 seconds of video (" + frames + " frames)");

                        // ----- the phone drops off and comes back
                        studio.Select(blue);
                        Check(log, Wait(() => Dominant(studio) == 2, 5), "blue on air again");
                        Thread.Sleep(1500);
                        Screenshot(studio, settings, recorder, Path.Combine(folder, "three-cameras.png"));

                        int slot = blue.Slot;
                        long before = blue.FrameCount;
                        server.Drop(blue);
                        Check(log, Wait(() => blue.Online && blue.FrameCount > before + 20, 20), "phone reconnects");
                        Check(log, blue.Slot == slot && studio.Phones().Count == 3, "phone keeps its number");
                        Check(log, Dominant(studio) == 2, "picture is back on air");
                        Check(log, Wait(() => Count(PhoneLog(phoneLog), "Blue setting E -30") >= 2, 10),
                              "saved picture settings are sent again when a phone reconnects");
                    }
                    log.WriteLine("ALL TESTS PASSED");
                    return 0;
                }
                catch (Exception e)
                {
                    log.WriteLine("FAILED: " + e);
                    return 1;
                }
            }
        }

        static Phone Find(Studio studio, string name)
        {
            return studio.Phones().Find(p => p.Name == name);
        }

        static string Status(SentMessage message, string name)
        {
            var d = Array.Find(message.To, x => x.Name == name);
            return d == null ? "" : d.Status;
        }

        static string PhoneLog(string file)
        {
            try
            {
                using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                    return reader.ReadToEnd();
            }
            catch (Exception) { return ""; }
        }

        static int Count(string text, string part)
        {
            int count = 0, at = 0;
            while ((at = text.IndexOf(part, at, StringComparison.Ordinal)) >= 0) { count++; at += part.Length; }
            return count;
        }

        static int Dominant(Studio studio)
        {
            return ColorOf(Rgb(studio.SampleOutput(40, 40)));
        }

        static uint Rgb(Color c) { return (uint)((c.R << 16) | (c.G << 8) | c.B); }

        static int ColorOf(uint rgb)
        {
            int r = (int)((rgb >> 16) & 255), g = (int)((rgb >> 8) & 255), b = (int)(rgb & 255);
            if (r < 30 && g < 30 && b < 30) return -1;
            if (r > 150 && g < 90 && b < 90) return 0;
            if (g > 120 && r < 90 && b < 90) return 1;
            if (b > 150 && r < 90 && g < 90) return 2;
            return -2;
        }

        static bool Wait(Func<bool> condition, int seconds)
        {
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                if (condition()) return true;
                Thread.Sleep(50);
            }
            return false;
        }

        static void Check(TextWriter log, bool ok, string what)
        {
            if (!ok) throw new Exception(what);
            log.WriteLine("ok: " + what);
        }

        static void Screenshot(Studio studio, Settings settings, Recorder recorder, string file)
        {
            var size = new Size(1366, 728);
            using (var canvas = new Canvas(studio, settings, recorder) { Size = size })
            using (var image = new Bitmap(size.Width, size.Height, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(image)) canvas.Render(g, size);
                image.Save(file, ImageFormat.Png);
            }
        }
    }
}
