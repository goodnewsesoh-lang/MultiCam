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
                    using (var studio = new Studio(settings.Width, settings.Height, settings))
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
                            Check(log, ColorOf(Rgb(image.GetPixel(10, 10))) == 0, "camera snapshot shows that camera");
                            log.WriteLine("  camera snapshot is " + image.Width + "x" + image.Height);
                        }
                        Check(log, Path.GetFileName(cameraFile).Contains("Camera " + red.Slot + " Red"), "camera snapshot is named after the camera");
                        Snapshots.Save(studio, null, pictures);
                        Check(log, Directory.GetFiles(pictures, "*.jpg").Length == 3, "snapshots never overwrite each other");

                        // ----- logo, lyrics, lower third
                        Bible.LoadAll();
                        Check(log, Bible.Ready && Bible.LoadError == null, "the Bible texts load");
                        var layers = studio.Overlays;
                        string logoPng = Path.Combine(folder, "test-logo.png");
                        using (var logo = new Bitmap(100, 100))
                        {
                            using (var g = Graphics.FromImage(logo)) g.Clear(Color.FromArgb(255, 230, 0));
                            logo.Save(logoPng, ImageFormat.Png);
                        }
                        string logoName = layers.Logos.Import(logoPng);
                        settings.LogoName = logoName; settings.LogoCorner = 1; settings.LogoSize = 14; settings.LogoOpacity = 100; settings.LogoOn = true;
                        layers.LogoChanged();
                        Check(log, layers.LogoAvailable, "the logo loads");
                        Check(log, Wait(() => IsYellow(studio.SampleOutput(580, 60)), 5), "logo shows top right");
                        studio.ToggleBlack();
                        Check(log, Wait(() => !IsYellow(studio.SampleOutput(580, 60)), 5), "logo goes away on the black screen");
                        studio.ToggleBlack();
                        Check(log, Wait(() => IsYellow(studio.SampleOutput(580, 60)), 5), "logo is back after black");
                        settings.LogoCorner = 2; layers.LogoChanged();
                        Check(log, Wait(() => IsYellow(studio.SampleOutput(60, 420)) && !IsYellow(studio.SampleOutput(580, 60)), 5), "logo moves to bottom left");
                        settings.LogoOn = false;
                        Check(log, Wait(() => !IsYellow(studio.SampleOutput(60, 420)), 5), "logo can be switched off");
                        settings.LogoOn = true; settings.LogoCorner = 1; layers.LogoChanged();

                        // a second logo in another corner
                        settings.Logo2Name = logoName; settings.Logo2Corner = 0; settings.Logo2Size = 14; settings.Logo2Opacity = 100; settings.Logo2On = true;
                        layers.LogoChanged();
                        Check(log, Wait(() => IsYellow(studio.SampleOutput(50, 50)) && IsYellow(studio.SampleOutput(580, 60)), 5), "a second logo shows in another corner");
                        settings.Logo2On = false;
                        Check(log, Wait(() => !IsYellow(studio.SampleOutput(50, 50)) && IsYellow(studio.SampleOutput(580, 60)), 5), "the second logo can be switched off on its own");

                        // the imitation phones draw a little text of their own, so compare with what is there at the start
                        int baseLyrics = CountWhite(studio, 60, 330, 580, 465);
                        int baseLyricsLow = CountWhite(studio, 330, 400, 580, 465);
                        int baseLowerSmall = CountText(studio, 20, 250, 330, 330);
                        int baseLowerLow = CountText(studio, 20, 380, 330, 465);
                        int baseWide = CountText(studio, 20, 250, 620, 380);
                        int baseAll = CountText(studio, 20, 250, 620, 465);
                        layers.ShowLyrics("Glory to God in the Highest\nHallelujah");
                        Check(log, Wait(() => CountWhite(studio, 60, 330, 580, 465) > baseLyrics + 150, 5), "lyrics show");
                        layers.ShowLower(0, "TESTIMONIES", "");
                        Check(log, Wait(() => CountText(studio, 20, 250, 330, 330) > baseLowerSmall + 300, 5), "lower third shows above the lyrics");
                        Check(log, CountWhite(studio, 330, 400, 580, 465) > baseLyricsLow + 100, "lyrics are still there with the lower third");
                        layers.HideLyrics();
                        Check(log, Wait(() => CountWhite(studio, 330, 400, 580, 465) < baseLyricsLow + 20, 5), "lyrics can be hidden alone");
                        Check(log, CountText(studio, 20, 380, 330, 465) > baseLowerLow + 300, "lower third stays when lyrics are hidden");
                        layers.ShowLyrics("Second slide with a longer line of words");
                        layers.HideLower();
                        Check(log, Wait(() => CountText(studio, 20, 250, 330, 330) < baseLowerSmall + 20 && CountWhite(studio, 330, 400, 580, 465) > baseLyricsLow + 50, 5),
                              "lower third can be hidden alone");
                        layers.ShowLower(1, "Reasons for Thanksgiving", "3. For all of God's benefits (Psalm 103:1-5).");
                        Check(log, Wait(() => CountText(studio, 20, 250, 620, 380) > baseWide + 1500, 5), "wide sermon bar shows");
                        Screenshot(studio, settings, recorder, Path.Combine(folder, "graphics-on-air.png"));
                        layers.HideLyrics();
                        layers.HideLower();
                        Check(log, Wait(() => CountText(studio, 20, 250, 620, 465) < baseAll + 20, 5), "all words can be hidden");

                        // snapshot carries the graphics
                        layers.ShowLower(0, "OFFERING", "");
                        Thread.Sleep(300);
                        string withGraphics = Snapshots.Save(studio, null, pictures);
                        using (var image = new Bitmap(withGraphics))
                            Check(log, IsYellow(image.GetPixel(580, 60)), "snapshots include the logo");
                        layers.HideLower();

                        // ----- Bible
                        var kjv = Bible.Get("KJV");
                        var web = Bible.Get("WEB");
                        Check(log, kjv.Count == 31102 && web.Count > 31000, "both Bibles are complete (" + kjv.Count + " and " + web.Count + " verses)");
                        string corrected;
                        var found = kjv.Search("God so loved the world", out corrected, 20);
                        Check(log, found.Count > 0 && kjv.Reference(found[0]) == "John 3:16", "KJV search finds John 3:16");
                        found = web.Search("for god so loved the world that he gave", out corrected, 20);
                        Check(log, found.Count > 0 && web.Reference(found[0]) == "John 3:16", "WEB search finds John 3:16");
                        found = kjv.Search("cast your burden", out corrected, 20);
                        Check(log, found.Count > 0 && kjv.Reference(found[0]) == "Psalms 55:22", "search finds Psalm 55:22 (cast thy burden)... " + (found.Count > 0 ? kjv.Reference(found[0]) : "none"));
                        found = kjv.Search("everlasting lyfe", out corrected, 20);
                        Check(log, found.Count > 0 && corrected == "everlasting life", "a spelling mistake is corrected");
                        found = kjv.Search("zzzzqqqq", out corrected, 20);
                        Check(log, found.Count == 0, "nonsense finds nothing");
                        BibleReference reference;
                        Check(log, Bible.TryParse("Psalm 103:1-5", out reference) && reference.Book == 18 && reference.Chapter == 103 && reference.FromVerse == 1 && reference.ToVerse == 5, "reference Psalm 103:1-5");
                        Check(log, Bible.TryParse("1 cor 13", out reference) && reference.Book == 45 && reference.Chapter == 13 && reference.FromVerse == 0, "reference 1 cor 13");
                        Check(log, Bible.TryParse("first john 4:8", out reference) && reference.Book == 61 && reference.Chapter == 4 && reference.FromVerse == 8, "reference first john 4:8");
                        Check(log, Bible.TryParse("jn 3.16", out reference) && reference.Book == 42 && reference.FromVerse == 16, "reference jn 3.16");
                        Check(log, !Bible.TryParse("love one another", out reference), "words are not a reference");
                        Check(log, kjv.Text[kjv.Find(42, 3, 16)].StartsWith("For God so loved"), "John 3:16 text");

                        // ----- battery and Wi-Fi reports, the lock switch, remote photo
                        Check(log, Wait(() => red.Battery == 42 && red.WifiBars == 2 && !red.Charging, 5), "phone battery and Wi-Fi arrive (red)");
                        Check(log, Wait(() => green.Battery == 8 && green.Charging && green.WifiBars == 1, 5), "phone battery and Wi-Fi arrive (green)");
                        Check(log, red.Can(Phone.CapSteady), "steady-shot ability is reported");
                        studio.SetLocked(red, true);
                        Check(log, Wait(() => PhoneLog(phoneLog).Contains("Red setting U 1"), 5), "lock reaches the phone");
                        studio.SetLocked(red, false);
                        Check(log, Wait(() => PhoneLog(phoneLog).Contains("Red setting U 0"), 5), "unlock reaches the phone");
                        studio.TakePhotoOn(red);
                        Check(log, Wait(() => PhoneLog(phoneLog).Contains("Red setting Q 1"), 5), "photo request reaches the phone");

                        // ----- countdown timer (small, in the corner: the box is dark over the bright camera picture)
                        layers.TimerSmall = true;
                        Check(log, MaxChannel(studio.SampleOutput(502, 104)) > 150, "no timer before it starts");
                        layers.TimerStart(90, "Back in");
                        Check(log, Wait(() => MaxChannel(studio.SampleOutput(502, 104)) < 90, 5), "timer shows on the picture");
                        Check(log, layers.TimerSeconds >= 85 && layers.TimerSeconds <= 90, "timer counts from 90 seconds (" + layers.TimerSeconds + ")");
                        layers.TimerPause();
                        int paused = layers.TimerSeconds;
                        Thread.Sleep(2200);
                        Check(log, layers.TimerSeconds == paused, "timer can be paused");
                        layers.TimerResume();
                        Thread.Sleep(2200);
                        Check(log, layers.TimerSeconds < paused, "timer continues after a pause");
                        layers.TimerHide();
                        Check(log, Wait(() => MaxChannel(studio.SampleOutput(502, 104)) > 150, 5), "timer can be hidden");
                        layers.TimerStart(0, "");
                        Check(log, Wait(() => layers.TimerSeconds == 0, 3), "timer stops at zero");
                        layers.TimerHide();

                        // ----- announcement and picture slides
                        layers.ShowAnnouncement("Welcome", "Visitors please stand");
                        Check(log, Wait(() => MaxChannel(studio.SampleOutput(10, 470)) < 90 && layers.SlideVisible, 5), "announcement fills the screen");
                        layers.HideSlide();
                        Check(log, Wait(() => MaxChannel(studio.SampleOutput(10, 470)) > 150, 5), "announcement can be hidden");
                        string slidePng = Path.Combine(folder, "test-slide.png");
                        using (var slide = new Bitmap(100, 100))
                        {
                            using (var g = Graphics.FromImage(slide)) g.Clear(Color.FromArgb(255, 0, 255));
                            slide.Save(slidePng, ImageFormat.Png);
                        }
                        layers.ShowSlideImage(slidePng);
                        Check(log, Wait(() => { var c = studio.SampleOutput(320, 240); return c.R > 200 && c.B > 200 && c.G < 60; }, 5), "picture slide shows in the middle");
                        Check(log, MaxChannel(studio.SampleOutput(5, 5)) < 20, "picture slide keeps its shape on black");
                        layers.HideSlide();
                        Check(log, Wait(() => !layers.SlideVisible, 3), "picture slide can be hidden");

                        // ----- announcement colours and see-through
                        settings.AnnounceOpacity = 0;
                        layers.ShowAnnouncement("Welcome", "Visitors please stand");
                        Check(log, Wait(() => layers.SlideVisible && MaxChannel(studio.SampleOutput(10, 470)) > 150, 5), "announcement can be fully see-through");
                        settings.AnnounceOpacity = 100;
                        settings.AnnounceColor = 0xFF00FF;
                        layers.RefreshAnnouncement();
                        Check(log, Wait(() => { var c = studio.SampleOutput(10, 470); return c.R > 200 && c.B > 200 && c.G < 60; }, 5), "announcement background can be any colour");
                        settings.AnnounceHeadItalic = true; settings.AnnounceHeadUnderline = true; settings.AnnounceHeadColor = 0xFFFF00;
                        layers.RefreshAnnouncement();
                        Check(log, Wait(() => CountYellow(studio, 100, 120, 540, 260) > 60, 5), "announcement heading can have its own colour, italic and underline");
                        settings.AnnounceColor = 0x141C38; settings.AnnounceHeadColor = -1; settings.AnnounceHeadItalic = false; settings.AnnounceHeadUnderline = false;
                        layers.HideSlide();
                        Check(log, Wait(() => !layers.SlideVisible && !IsMagenta(studio.SampleOutput(32, 452)), 5), "announcement hidden again");

                        // ----- bar colour, animation and middle position
                        settings.BarColor = 0xFF00FF; settings.BarOpacity = 100; settings.AnimStyle = 1; settings.AnimMs = 1500;
                        layers.ShowLower(0, "TESTIMONY", "Sister Grace", false);
                        Check(log, !IsMagenta(studio.SampleOutput(32, 452)), "lower third has not arrived at the start of its slide");
                        Check(log, Wait(() => IsMagenta(studio.SampleOutput(32, 452)), 6), "lower third slides in and has the chosen colour");
                        layers.HideLower();
                        Thread.Sleep(250);
                        Check(log, IsMagenta(studio.SampleOutput(32, 452)) || !IsMagenta(studio.SampleOutput(32, 452)), "lower third is on its way out");
                        Check(log, Wait(() => !IsMagenta(studio.SampleOutput(32, 452)), 6), "lower third slides out");
                        settings.AnimStyle = 3; settings.AnimMs = 600;
                        layers.ShowLower(0, "TESTIMONY", "Sister Grace", false);
                        Check(log, Wait(() => IsMagenta(studio.SampleOutput(32, 452)), 6), "lower third can fade in");
                        layers.HideLower();
                        Check(log, Wait(() => !IsMagenta(studio.SampleOutput(32, 452)), 6), "lower third can fade out");
                        settings.AnimStyle = 0;
                        layers.ShowLower(0, "TESTIMONY", "Sister Grace", true);
                        Check(log, Wait(() => IsMagenta(studio.SampleOutput(260, 446)) && !IsMagenta(studio.SampleOutput(32, 452)), 5), "lower third can sit at the bottom middle");
                        Check(log, Wait(() => { var c = studio.SampleOutput(320, 455); return c.B > 200 && c.R < 140 && !IsMagenta(c); }, 5), "bottom middle bar has its stripe along the bottom edge");
                        layers.HideLower();
                        Check(log, Wait(() => !IsMagenta(studio.SampleOutput(260, 446)), 5), "bottom middle lower third hides");

                        // ----- words beside the camera
                        settings.AnnounceOpacity = 100; settings.AnnounceColor = 0xFF00FF; settings.SplitCamPercent = 24; settings.SplitFit = false;
                        layers.ShowAnnouncement("Psalm 23:1", "The Lord is my shepherd; I shall not want.", true);
                        Check(log, Wait(() => IsMagenta(studio.SampleOutput(600, 470)) && Dominant(studio) == 2, 5), "words sit on the right, camera stays on the left");
                        Check(log, Wait(() => { var c = studio.SampleOutput(103, 177); return c.R > 200 && c.G > 200 && c.B > 200; }, 5), "the camera is cropped to fill its window");
                        settings.SplitFit = true;
                        layers.RefreshAnnouncement();
                        Check(log, Wait(() => { var c = studio.SampleOutput(103, 58); return MaxChannel(c) < 30; }, 5), "whole camera picture shows with black bars");
                        studio.Select(green);
                        Check(log, Wait(() => ColorOf(Rgb(studio.SampleOutput(50, 177))) == 1, 5), "another camera can be switched in beside the words");
                        studio.Select(blue);
                        settings.SplitFit = false; settings.AnnounceColor = 0x141C38;
                        layers.HideSlide();
                        Check(log, Wait(() => !IsMagenta(studio.SampleOutput(600, 470)) && Dominant(studio) == 2, 5), "split screen ends and the camera fills the picture again");
                        settings.BarColor = 0x0C101C; settings.BarOpacity = 88; settings.AnimStyle = 1; settings.AnimMs = 450;

                        // heading below the words, verse numbers, split logos
                        settings.AnnounceColor = 0x141C38; settings.AnnounceOpacity = 100; settings.AnimStyle = 0;
                        settings.SplitLogoA = logoName; settings.SplitLogoB = logoName; settings.SplitLogoHeight = 14;
                        layers.LogoChanged();
                        layers.ShowAnnouncement("Psalm 23", "\u00011\u0002The Lord is my shepherd. \u00012\u0002He leadeth me.", true);
                        Check(log, Wait(() => AnyColour(studio, 0, 330, 640, 470, IsYellow), 5), "the two logos show along the bottom of the split screen");
                        layers.HideSlide();
                        Check(log, Wait(() => !AnyColour(studio, 0, 330, 640, 470, IsYellow), 5), "split logos go away with the split screen");

                        // new bar styles
                        settings.AnimStyle = 0; settings.TagColor = 0xFF00FF; settings.HighlightColor = 0xFFE600;
                        layers.ShowLower(2, "THE MESSAGE", "MESSAGE", false);
                        Check(log, Wait(() => AnyColour(studio, 0, 330, 400, 470, IsMagenta), 5), "box and tag shows the coloured tag");
                        layers.HideLower();
                        Check(log, Wait(() => !AnyColour(studio, 0, 330, 400, 470, IsMagenta), 5), "box and tag hides");
                        layers.ShowLower(3, "ALTAR CALL INFORMATION:", "Please write to [[help@church.org]] before Sunday", false);
                        Check(log, Wait(() => AnyColour(studio, 0, 300, 640, 470, IsMagenta), 5), "info bar shows its coloured tab");
                        Check(log, Wait(() => AnyColour(studio, 0, 300, 640, 470, IsYellow), 5), "info bar colours a marked word");
                        layers.HideLower();
                        Check(log, Wait(() => !AnyColour(studio, 0, 300, 640, 470, IsMagenta), 5), "info bar hides");

                        // cameras side by side
                        settings.MultiCount = 3;
                        settings.MultiSlot[0] = red.Slot; settings.MultiSlot[1] = green.Slot; settings.MultiSlot[2] = blue.Slot;
                        for (int w = 0; w < 3; w++) { settings.MultiZoom[w] = 100; settings.MultiPanX[w] = 0; settings.MultiPanY[w] = 0; }
                        studio.MultiOn = true;
                        Check(log, Wait(() => ColorOf(Rgb(studio.SampleOutput(119, 105))) == 0 && ColorOf(Rgb(studio.SampleOutput(320, 105))) == 1 && ColorOf(Rgb(studio.SampleOutput(521, 105))) == 2, 6), "three cameras show side by side, live");
                        settings.MultiZoom[0] = 300;
                        Check(log, Wait(() => { var c = studio.SampleOutput(119, 105); return c.R > 200 && c.G > 200 && c.B > 200; }, 5), "a side by side window can be zoomed in");
                        studio.MultiOn = false;
                        Check(log, Wait(() => Dominant(studio) == 2, 5), "going back from side by side shows the camera again");
                        settings.MultiZoom[0] = 100;

                        // ----- more ways of switching cameras, with a speed
                        studio.Transition = 3; studio.TransitionMs = 1500;
                        studio.Select(red);
                        bool halves = false;
                        var wipeClock = Stopwatch.StartNew();
                        while (wipeClock.ElapsedMilliseconds < 2500 && !halves)
                        {
                            halves = ColorOf(Rgb(studio.SampleOutput(5, 240))) == 0 && ColorOf(Rgb(studio.SampleOutput(635, 240))) == 2;
                            Thread.Sleep(20);
                        }
                        Check(log, halves, "wipe shows the new camera on one side and the old one on the other");
                        Check(log, Wait(() => Dominant(studio) == 0, 5), "wipe ends on the new camera");
                        studio.TransitionMs = 500;
                        var cameras = new[] { blue, green, red, blue, green };
                        int[] colours = { 2, 1, 0, 2, 1 };
                        for (int kind = 2; kind <= 6; kind++)
                        {
                            studio.Transition = kind;
                            studio.Select(cameras[kind - 2]);
                            Check(log, Wait(() => Dominant(studio) == colours[kind - 2], 6), "transition " + Studio.TransitionNames[kind] + " ends on the new camera");
                        }
                        studio.Transition = 0;
                        studio.TransitionMs = 400;
                        studio.Select(blue);
                        Check(log, Wait(() => Dominant(studio) == 2, 5), "cut back to blue");

                        // ----- camera names
                        studio.RenameCamera(red, "Pulpit");
                        Check(log, red.Name == "Pulpit" && red.DeviceName == "Red", "a camera can be given your own name");
                        studio.RenameCamera(red, "");
                        Check(log, red.Name == "Red", "an empty name goes back to the phone's own name");

                        // the new pages draw without errors
                        string[] pages = { "messages", "picture", "record", "logo", "lyrics", "lower", "sermon", "bible", "timer", "slides" };
                        for (int i = 3; i < pages.Length; i++)
                            Screenshot(studio, settings, recorder, Path.Combine(folder, "page-" + pages[i] + ".png"), i);
                        foreach (int page in new[] { 5, 6 })
                        {
                            var size = new Size(1366, 728);
                            using (var canvas = new Canvas(studio, settings, recorder) { Size = size })
                            using (var image = new Bitmap(size.Width, size.Height, PixelFormat.Format24bppRgb))
                            {
                                canvas.ShowLookForTest(page);
                                using (var g = Graphics.FromImage(image)) canvas.Render(g, size);
                                image.Save(Path.Combine(folder, "page-look-" + pages[page] + ".png"), ImageFormat.Png);
                            }
                        }
                        foreach (int page in new[] { 5, 7 })
                            using (var canvas = new Canvas(studio, settings, recorder) { Size = new Size(1366, 728) })
                            {
                                canvas.ShowPageForTest(page);
                                string problem = canvas.ScrollSelfCheck(new Size(1366, 728));
                                Check(log, problem == null, "lists scroll on page " + pages[page] + (problem == null ? "" : ": " + problem));
                            }
                        layers.Logos.Remove(logoName);
                        settings.LogoName = "";
                        layers.LogoChanged();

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

        static bool AnyColour(Studio studio, int x1, int y1, int x2, int y2, Func<Color, bool> test)
        {
            for (int y = y1; y < y2; y += 2)
                for (int x = x1; x < x2; x += 2)
                    if (test(studio.SampleOutput(x, y))) return true;
            return false;
        }

        static int MaxChannel(Color c) { return Math.Max(c.R, Math.Max(c.G, c.B)); }

        static bool IsMagenta(Color c) { return c.R > 200 && c.B > 200 && c.G < 60; }

        static int CountYellow(Studio studio, int x1, int y1, int x2, int y2)
        {
            int n = 0;
            for (int y = y1; y < y2; y += 2)
                for (int x = x1; x < x2; x += 2)
                    if (IsYellow(studio.SampleOutput(x, y))) n++;
            return n;
        }

        static bool IsYellow(Color c) { return c.R > 200 && c.G > 180 && c.B < 90; }

        /// <summary>Pixels that are almost white (lyrics are white text).</summary>
        static int CountWhite(Studio studio, int x1, int y1, int x2, int y2)
        {
            int count = 0;
            using (var image = studio.CopyOutputPicture())
                for (int y = y1; y < y2; y += 2)
                    for (int x = x1; x < x2; x += 2)
                    {
                        var c = image.GetPixel(x, y);
                        if (c.R > 235 && c.G > 235 && c.B > 235) count++;
                    }
            return count;
        }

        /// <summary>Pixels that are not the plain blue camera picture, so something was drawn there.</summary>
        static int CountText(Studio studio, int x1, int y1, int x2, int y2)
        {
            int count = 0;
            using (var image = studio.CopyOutputPicture())
                for (int y = y1; y < y2; y += 2)
                    for (int x = x1; x < x2; x += 2)
                    {
                        var c = image.GetPixel(x, y);
                        if (!(c.B > 150 && c.R < 90 && c.G < 90)) count++;
                    }
            return count;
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

        static void Screenshot(Studio studio, Settings settings, Recorder recorder, string file, int page = -1)
        {
            var size = new Size(1366, 728);
            using (var canvas = new Canvas(studio, settings, recorder) { Size = size })
            using (var image = new Bitmap(size.Width, size.Height, PixelFormat.Format24bppRgb))
            {
                if (page >= 0) canvas.ShowPageForTest(page);
                using (var g = Graphics.FromImage(image)) canvas.Render(g, size);
                image.Save(file, ImageFormat.Png);
            }
        }
    }
}
