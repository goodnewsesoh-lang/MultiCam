using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace MultiCam
{
    /// <summary>The side-panel pages for the countdown timer and for announcement / picture slides.</summary>
    public partial class Canvas
    {
        TextBox timerLabelBox, slideHeadBox, slideTextBox, multiFooterBox;
        int multiWindow;                               // window being set on the Cameras page
        SlideLibrary slides;
        readonly ScrollState slideScroll = new ScrollState();
        int timerMinutes = 5;
        int slideCurrent = -1;

        void InitScreenTabs()
        {
            slides = new SlideLibrary(Path.Combine(Settings.DataFolder, "Slides"));
            timerLabelBox = MakeBox(false, 60);
            timerLabelBox.Text = "Service starts in";
            slideHeadBox = MakeBox(false, 60);
            multiFooterBox = MakeBox(false, 80);
            multiFooterBox.Text = settings.MultiFooter ?? "";
            multiFooterBox.TextChanged += delegate { settings.MultiFooter = multiFooterBox.Text; settings.Save(); };
            slideTextBox = MakeBox(true, 1500);
        }

        // ---------------------------------------------------------------- timer page

        void StartTimer()
        {
            studio.Overlays.TimerStart(timerMinutes * 60, timerLabelBox.Text.Trim());
        }

        void DrawTimerTab(Graphics g, Rectangle body)
        {
            var layers = studio.Overlays;
            int y = body.Y;
            Section(g, body, ref y, "COUNT DOWN FROM");
            var flow = new Flow(body.X, y, body.Width);
            foreach (int m in new[] { 1, 2, 5, 10, 15, 20, 30, 45 })
            {
                int minutes = m;
                Chip(g, flow, m + " min", timerMinutes == m, true, () => timerMinutes = minutes, null);
            }
            Chip(g, flow, "- 1", false, timerMinutes > 1, () => timerMinutes = Math.Max(1, timerMinutes - 1), null);
            Chip(g, flow, "+ 1", false, timerMinutes < 180, () => timerMinutes = Math.Min(180, timerMinutes + 1), null);
            y = flow.Bottom + 12;

            Section(g, body, ref y, "WORDS ABOVE THE TIME");
            PlaceBox(g, timerLabelBox, new Rectangle(body.X, y, body.Width, 34));
            y += 42;
            flow = new Flow(body.X, y, body.Width);
            foreach (var text in new[] { "Service starts in", "Back in", "Starting soon" })
            {
                string chosen = text;
                Chip(g, flow, text, false, true, () => { timerLabelBox.Text = chosen; layers.TimerLook(); }, null);
            }
            y = flow.Bottom + 12;

            flow = new Flow(body.X, y, body.Width);
            Chip(g, flow, "Big in the middle", !layers.TimerSmall, true, () => { layers.TimerSmall = false; layers.TimerLook(); }, null);
            Chip(g, flow, "Small in the corner", layers.TimerSmall, true, () => { layers.TimerSmall = true; layers.TimerLook(); }, null);
            y = flow.Bottom + 14;

            bool visible = layers.TimerVisible, running = layers.TimerRunning;
            ButtonRow(g, new Rectangle(body.X, y, body.Width, 40),
                new[] { "Start  " + timerMinutes + " min", running ? "Pause" : "Continue", "Hide timer" },
                new[] { Theme.Accent, Theme.Chip, visible ? Theme.Live : Theme.Chip },
                new Action[] { StartTimer, () => { if (layers.TimerRunning) layers.TimerPause(); else layers.TimerResume(); }, layers.TimerHide },
                new[] { true, visible, visible });
            y += 52;

            int left = layers.TimerSeconds;
            string status = !visible ? "The timer is not on screen." :
                (running ? "Counting down:  " : "Paused:  ") + (left / 60).ToString("00") + ":" + (left % 60).ToString("00");
            DrawText(g, status, bold, visible ? Theme.Good : Theme.Muted, new Rectangle(body.X, y, body.Width, 24), StringAlignment.Near);
            y += 34;
            if (y + 40 < body.Bottom)
                Paragraph(g, "The timer shows over the camera picture, to the projector and into recordings. It goes away on the black screen.",
                          small, Theme.Muted, new Rectangle(body.X, y, body.Width, 50));
        }

        // ---------------------------------------------------------------- slides page

        int slidesMode;                                // 0 announcement, 1 picture slides
        List<string> announceParts = new List<string>();
        string announceFor = "\u0001";
        int announceCurrent = -1;
        readonly ScrollState announceScroll = new ScrollState();

        void AnnouncementChanged() { settings.Save(); studio.Overlays.RefreshAnnouncement(); }

        void ShowAnnouncePart(int i)
        {
            string heading = slideHeadBox.Text.Trim();
            if (announceParts.Count == 0)
            {
                if (heading.Length == 0) return;
                announceCurrent = -1;
                studio.Overlays.ShowAnnouncement(heading, "", settings.AnnounceSplit);
                return;
            }
            i = Settings.Clamp(i, 0, announceParts.Count - 1);
            announceCurrent = i;
            studio.Overlays.ShowAnnouncement(heading, announceParts[i], settings.AnnounceSplit);
        }

        void ShowTypedAnnouncement()
        {
            if (slideHeadBox.Text.Trim().Length == 0 && slideTextBox.Text.Trim().Length == 0) return;
            ShowAnnouncePart(announceCurrent < 0 ? 0 : announceCurrent);
        }

        bool StepAnnounce(int direction)
        {
            if (announceParts.Count == 0) return false;
            int next = announceCurrent < 0 ? (direction > 0 ? 0 : announceParts.Count - 1) : announceCurrent + direction;
            ShowAnnouncePart(Settings.Clamp(next, 0, announceParts.Count - 1));
            Invalidate();
            return true;
        }

        void ShowPictureSlide(int index)
        {
            var names = slides.Names();
            if (index < 0 || index >= names.Count) return;
            try { studio.Overlays.ShowSlideImage(slides.PathOf(names[index])); slideCurrent = index; }
            catch (Exception e) { Say("That picture could not be shown.\n\n" + e.Message); }
        }

        bool StepSlides(int direction)
        {
            if (slidesMode == 0) return StepAnnounce(direction);
            var names = slides.Names();
            if (names.Count == 0) return false;
            int next = slideCurrent < 0 ? (direction > 0 ? 0 : names.Count - 1) : Settings.Clamp(slideCurrent + direction, 0, names.Count - 1);
            ShowPictureSlide(next);
            return true;
        }

        void AddSlides()
        {
            using (var dialog = new OpenFileDialog())
            {
                dialog.Title = "Choose slide pictures";
                dialog.Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif|All files|*.*";
                dialog.Multiselect = true;
                if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
                foreach (var file in dialog.FileNames)
                {
                    try { slides.Import(file); }
                    catch (Exception e) { Say("That picture could not be used:\n" + file + "\n\n" + e.Message); }
                }
            }
        }

        void DrawSlidesTab(Graphics g, Rectangle body)
        {
            var layers = studio.Overlays;
            int y = body.Y;
            var flow = new Flow(body.X, y, body.Width);
            Chip(g, flow, "Announce", slidesMode == 0, true, () => slidesMode = 0, null);
            Chip(g, flow, "Pictures", slidesMode == 1, true, () => slidesMode = 1, null);
            Chip(g, flow, "Split settings", slidesMode == 2, true, () => slidesMode = 2, null);
            Chip(g, flow, "Cameras", slidesMode == 3, true, () => slidesMode = 3, null);
            y = flow.Bottom + 10;
            if (slidesMode == 0) DrawAnnouncement(g, body, y);
            else if (slidesMode == 1) DrawPictureSlides(g, body, y);
            else if (slidesMode == 2) DrawSplitSettings(g, body, y);
            else DrawCameras(g, body, y);
        }

        void DrawAnnouncement(Graphics g, Rectangle body, int y)
        {
            var layers = studio.Overlays;
            Section(g, body, ref y, "HEADING OR REFERENCE LINE   (any words you like)");
            PlaceBox(g, slideHeadBox, new Rectangle(body.X, y, body.Width, 34));
            y += 40;

            var flow = new Flow(body.X, y, body.Width);
            Chip(g, flow, "Italic", settings.AnnounceHeadItalic, true, () => { settings.AnnounceHeadItalic = !settings.AnnounceHeadItalic; AnnouncementChanged(); }, null);
            Chip(g, flow, "Underline", settings.AnnounceHeadUnderline, true, () => { settings.AnnounceHeadUnderline = !settings.AnnounceHeadUnderline; AnnouncementChanged(); }, null);
            Color headColor = settings.AnnounceHeadColor >= 0 ? Settings.FromRgb(settings.AnnounceHeadColor) : Overlays.AccentOf(settings);
            ColorButton(g, flow, "Heading colour", headColor, () => PickColor(headColor,
                c => { settings.AnnounceHeadColor = Settings.ToRgb(c); AnnouncementChanged(); }));
            ColorButton(g, flow, "Background", Settings.FromRgb(settings.AnnounceColor), () => PickColor(Settings.FromRgb(settings.AnnounceColor),
                c => { settings.AnnounceColor = Settings.ToRgb(c); AnnouncementChanged(); }));
            Chip(g, flow, settings.HeadPos == 0 ? "Heading above" : "Heading below", false, true, () => { settings.HeadPos = settings.HeadPos == 0 ? 1 : 0; AnnouncementChanged(); }, null);
            ColorButton(g, flow, "Verse numbers", Settings.FromRgb(settings.VerseNumColor), () => PickColor(Settings.FromRgb(settings.VerseNumColor),
                c => { settings.VerseNumColor = Settings.ToRgb(c); AnnouncementChanged(); }));
            Chip(g, flow, "Beside camera", settings.AnnounceSplit, true, () =>
            {
                settings.AnnounceSplit = !settings.AnnounceSplit;
                settings.Save();
                layers.SetAnnouncementSplit(settings.AnnounceSplit);
            }, null);
            y = flow.Bottom + 10;

            int see = 100 - settings.AnnounceOpacity;
            Slider(g, body, ref y, "CAMERA SHOWS THROUGH   (0 = solid colour, 100 = camera only)", see + "%", 0, 100, see,
                   v => { settings.AnnounceOpacity = 100 - v; layers.RefreshAnnouncement(); }, () => settings.Save());

            Section(g, body, ref y, "WORDS   (a blank line starts the next part)");
            PlaceBox(g, slideTextBox, new Rectangle(body.X, y, body.Width, 70));
            y += 78;

            if (announceFor != slideTextBox.Text)
            {
                announceFor = slideTextBox.Text;
                announceParts = TextLibrary.Slides(slideTextBox.Text);
                if (announceCurrent >= announceParts.Count) announceCurrent = -1;
            }
            bool typed = slideHeadBox.Text.Trim().Length > 0 || slideTextBox.Text.Trim().Length > 0;
            bool onNow = layers.SlideVisible;
            bool many = announceParts.Count > 1;
            ButtonRow(g, new Rectangle(body.X, y, body.Width, 38),
                new[] { "◀  Previous", "Next  ▶", onNow ? "Hide slide" : "Show" },
                new[] { Theme.Chip, Theme.Accent, onNow ? Theme.Live : Theme.Good },
                new Action[] { () => StepAnnounce(-1), () => StepAnnounce(1), onNow ? (Action)layers.HideSlide : ShowTypedAnnouncement },
                new[] { many, many, onNow || typed });
            y += 46;

            if (announceParts.Count > 1)
            {
                var rows = new List<string>();
                for (int i = 0; i < announceParts.Count; i++) rows.Add((i + 1) + "     " + announceParts[i].Replace("\n", "   /   "));
                var listArea = new Rectangle(body.X, y, body.Width, Math.Max(40, body.Bottom - y));
                DrawRows(g, listArea, rows, onNow ? announceCurrent : -1, announceScroll, i => ShowAnnouncePart(i));
            }
            else if (onNow)
                DrawText(g, "On screen now:  " + Shorten(layers.SlideName, 40), small, Theme.Good, new Rectangle(body.X, y, body.Width, 20), StringAlignment.Near);
        }

        void MultiChanged() { settings.Save(); }

        void DrawCameras(Graphics g, Rectangle body, int y)
        {
            bool on = studio.MultiOn;
            ActionButton(g, new Rectangle(body.X, y, body.Width, 40),
                on ? "Showing side by side   (click to go back to the camera)" : "Show the cameras side by side",
                on ? Theme.Live : Theme.Accent, () => { studio.MultiOn = !studio.MultiOn; }, true);
            y += 50;

            var flow = new Flow(body.X, y, body.Width);
            Chip(g, flow, "2 windows", settings.MultiCount == 2, true, () => { settings.MultiCount = 2; if (multiWindow > 1) multiWindow = 1; MultiChanged(); }, null);
            Chip(g, flow, "3 windows", settings.MultiCount == 3, true, () => { settings.MultiCount = 3; MultiChanged(); }, null);
            ColorButton(g, flow, "Background", Settings.FromRgb(settings.MultiColor), () => PickColor(Settings.FromRgb(settings.MultiColor),
                c => { settings.MultiColor = Settings.ToRgb(c); MultiChanged(); }));
            y = flow.Bottom + 10;

            Section(g, body, ref y, "WINDOW TO SET");
            flow = new Flow(body.X, y, body.Width);
            for (int i = 0; i < settings.MultiCount; i++)
            {
                int w = i;
                Chip(g, flow, "Window " + (i + 1), multiWindow == i, true, () => multiWindow = w, null);
            }
            y = flow.Bottom + 10;

            Section(g, body, ref y, "WHICH PHONE IS IN WINDOW " + (multiWindow + 1));
            flow = new Flow(body.X, y, body.Width);
            int w0 = multiWindow;
            Chip(g, flow, "Nobody", settings.MultiSlot[w0] == 0, true, () => { settings.MultiSlot[w0] = 0; MultiChanged(); }, null);
            foreach (var phone in studio.Phones())
            {
                int slot = phone.Slot;
                Chip(g, flow, Shorten(phone.Name ?? ("Phone " + slot), 18), settings.MultiSlot[w0] == slot, true, () => { settings.MultiSlot[w0] = slot; MultiChanged(); }, null);
            }
            y = flow.Bottom + 10;

            Slider(g, body, ref y, "ZOOM", settings.MultiZoom[w0] + "%", 100, 300, settings.MultiZoom[w0],
                   v => settings.MultiZoom[w0] = v, MultiChanged);
            Slider(g, body, ref y, "MOVE LEFT / RIGHT", settings.MultiPanX[w0] + "", -100, 100, settings.MultiPanX[w0],
                   v => settings.MultiPanX[w0] = v, MultiChanged);
            Slider(g, body, ref y, "MOVE UP / DOWN", settings.MultiPanY[w0] + "", -100, 100, settings.MultiPanY[w0],
                   v => settings.MultiPanY[w0] = v, MultiChanged);

            Section(g, body, ref y, "WORDS AT THE BOTTOM LEFT   (optional)");
            PlaceBox(g, multiFooterBox, new Rectangle(body.X, y, body.Width, 34));
            y += 44;
            Paragraph(g, "Each window shows its phone live, even if that phone is not on air. The two logos along the bottom are the Split logos on the Logo tab. "
                + "This screen goes on air like a camera: pick any camera at the bottom to go back.",
                small, Theme.Muted, new Rectangle(body.X, y, body.Width, 80));
        }

        void SplitChanged()
        {
            settings.Save();
            studio.Overlays.RefreshAnnouncement();
        }

        void DrawSplitSettings(Graphics g, Rectangle body, int y)
        {
            var layers = studio.Overlays;
            Section(g, body, ref y, "WORDS");
            var flow = new Flow(body.X, y, body.Width);
            Chip(g, flow, "Cover the screen", !settings.AnnounceSplit, true, () => { settings.AnnounceSplit = false; settings.Save(); layers.SetAnnouncementSplit(false); }, null);
            Chip(g, flow, "Beside the camera", settings.AnnounceSplit, true, () => { settings.AnnounceSplit = true; settings.Save(); layers.SetAnnouncementSplit(true); }, null);
            y = flow.Bottom + 14;

            Section(g, body, ref y, "WIDTH OF THE CAMERA WINDOW");
            flow = new Flow(body.X, y, body.Width);
            foreach (int percent in new[] { 18, 24, 30, 36 })
            {
                int p = percent;
                Chip(g, flow, p + "%", settings.SplitCamPercent == p, true, () => { settings.SplitCamPercent = p; SplitChanged(); }, null);
            }
            y = flow.Bottom + 14;

            Section(g, body, ref y, "THE CAMERA PICTURE");
            flow = new Flow(body.X, y, body.Width);
            Chip(g, flow, "Fill the space", !settings.SplitFit, true, () => { settings.SplitFit = false; SplitChanged(); }, null);
            Chip(g, flow, "Whole picture", settings.SplitFit, true, () => { settings.SplitFit = true; SplitChanged(); }, null);
            y = flow.Bottom + 14;

            Paragraph(g, "Beside the camera: a narrow camera window on the left, the words big on the right, and two logos along the bottom (choose them on the Logo tab). "
                + "You can still switch cameras. \"Fill the space\" cuts a little off the camera picture; \"Whole picture\" keeps all of it with black bars. "
                + "Colours, see-through and heading style are on the Announcement page. Bible verses can use it too (Bible tab).",
                small, Theme.Muted, new Rectangle(body.X, y, body.Width, 130));
        }

        void DrawPictureSlides(Graphics g, Rectangle body, int y)
        {
            var layers = studio.Overlays;
            bool onNow = layers.SlideVisible;
            ButtonRow(g, new Rectangle(body.X, y, body.Width, 38),
                new[] { "◀  Previous", "Next  ▶", onNow ? "Hide slide" : "Nothing shown" },
                new[] { Theme.Chip, Theme.Accent, onNow ? Theme.Live : Theme.Chip },
                new Action[] { () => StepSlides(-1), () => StepSlides(1), layers.HideSlide },
                new[] { true, true, onNow });
            y += 46;
            Section(g, body, ref y, "PICTURE SLIDES   (click to show, right-click to remove)");
            var flow = new Flow(body.X, y, body.Width);
            Chip(g, flow, "+ Add pictures", false, true, AddSlides, null);
            y = flow.Bottom + 8;
            var names = slides.Names();
            var listArea = new Rectangle(body.X, y, body.Width, Math.Max(40, body.Bottom - y));
            if (names.Count == 0)
                Paragraph(g, "No pictures yet. Add flyers or announcements made as pictures.", small, Theme.Muted, listArea);
            else
                DrawRows(g, listArea, names, onNow ? slideCurrent : -1, slideScroll, n => ShowPictureSlide(n), (n, pt) => SlideMenu(names[n], pt));
        }

        void SlideMenu(string name, Point at)
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("Remove this picture", null, delegate { slides.Remove(name); slideCurrent = -1; });
            menu.Show(this, at);
        }
    }
}
