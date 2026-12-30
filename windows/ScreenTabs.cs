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
        TextBox timerLabelBox, slideHeadBox, slideTextBox;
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
            slideTextBox = MakeBox(true, 600);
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

        void ShowTypedAnnouncement()
        {
            string heading = slideHeadBox.Text.Trim(), text = slideTextBox.Text.Trim();
            if (heading.Length == 0 && text.Length == 0) return;
            studio.Overlays.ShowAnnouncement(heading, text);
            slideCurrent = -1;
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
            Section(g, body, ref y, "ANNOUNCEMENT   (heading and words)");
            PlaceBox(g, slideHeadBox, new Rectangle(body.X, y, body.Width, 34));
            y += 40;
            PlaceBox(g, slideTextBox, new Rectangle(body.X, y, body.Width, 72));
            y += 82;

            bool typed = slideHeadBox.Text.Trim().Length > 0 || slideTextBox.Text.Trim().Length > 0;
            bool onNow = layers.SlideVisible;
            ButtonRow(g, new Rectangle(body.X, y, body.Width, 40),
                new[] { "Show announcement", onNow ? "Hide slide" : "Nothing shown" },
                new[] { Theme.Accent, onNow ? Theme.Live : Theme.Chip },
                new Action[] { ShowTypedAnnouncement, layers.HideSlide },
                new[] { typed, onNow });
            y += 50;
            DrawText(g, onNow ? "On screen now:  " + Shorten(layers.SlideName, 40) : "No slide on screen.", small,
                     onNow ? Theme.Good : Theme.Muted, new Rectangle(body.X, y, body.Width, 20), StringAlignment.Near);
            y += 30;

            Section(g, body, ref y, "PICTURE SLIDES   (click to show, right-click to remove)");
            var flow = new Flow(body.X, y, body.Width);
            Chip(g, flow, "+ Add pictures", false, true, AddSlides, null);
            Chip(g, flow, "Previous", false, true, () => StepSlides(-1), null);
            Chip(g, flow, "Next", false, true, () => StepSlides(1), null);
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
