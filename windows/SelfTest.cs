using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;

namespace MultiCam
{
    /// <summary>Run by the GitHub build with three imitation phones named Red, Green and Blue.</summary>
    static class SelfTest
    {
        public static int Run(string folder, string logFile)
        {
            using (var log = new StreamWriter(logFile) { AutoFlush = true })
            {
                try
                {
                    Directory.CreateDirectory(folder);
                    var settings = new Settings();
                    using (var studio = new Studio(settings.Width, settings.Height))
                    using (var server = new PhoneServer(studio))
                    {
                        Check(log, studio.CameraRunning, "virtual camera starts");
                        Screenshot(studio, settings, Path.Combine(folder, "empty.png"));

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
                        Thread.Sleep(1500);
                        Screenshot(studio, settings, Path.Combine(folder, "three-cameras.png"));

                        int slot = blue.Slot;
                        long before = blue.FrameCount;
                        server.Drop(blue);
                        Check(log, Wait(() => blue.Online && blue.FrameCount > before + 20, 20), "phone reconnects");
                        Check(log, blue.Slot == slot && studio.Phones().Count == 3, "phone keeps its number");
                        Check(log, Dominant(studio) == 2, "picture is back on air");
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

        static int Dominant(Studio studio)
        {
            var c = studio.SampleOutput(40, 40);
            if (c.R < 30 && c.G < 30 && c.B < 30) return -1;
            if (c.R > 150 && c.G < 90 && c.B < 90) return 0;
            if (c.G > 120 && c.R < 90 && c.B < 90) return 1;
            if (c.B > 150 && c.R < 90 && c.G < 90) return 2;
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

        static void Screenshot(Studio studio, Settings settings, string file)
        {
            var size = new Size(1216, 736);
            using (var canvas = new Canvas(studio, settings) { Size = size })
            using (var image = new Bitmap(size.Width, size.Height, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(image)) canvas.Render(g, size);
                image.Save(file, ImageFormat.Png);
            }
        }
    }
}
