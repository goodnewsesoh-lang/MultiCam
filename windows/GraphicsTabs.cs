using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace MultiCam
{
    /// <summary>The side-panel pages for the logo, song lyrics, lower third, sermon notes and Bible search.</summary>
    public partial class Canvas
    {
        class ScrollState { public int Value; }

        class Scroller
        {
            public Rectangle Area;
            public ScrollState State;
            public int Max, Step;
        }

        readonly List<Scroller> scrollers = new List<Scroller>();
        readonly List<TextBox> boxes = new List<TextBox>();
        readonly List<TextBox> usedBoxes = new List<TextBox>();

        TextBox lyricTitle, lyricText, lowerHeadingBox, lowerBodyBox, sermonTitle, sermonText, bibleQuery;

        TextLibrary songs, notes;
        OrderOfService order;

        // lyrics
        readonly ScrollState lyricScroll = new ScrollState();
        List<string> lyricSlides = new List<string>();
        string lyricSlidesFor = "";
        int lyricCurrent = -1;

        // lower third
        int lowerStyle;                       // 0 lower third, 1 wide bar, 2 box + tag, 3 info bar
        public int LowerSource = -1;          // which page put the words on screen: 5 lower third, 6 sermon, 7 Bible

        // sermon notes
        readonly ScrollState sermonScroll = new ScrollState();
        readonly ScrollState orderScroll = new ScrollState();
        List<string> sermonPoints = new List<string>();
        string sermonPointsFor = "";
        int sermonCurrent = -1;

        // logo page
        Bitmap logoPreview;
        string logoPreviewName = "\u0001";

        // Bible
        string bibleCode = "KJV";
        List<int> bibleResults = new List<int>();
        string bibleMessage = "";
        readonly ScrollState resultScroll = new ScrollState();
        readonly ScrollState passageScroll = new ScrollState();
        int passageBook = -1, passageChapter, passageStart = -1, passageLength;
        int selectFrom, selectTo;
        bool passageNeedsScroll;
        float[] passageHeights;
        int passageHeightsWidth;
        string passageHeightsVersion = "";

        void InitGraphicsTabs()
        {
            songs = new TextLibrary(Path.Combine(Settings.DataFolder, "Songs"));
            notes = new TextLibrary(Path.Combine(Settings.DataFolder, "Sermon notes"));
            order = new OrderOfService(Settings.DataFolder);

            lyricTitle = MakeBox(false, 60);
            lyricText = MakeBox(true, 20000);
            lowerHeadingBox = MakeBox(false, 80);
            lowerBodyBox = MakeBox(false, 200);
            sermonTitle = MakeBox(false, 60);
            sermonText = MakeBox(true, 20000);
            bibleQuery = MakeBox(false, 120);
            InitScreenTabs();
            bibleQuery.KeyDown += delegate (object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; DoBibleSearch(); }
                else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; Focus(); }
            };
            lowerHeadingBox.KeyDown += delegate (object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; ShowTypedLower(); }
            };
            lowerBodyBox.KeyDown += delegate (object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; ShowTypedLower(); }
            };
        }

        public Overlays Layers() { return studio.Overlays; }

        /// <summary>For the automatic test: opens a page and fills it with sample text so that the drawing code runs.</summary>
        public void ShowPageForTest(int page)
        {
            lyricText.Text = "Glory to God in the Highest\nHallelujah\n\nWe serve a God\nwho never fails\n\nYahweh Yahweh";
            lyricTitle.Text = "Test song";
            sermonTitle.Text = "Thanksgiving";
            sermonText.Text = "Reasons for Thanksgiving | 1. For life\n2. For God's benefits (Psalm 103:1-5)\n3. For the cross";
            lowerHeadingBox.Text = "TESTIMONIES";
            slideHeadBox.Text = "Welcome";
            slideTextBox.Text = "First part of the announcement\r\n\r\nSecond part\r\n\r\nThird part";
            while (order.Items.Count < 14) order.Items.Add(new[] { "Test item " + order.Items.Count, "" });     // not saved
            if (Bible.Ready)
            {
                bibleQuery.Text = "love one another";
                DoBibleSearch();
                var kjv = Bible.Get("KJV");
                if (kjv != null && bibleResults.Count > 0) OpenPassage(kjv, bibleResults[0]);
            }
            SetTab((Tab)page);
        }

        /// <summary>For the automatic test: the first list on the open page scrolls with the wheel and with its scroll bar.</summary>
        public string ScrollSelfCheck(Size size)
        {
            using (var image = new Bitmap(size.Width, size.Height))
            using (var g = Graphics.FromImage(image))
            {
                Render(g, size);
                if (scrollers.Count == 0) return "no list on this page";
                var list = scrollers[0];
                if (list.Max <= 0) return "the list is short, so there is nothing to scroll";
                if (list.State.Value != 0) return "the list did not start at the top";
                ScrollAt(new Point(list.Area.X + 20, list.Area.Y + 20), -120);
                if (list.State.Value != list.Step) return "the wheel did not scroll the list";
                ScrollAt(new Point(list.Area.X + 20, list.Area.Y + 20), 120);
                Render(g, size);
                var bar = hits.Find(h => h.DragPoint != null);
                if (bar == null) return "there is no scroll bar";
                bar.DragPoint(new Point(bar.Area.X + 8, list.Area.Bottom));
                if (list.State.Value != list.Max) return "dragging the scroll bar to the bottom reached " + list.State.Value + " of " + list.Max;
                return null;
            }
        }

        bool TypingInGraphicsBox { get { return boxes.Exists(b => b.Visible && b.Focused); } }

        TextBox MakeBox(bool multiline, int maxLength)
        {
            var box = new TextBox
            {
                BorderStyle = BorderStyle.None,
                BackColor = Color.FromArgb(10, 12, 18),
                ForeColor = Theme.Text,
                Font = new Font("Segoe UI", 10.5f),
                Multiline = multiline,
                MaxLength = maxLength,
                Visible = false
            };
            if (multiline)
            {
                box.ScrollBars = ScrollBars.Vertical;
                box.AcceptsReturn = true;
                box.WordWrap = true;
            }
            box.MouseWheel += BoxWheel;
            Controls.Add(box);
            boxes.Add(box);
            return box;
        }

        void BeginBoxes() { usedBoxes.Clear(); }

        void EndBoxes(bool messagesTab)
        {
            foreach (var box in boxes)
                if (box.Visible && !usedBoxes.Contains(box)) box.Visible = false;
            if (!messagesTab && input.Visible) input.Visible = false;
        }

        void PlaceBox(Graphics g, TextBox box, Rectangle frame)
        {
            Fill(g, frame, 8, Color.FromArgb(10, 12, 18));
            Rectangle inner = box.Multiline
                ? new Rectangle(frame.X + 10, frame.Y + 8, frame.Width - 20, frame.Height - 16)
                : new Rectangle(frame.X + 10, frame.Y + (frame.Height - box.PreferredHeight) / 2, frame.Width - 20, box.PreferredHeight);
            if (box.Bounds != inner) box.Bounds = inner;
            if (!box.Visible) box.Visible = true;
            usedBoxes.Add(box);
        }

        int wheelRemainder;

        /// <summary>Scrolls the list under the pointer. False if the pointer is not over a list.</summary>
        bool ScrollAt(Point at, int delta)
        {
            var area = scrollers.Find(s => s.Area.Contains(at));
            if (area == null) return false;
            wheelRemainder += delta;
            int notches = wheelRemainder / 120;
            wheelRemainder -= notches * 120;
            if (notches != 0)
            {
                area.State.Value = Settings.Clamp(area.State.Value - notches * area.Step, 0, area.Max);
                Invalidate();
            }
            return true;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (!ScrollAt(e.Location, e.Delta)) base.OnMouseWheel(e);
        }

        /// <summary>The wheel goes to the text box that has the focus, so pass it on to the list under the pointer.</summary>
        void BoxWheel(object sender, MouseEventArgs e)
        {
            var box = (TextBox)sender;
            Point at = PointToClient(Cursor.Position);
            if (box.Bounds.Contains(at)) return;          // over the box itself: it scrolls its own text
            if (ScrollAt(at, e.Delta))
            {
                var handled = e as HandledMouseEventArgs;
                if (handled != null) handled.Handled = true;
            }
        }

        // ---------------------------------------------------------------- shared pieces

        void Section(Graphics g, Rectangle body, ref int y, string text)
        {
            DrawText(g, text, smallBold, Theme.Muted, new Rectangle(body.X, y, body.Width, 18), StringAlignment.Near);
            y += 22;
        }

        void ActionButton(Graphics g, Rectangle r, string label, Color fill, Action click, bool enabled)
        {
            Color color = !enabled ? Theme.Chip : (r.Contains(mouse) && fill == Theme.Chip) ? Theme.PanelHover : fill;
            Fill(g, r, 8, color);
            DrawText(g, label, bold, enabled ? Color.White : Color.FromArgb(90, 98, 118), r, StringAlignment.Center);
            if (enabled) hits.Add(new Hit { Area = r, Click = click });
        }

        /// <summary>Three buttons side by side in one row.</summary>
        void ButtonRow(Graphics g, Rectangle row, string[] labels, Color[] colors, Action[] clicks, bool[] enabled)
        {
            int gap = 8;
            int width = (row.Width - gap * (labels.Length - 1)) / labels.Length;
            for (int i = 0; i < labels.Length; i++)
                ActionButton(g, new Rectangle(row.X + i * (width + gap), row.Y, width, row.Height), labels[i], colors[i], clicks[i], enabled[i]);
        }

        void Slider(Graphics g, Rectangle body, ref int y, string label, string valueText, int min, int max, int value, Action<int> set, Action done)
        {
            DrawText(g, label, smallBold, Theme.Muted, new Rectangle(body.X, y, 200, 18), StringAlignment.Near);
            DrawText(g, valueText, smallBold, Theme.Text, new Rectangle(body.Right - 200, y, 200, 18), StringAlignment.Far);
            y += 22;
            var track = new Rectangle(body.X + 12, y + 8, body.Width - 24, 6);
            Fill(g, track, 3, Theme.Chip);
            int thumb = track.X + (value - min) * track.Width / (max - min);
            using (var brush = new SolidBrush(Theme.Accent)) g.FillRectangle(brush, track.X, track.Y, thumb - track.X, track.Height);
            using (var brush = new SolidBrush(Color.White)) g.FillEllipse(brush, thumb - 11, track.Y + 3 - 11, 22, 22);
            hits.Add(new Hit
            {
                Area = Rectangle.Inflate(track, 14, 14),
                Drag = x => set(Settings.Clamp(min + (int)Math.Round((x - track.X) * (double)(max - min) / track.Width), min, max)),
                DragEnd = done
            });
            y += 36;
        }

        /// <summary>A scroll bar on the right edge of a list. Drag the handle, or click the strip to jump there.</summary>
        void ScrollBar(Graphics g, Rectangle area, ScrollState state, int max, int handleHeight)
        {
            if (max <= 0) return;
            var strip = new Rectangle(area.Right - 16, area.Y, 16, area.Height);
            Fill(g, new Rectangle(strip.X + 4, strip.Y, 8, strip.Height), 4, Color.FromArgb(26, 30, 42));
            int travel = Math.Max(1, strip.Height - handleHeight);
            int handleY = strip.Y + travel * state.Value / max;
            var handle = new Rectangle(strip.X + 2, handleY, 12, handleHeight);
            Fill(g, handle, 6, handle.Contains(mouse) ? Theme.Accent : Color.FromArgb(120, 130, 160));
            hits.Add(new Hit
            {
                Area = Rectangle.Inflate(strip, 4, 0),
                DragPoint = p => { state.Value = Settings.Clamp((p.Y - strip.Y - handleHeight / 2) * max / travel, 0, max); }
            });
        }

        /// <summary>A scrolling list of rows. Clicking a row calls click with its number; right-clicking calls right.</summary>
        void DrawRows(Graphics g, Rectangle area, List<string> rows, int selected, ScrollState scroll, Action<int> click, Action<int, Point> right = null)
        {
            const int rowHeight = 34, gap = 4;
            int step = rowHeight + gap;
            int visible = Math.Max(1, (area.Height + gap) / step);
            int maxScroll = Math.Max(0, rows.Count - visible);
            scroll.Value = Settings.Clamp(scroll.Value, 0, maxScroll);
            int rightPad = maxScroll > 0 ? 22 : 0;
            for (int n = 0; n < visible && scroll.Value + n < rows.Count; n++)
            {
                int i = scroll.Value + n;
                var r = new Rectangle(area.X, area.Y + n * step, area.Width - rightPad, rowHeight);
                bool chosen = i == selected;
                Fill(g, r, 6, chosen ? Theme.Accent : r.Contains(mouse) ? Theme.PanelHover : Theme.Chip);
                DrawText(g, rows[i], normal, chosen ? Color.White : Theme.Text, new Rectangle(r.X + 10, r.Y, r.Width - 20, r.Height), StringAlignment.Near);
                int index = i;
                var hit = new Hit { Area = r, Click = () => click(index) };
                if (right != null) hit.Right = pt => right(index, pt);
                hits.Add(hit);
            }
            ScrollBar(g, area, scroll, maxScroll, Math.Max(30, area.Height * visible / Math.Max(1, rows.Count)));
            scrollers.Add(new Scroller { Area = area, State = scroll, Max = maxScroll, Step = 1 });
        }

        void Say(string text)
        {
            MessageBox.Show(FindForm(), text, "MultiCam");
        }

        // ---------------------------------------------------------------- hotkeys and actions

        public void ToggleLogo()
        {
            bool on = !(settings.LogoOn || settings.Logo2On);
            settings.LogoOn = on; settings.Logo2On = on;
            settings.Save();
            studio.Overlays.LogoChanged();
            Invalidate();
        }

        /// <summary>Arrow keys: next or previous slide or point on the page that is open. False if this page has none.</summary>
        public bool Step(int direction)
        {
            if (tab == Tab.Lyrics) return StepLyrics(direction);
            if (tab == Tab.Sermon) return StepSermon(direction);
            if (tab == Tab.Slides) return StepSlides(direction);
            return false;
        }

        // ---------------------------------------------------------------- logo page

        int logoSlot;   // 0 logo 1, 1 logo 2, 2 split bottom left, 3 split bottom right

        string SlotName(int slot)
        {
            return slot == 0 ? settings.LogoName : slot == 1 ? settings.Logo2Name : slot == 2 ? settings.SplitLogoA : settings.SplitLogoB;
        }

        void SetSlotName(int slot, string name)
        {
            if (slot == 0) settings.LogoName = name;
            else if (slot == 1) settings.Logo2Name = name;
            else if (slot == 2) settings.SplitLogoA = name;
            else settings.SplitLogoB = name;
        }

        void DrawLogoTab(Graphics g, Rectangle body)
        {
            int y = body.Y;
            var library = studio.Overlays.Logos;
            Section(g, body, ref y, "WHICH LOGO ARE YOU SETTING?");
            var flow = new Flow(body.X, y, body.Width);
            string[] slotNames = { "Logo 1", "Logo 2", "Split: bottom left", "Split: bottom right" };
            for (int i = 0; i < slotNames.Length; i++)
            {
                int slot = i;
                Chip(g, flow, slotNames[i], logoSlot == i, true, () => { logoSlot = slot; }, null);
            }
            y = flow.Bottom + 14;

            Section(g, body, ref y, "CHURCH LOGOS   (click one to use it, right-click to remove)");
            flow = new Flow(body.X, y, body.Width);
            string current = SlotName(logoSlot);
            foreach (var name in library.Names())
            {
                string logo = name;
                Chip(g, flow, Shorten(name, 22), current == name, true, () => ChooseLogo(logo), pt => LogoMenu(logo, pt));
            }
            Chip(g, flow, "None", string.IsNullOrEmpty(current), true, () => ChooseLogo(""), null);
            Chip(g, flow, "+ Add a logo", false, true, AddLogo, null);
            y = flow.Bottom + 14;

            if (logoSlot <= 1)
            {
                bool two = logoSlot == 1;
                bool on = two ? settings.Logo2On : settings.LogoOn;
                ActionButton(g, new Rectangle(body.X, y, body.Width, 40),
                             (two ? "Logo 2" : "Logo 1") + (on ? " is ON   (press L to hide the logos)" : " is OFF   (press L to show the logos)"),
                             on ? Theme.Good : Theme.Chip, delegate
                             {
                                 if (two) settings.Logo2On = !settings.Logo2On; else settings.LogoOn = !settings.LogoOn;
                                 settings.Save(); studio.Overlays.LogoChanged();
                             }, true);
                y += 54;

                Section(g, body, ref y, "PLACE");
                flow = new Flow(body.X, y, body.Width);
                string[] corners = { "Top left", "Top right", "Bottom left", "Bottom right" };
                int cur = two ? settings.Logo2Corner : settings.LogoCorner;
                for (int i = 0; i < corners.Length; i++)
                {
                    int corner = i;
                    Chip(g, flow, corners[i], cur == i, true, delegate
                    {
                        if (two) settings.Logo2Corner = corner; else settings.LogoCorner = corner;
                        settings.Save(); studio.Overlays.LogoChanged();
                    }, null);
                }
                y = flow.Bottom + 14;

                int size = two ? settings.Logo2Size : settings.LogoSize;
                int opacity = two ? settings.Logo2Opacity : settings.LogoOpacity;
                Slider(g, body, ref y, "SIZE", size + "%", 5, 40, size,
                       v => { if (two) settings.Logo2Size = v; else settings.LogoSize = v; studio.Overlays.LogoChanged(); }, settings.Save);
                Slider(g, body, ref y, "VISIBILITY (lower it to make the logo see-through)", opacity + "%", 20, 100, opacity,
                       v => { if (two) settings.Logo2Opacity = v; else settings.LogoOpacity = v; studio.Overlays.LogoChanged(); }, settings.Save);
            }
            else
            {
                Slider(g, body, ref y, "HEIGHT OF THE TWO LOGOS ALONG THE BOTTOM", settings.SplitLogoHeight + "%", 6, 30, settings.SplitLogoHeight,
                       v => { settings.SplitLogoHeight = v; studio.Overlays.LogoChanged(); }, settings.Save);
                Paragraph(g, "These two logos only show on the Beside the camera screen and the Cameras side by side screen.",
                          small, Theme.Muted, new Rectangle(body.X, y, body.Width, 40));
                y += 46;
            }

            if (logoPreviewName != current)
            {
                if (logoPreview != null) logoPreview.Dispose();
                logoPreview = string.IsNullOrEmpty(current) ? null : library.Load(current);
                logoPreviewName = current;
            }
            if (y + 70 < body.Bottom)
            {
                var box = new Rectangle(body.X, y, 160, Math.Min(100, body.Bottom - y - 30));
                Fill(g, box, 8, Color.FromArgb(10, 12, 18));
                if (logoPreview != null) g.DrawImage(logoPreview, Phone.Fit(logoPreview.Size, Rectangle.Inflate(box, -8, -8)));
                else DrawText(g, "No logo", small, Theme.Muted, box, StringAlignment.Center);
                Paragraph(g, "The logos are on the on-air picture, so they are in EasyWorship, recordings and snapshots. They go away when you press Black.",
                          small, Theme.Muted, new Rectangle(box.Right + 14, y, body.Right - box.Right - 14, box.Height));
            }
        }

        void ChooseLogo(string name)
        {
            SetSlotName(logoSlot, name);
            if (logoSlot == 0 && name != "") settings.LogoOn = true;
            if (logoSlot == 1 && name != "") settings.Logo2On = true;
            settings.Save();
            studio.Overlays.LogoChanged();
        }

        void AddLogo()
        {
            using (var dialog = new OpenFileDialog())
            {
                dialog.Title = "Choose the church logo";
                dialog.Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif|All files|*.*";
                if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
                try { ChooseLogo(studio.Overlays.Logos.Import(dialog.FileName)); }
                catch (Exception e) { Say("That picture could not be used.\n\n" + e.Message); }
            }
        }

        void LogoMenu(string name, Point at)
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("Remove this logo", null, delegate
            {
                studio.Overlays.Logos.Remove(name);
                for (int slot = 0; slot < 4; slot++) if (SlotName(slot) == name) SetSlotName(slot, "");
                settings.Save();
                studio.Overlays.LogoChanged();
            });
            menu.Show(this, at);
        }

        // ---------------------------------------------------------------- lyrics page

        void DrawLyricsTab(Graphics g, Rectangle body)
        {
            var layers = studio.Overlays;
            int y = body.Y;
            Section(g, body, ref y, "SAVED SONGS   (right-click to delete)");
            var flow = new Flow(body.X, y, body.Width);
            foreach (var name in songs.Names())
            {
                string song = name;
                Chip(g, flow, Shorten(name, 20), lyricTitle.Text.Trim() == name, true, () => OpenSong(song), pt => SongMenu(song, pt));
            }
            Chip(g, flow, "+ New song", false, true, NewSong, null);
            y = flow.Bottom + 10;

            PlaceBox(g, lyricTitle, new Rectangle(body.X, y, body.Width, 34));
            y += 40;
            int controlsHeight = 46;
            int rest = body.Bottom - y - controlsHeight - 40 - 22;
            int boxHeight = Settings.Clamp(rest * 45 / 100, 70, 170);
            PlaceBox(g, lyricText, new Rectangle(body.X, y, body.Width, boxHeight));
            y += boxHeight + 8;
            DrawText(g, "Type the song. A blank line starts a new slide.", small, Theme.Muted, new Rectangle(body.X, y, body.Width - 110, 28), StringAlignment.Near);
            ActionButton(g, new Rectangle(body.Right - 104, y, 104, 28), "Save song", Theme.Chip, SaveSong, true);
            y += 36;

            if (lyricSlidesFor != lyricText.Text)
            {
                lyricSlidesFor = lyricText.Text;
                lyricSlides = TextLibrary.Slides(lyricText.Text);
                if (lyricCurrent >= lyricSlides.Count) lyricCurrent = -1;
            }
            Section(g, body, ref y, "SLIDES   (click one to show it)");
            var rowsArea = new Rectangle(body.X, y, body.Width, Math.Max(40, body.Bottom - y - controlsHeight));
            var rows = new List<string>();
            for (int i = 0; i < lyricSlides.Count; i++) rows.Add((i + 1) + "     " + lyricSlides[i].Replace("\n", "   /   "));
            if (rows.Count == 0) Paragraph(g, "Your slides will appear here.", normal, Theme.Muted, rowsArea);
            else DrawRows(g, rowsArea, rows, layers.LyricsVisible ? lyricCurrent : -1, lyricScroll, i => ShowSlide(i));

            var row = new Rectangle(body.X, body.Bottom - 40, body.Width, 40);
            bool any = lyricSlides.Count > 0;
            ButtonRow(g, row,
                new[] { "◀  Previous", "Next  ▶", layers.LyricsVisible ? "Hide lyrics  (H)" : "Show lyrics  (H)" },
                new[] { Theme.Chip, Theme.Accent, layers.LyricsVisible ? Theme.Live : Theme.Good },
                new Action[] { () => StepLyrics(-1), () => StepLyrics(1), layers.ToggleLyrics },
                new[] { any, any, layers.LyricsVisible || layers.LyricsText.Length > 0 });
        }

        void ShowSlide(int i)
        {
            if (i < 0 || i >= lyricSlides.Count) return;
            lyricCurrent = i;
            studio.Overlays.ShowLyrics(lyricSlides[i]);
        }

        bool StepLyrics(int direction)
        {
            if (lyricSlides.Count == 0) return false;
            int next = lyricCurrent < 0 ? (direction > 0 ? 0 : lyricSlides.Count - 1) : lyricCurrent + direction;
            ShowSlide(Settings.Clamp(next, 0, lyricSlides.Count - 1));
            Invalidate();
            return true;
        }

        void OpenSong(string name)
        {
            lyricTitle.Text = name;
            lyricText.Text = songs.Load(name);
            lyricCurrent = -1;
            lyricScroll.Value = 0;
        }

        void NewSong()
        {
            lyricTitle.Clear();
            lyricText.Clear();
            lyricCurrent = -1;
            lyricScroll.Value = 0;
        }

        void SaveSong()
        {
            try
            {
                string name = songs.Save(lyricTitle.Text, lyricText.Text);
                lyricTitle.Text = name;
            }
            catch (Exception e) { Say(e.Message); }
        }

        void SongMenu(string name, Point at)
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("Delete this song", null, delegate
            {
                if (MessageBox.Show(FindForm(), "Delete the song \"" + name + "\"?", "MultiCam", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                songs.Delete(name);
                if (lyricTitle.Text.Trim() == name) NewSong();
            });
            menu.Show(this, at);
        }

        // ---------------------------------------------------------------- lower third page

        void DrawLowerTab(Graphics g, Rectangle body)
        {
            var layers = studio.Overlays;
            if (barLookOpen) { DrawBarLook(g, body); return; }
            int y = body.Y;
            string[] headLabels = { "HEADING   (for example TESTIMONIES)", "HEADING   (for example TESTIMONIES)",
                                    "MAIN TEXT   (the white words in the dark box)", "TAB TEXT   (for example ALTAR CALL INFORMATION:)" };
            string[] bodyLabels = { "SECOND LINE   (optional, for example a name or a topic)", "SECOND LINE   (optional, for example a name or a topic)",
                                    "TAG   (the small coloured label, for example MESSAGE)", "THE INFORMATION   ([[words in double brackets]] and emails are coloured)" };
            Section(g, body, ref y, headLabels[lowerStyle]);
            PlaceBox(g, lowerHeadingBox, new Rectangle(body.X, y, body.Width, 34));
            y += 42;
            Section(g, body, ref y, bodyLabels[lowerStyle]);
            PlaceBox(g, lowerBodyBox, new Rectangle(body.X, y, body.Width, 34));
            y += 44;

            var flow = new Flow(body.X, y, body.Width);
            Chip(g, flow, "Small bar", lowerStyle == 0, true, () => lowerStyle = 0, null);
            Chip(g, flow, "Wide bar", lowerStyle == 1, true, () => lowerStyle = 1, null);
            Chip(g, flow, "Box + tag", lowerStyle == 2, true, () => lowerStyle = 2, null);
            Chip(g, flow, "Info bar", lowerStyle == 3, true, () => lowerStyle = 3, null);
            for (int i = 0; i < Overlays.AccentNames.Length; i++)
            {
                int accent = i;
                Chip(g, flow, Overlays.AccentNames[i], settings.AccentIndex == i, true,
                     () => { settings.AccentIndex = accent; settings.Save(); layers.StyleChanged(); }, null);
            }
            Chip(g, flow, "Look & style...", false, true, () => barLookOpen = true, null);
            y = flow.Bottom + 12;

            bool typed = lowerHeadingBox.Text.Trim().Length > 0 || lowerBodyBox.Text.Trim().Length > 0;
            bool onNow = layers.LowerVisible;
            ButtonRow(g, new Rectangle(body.X, y, body.Width, 40),
                new[] { "Show on screen", onNow ? "Hide  (T)" : "Show again  (T)" },
                new[] { Theme.Accent, onNow ? Theme.Live : Theme.Chip },
                new Action[] { ShowTypedLower, layers.ToggleLower },
                new[] { typed, onNow || layers.LowerHeading.Length > 0 || layers.LowerBody.Length > 0 });
            y += 50;

            string status = onNow ? "On screen now:  " + (layers.LowerHeading + "  " + layers.LowerBody).Trim() : "Nothing is on screen.";
            DrawText(g, Shorten(status, 70), small, onNow ? Theme.Good : Theme.Muted, new Rectangle(body.X, y, body.Width, 20), StringAlignment.Near);
            y += 30;

            Section(g, body, ref y, "ORDER OF SERVICE   (right-click to edit)");
            ActionButton(g, new Rectangle(body.Right - 170, y - 26, 170, 24), "+ Add typed text to list", Theme.Chip, AddOrderItem, typed);
            var listArea = new Rectangle(body.X, y, body.Width, Math.Max(40, body.Bottom - y));
            var items = new List<string>();
            foreach (var item in order.Items) items.Add(item[1].Length > 0 ? item[0] + "  -  " + item[1] : item[0]);
            DrawRows(g, listArea, items, -1, orderScroll, n => ShowOrderItem(order.Items[n]), (n, pt) => OrderMenu(order.Items[n], pt));
        }

        void ShowTypedLower()
        {
            string heading = lowerHeadingBox.Text.Trim(), body = lowerBodyBox.Text.Trim();
            if (heading.Length == 0 && body.Length == 0) return;
            studio.Overlays.ShowLower(lowerStyle, heading, body, settings.LowerMiddle);
            LowerSource = 5;
        }

        void ShowOrderItem(string[] item)
        {
            lowerHeadingBox.Text = item[0];
            lowerBodyBox.Text = item[1];
            ShowTypedLower();
        }

        void AddOrderItem()
        {
            order.Items.Add(new[] { lowerHeadingBox.Text.Trim(), lowerBodyBox.Text.Trim() });
            order.Save();
        }

        void OrderMenu(string[] item, Point at)
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("Edit (move it to the boxes)", null, delegate
            {
                order.Items.Remove(item);
                order.Save();
                lowerHeadingBox.Text = item[0];
                lowerBodyBox.Text = item[1];
            });
            menu.Items.Add("Remove from the list", null, delegate { order.Items.Remove(item); order.Save(); });
            menu.Show(this, at);
        }

        // ---------------------------------------------------------------- sermon notes page

        void DrawSermonTab(Graphics g, Rectangle body)
        {
            var layers = studio.Overlays;
            if (barLookOpen) { DrawBarLook(g, body); return; }
            int y = body.Y;
            Section(g, body, ref y, "SAVED NOTES   (right-click to delete)");
            var flow = new Flow(body.X, y, body.Width);
            foreach (var name in notes.Names())
            {
                string note = name;
                Chip(g, flow, Shorten(name, 20), sermonTitle.Text.Trim() == name, true, () => OpenNotes(note), pt => NotesMenu(note, pt));
            }
            Chip(g, flow, "+ New notes", false, true, NewNotes, null);
            Chip(g, flow, "Look & style...", false, true, () => barLookOpen = true, null);
            y = flow.Bottom + 10;

            PlaceBox(g, sermonTitle, new Rectangle(body.X, y, body.Width, 34));
            y += 40;
            int controlsHeight = 46;
            int rest = body.Bottom - y - controlsHeight - 40 - 22;
            int boxHeight = Settings.Clamp(rest * 45 / 100, 70, 170);
            PlaceBox(g, sermonText, new Rectangle(body.X, y, body.Width, boxHeight));
            y += boxHeight + 8;
            DrawText(g, "One point on each line.   Heading | point   gives it its own heading.", small, Theme.Muted,
                     new Rectangle(body.X, y, body.Width - 110, 28), StringAlignment.Near);
            ActionButton(g, new Rectangle(body.Right - 104, y, 104, 28), "Save notes", Theme.Chip, SaveNotes, true);
            y += 36;

            if (sermonPointsFor != sermonText.Text)
            {
                sermonPointsFor = sermonText.Text;
                sermonPoints = TextLibrary.Points(sermonText.Text);
                if (sermonCurrent >= sermonPoints.Count) sermonCurrent = -1;
            }
            Section(g, body, ref y, "POINTS   (click one to show it)");
            var rowsArea = new Rectangle(body.X, y, body.Width, Math.Max(40, body.Bottom - y - controlsHeight));
            var rows = new List<string>();
            for (int i = 0; i < sermonPoints.Count; i++) rows.Add((i + 1) + "     " + sermonPoints[i]);
            if (rows.Count == 0) Paragraph(g, "Your points will appear here.", normal, Theme.Muted, rowsArea);
            else DrawRows(g, rowsArea, rows, layers.LowerVisible && LowerSource == 6 ? sermonCurrent : -1, sermonScroll, i => ShowPoint(i));

            bool any = sermonPoints.Count > 0;
            bool mine = layers.LowerVisible && LowerSource == 6;
            ButtonRow(g, new Rectangle(body.X, body.Bottom - 40, body.Width, 40),
                new[] { "◀  Previous", "Next  ▶", mine ? "Hide  (T)" : "Show  (T)" },
                new[] { Theme.Chip, Theme.Accent, mine ? Theme.Live : Theme.Good },
                new Action[] { () => StepSermon(-1), () => StepSermon(1), layers.ToggleLower },
                new[] { any, any, layers.LowerHeading.Length > 0 || layers.LowerBody.Length > 0 });
        }

        void ShowPoint(int i)
        {
            if (i < 0 || i >= sermonPoints.Count) return;
            sermonCurrent = i;
            string line = sermonPoints[i];
            string heading = sermonTitle.Text.Trim(), body = line;
            int bar = line.IndexOf('|');
            if (bar >= 0) { heading = line.Substring(0, bar).Trim(); body = line.Substring(bar + 1).Trim(); }
            studio.Overlays.ShowLower(1, heading, body);
            LowerSource = 6;
        }

        bool StepSermon(int direction)
        {
            if (sermonPoints.Count == 0) return false;
            int next = sermonCurrent < 0 ? (direction > 0 ? 0 : sermonPoints.Count - 1) : sermonCurrent + direction;
            ShowPoint(Settings.Clamp(next, 0, sermonPoints.Count - 1));
            Invalidate();
            return true;
        }

        void OpenNotes(string name)
        {
            sermonTitle.Text = name;
            sermonText.Text = notes.Load(name);
            sermonCurrent = -1;
            sermonScroll.Value = 0;
        }

        void NewNotes()
        {
            sermonTitle.Clear();
            sermonText.Clear();
            sermonCurrent = -1;
            sermonScroll.Value = 0;
        }

        void SaveNotes()
        {
            try { sermonTitle.Text = notes.Save(sermonTitle.Text, sermonText.Text); }
            catch (Exception e) { Say(e.Message); }
        }

        void NotesMenu(string name, Point at)
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("Delete these notes", null, delegate
            {
                if (MessageBox.Show(FindForm(), "Delete the notes \"" + name + "\"?", "MultiCam", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                notes.Delete(name);
                if (sermonTitle.Text.Trim() == name) NewNotes();
            });
            menu.Show(this, at);
        }

        // ---------------------------------------------------------------- Bible page

        void DrawBibleTab(Graphics g, Rectangle body)
        {
            Bible.StartLoading();
            var layers = studio.Overlays;
            int y = body.Y;

            var flow = new Flow(body.X, y, body.Width);
            for (int i = 0; i < Bible.Codes.Length; i++)
            {
                string code = Bible.Codes[i];
                Chip(g, flow, code + "  " + Bible.Names[i], bibleCode == code, true, () => ChooseBible(code), null);
            }
            y = flow.Bottom + 10;

            var version = Bible.Get(bibleCode);
            if (version == null)
            {
                string wait = Bible.LoadError != null ? "The Bible could not be loaded: " + Bible.LoadError : "Loading the Bible...";
                Paragraph(g, wait, normal, Bible.LoadError != null ? Theme.Live : Theme.Muted, new Rectangle(body.X, y, body.Width, 40));
                return;
            }

            PlaceBox(g, bibleQuery, new Rectangle(body.X, y, body.Width - 94, 36));
            ActionButton(g, new Rectangle(body.Right - 86, y, 86, 36), "Search", Theme.Accent, DoBibleSearch, true);
            y += 42;
            DrawText(g, "Type words from the verse (love one another) or a place (John 3:16, Psalm 103:1-5).", small, Theme.Muted,
                     new Rectangle(body.X, y, body.Width, 18), StringAlignment.Near);
            y += 24;

            int controlsHeight = 152;
            int remaining = body.Bottom - y - controlsHeight;
            int resultsHeight = bibleResults.Count > 0 ? Math.Max(60, remaining * 36 / 100) : (bibleMessage.Length > 0 ? 24 : 0);
            if (bibleResults.Count > 0)
            {
                Section(g, body, ref y, "RESULTS   (" + bibleResults.Count + (bibleResults.Count >= 60 ? " or more" : "") + ")" + (bibleMessage.Length > 0 ? "   " + bibleMessage : ""));
                resultsHeight -= 22;
                var area = new Rectangle(body.X, y, body.Width, Math.Max(40, resultsHeight));
                var rows = new List<string>();
                foreach (int v in bibleResults) rows.Add(version.Reference(v) + "     " + version.Text[v]);
                DrawRows(g, area, rows, -1, resultScroll, n => OpenPassage(version, bibleResults[n]));
                y = area.Bottom + 10;
            }
            else if (bibleMessage.Length > 0)
            {
                DrawText(g, bibleMessage, normal, Theme.Warn, new Rectangle(body.X, y, body.Width, 22), StringAlignment.Near);
                y += 28;
            }

            if (passageStart >= 0)
            {
                string title = Bible.BookNames[passageBook] + " " + passageChapter + "   (" + version.Code + ")";
                Section(g, body, ref y, title.ToUpperInvariant() + "   -   click a verse to choose it");
                var area = new Rectangle(body.X, y, body.Width, Math.Max(50, body.Bottom - y - controlsHeight - 6));
                DrawPassage(g, area, version);
                y = area.Bottom + 8;
                DrawBibleControls(g, new Rectangle(body.X, body.Bottom - controlsHeight, body.Width, controlsHeight), version);
            }
            else if (bibleResults.Count == 0 && bibleMessage.Length == 0)
            {
                Paragraph(g, "Pick a result, or type a place such as John 3:16, to read it here. Then press Show on screen to put it on the on-air picture, or go and type it in EasyWorship.",
                          normal, Theme.Muted, new Rectangle(body.X, y, body.Width, 80));
            }
        }

        void DrawBibleControls(Graphics g, Rectangle area, BibleVersion version)
        {
            var layers = studio.Overlays;
            string chosen = SelectionTitle(version);
            DrawText(g, "Chosen:  " + chosen, bold, Theme.Text, new Rectangle(area.X, area.Y, area.Width, 22), StringAlignment.Near);
            var flow = new Flow(area.X, area.Y + 26, area.Width);
            Chip(g, flow, "+ next verse", false, true, () => ExtendSelection(version, 1), null);
            Chip(g, flow, "- last verse", false, selectTo > selectFrom, () => ExtendSelection(version, -1), null);
            bool mine = layers.LowerVisible && LowerSource == 7;
            var buttons = new Rectangle(area.X, flow.Bottom + 8, area.Width, 38);
            ButtonRow(g, buttons,
                new[] { "Show on screen", mine ? "Hide  (T)" : "Show again  (T)" },
                new[] { Theme.Accent, mine ? Theme.Live : Theme.Chip },
                new Action[] { () => ShowScripture(version), layers.ToggleLower },
                new[] { selectFrom > 0, layers.LowerHeading.Length > 0 || layers.LowerBody.Length > 0 });
            bool slideOn = layers.SlideVisible;
            ButtonRow(g, new Rectangle(area.X, buttons.Bottom + 8, area.Width, 38),
                new[] { "Full screen", "Beside camera", slideOn ? "Hide it" : "Nothing shown" },
                new[] { Theme.Accent, Theme.Accent, slideOn ? Theme.Live : Theme.Chip },
                new Action[] { () => ShowScriptureSlide(version, false), () => ShowScriptureSlide(version, true), layers.HideSlide },
                new[] { selectFrom > 0, selectFrom > 0, slideOn });
        }

        string SelectionTitle(BibleVersion version)
        {
            if (selectFrom <= 0) return "(nothing yet)";
            string text = Bible.BookNames[passageBook] + " " + passageChapter + ":" + selectFrom;
            if (selectTo > selectFrom) text += "-" + selectTo;
            return text + "  (" + version.Code + ")";
        }

        void DrawPassage(Graphics g, Rectangle area, BibleVersion version)
        {
            Fill(g, area, 8, Color.FromArgb(10, 12, 18));
            var inner = new Rectangle(area.X + 10, area.Y + 6, area.Width - 36, area.Height - 12);
            int numberWidth = 34;
            int textWidth = inner.Width - numberWidth - 12;

            if (passageHeights == null || passageHeightsWidth != textWidth || passageHeightsVersion != version.Code + passageBook + ":" + passageChapter)
            {
                passageHeights = new float[passageLength];
                for (int i = 0; i < passageLength; i++)
                    passageHeights[i] = g.MeasureString(version.Text[passageStart + i], normal, textWidth).Height + 8;
                passageHeightsWidth = textWidth;
                passageHeightsVersion = version.Code + passageBook + ":" + passageChapter;
            }

            float total = 0;
            foreach (var h in passageHeights) total += h;
            int max = Math.Max(0, (int)total - inner.Height + 10);
            if (passageNeedsScroll)
            {
                float top = 0;
                for (int i = 0; i < passageLength && version.Verse[passageStart + i] < selectFrom; i++) top += passageHeights[i];
                passageScroll.Value = (int)Math.Max(0, top - 8);
                passageNeedsScroll = false;
            }
            passageScroll.Value = Settings.Clamp(passageScroll.Value, 0, max);

            var oldClip = g.Clip;
            g.SetClip(inner, CombineMode.Intersect);
            float y = inner.Y - passageScroll.Value;
            for (int i = 0; i < passageLength; i++)
            {
                float h = passageHeights[i];
                int verse = version.Verse[passageStart + i];
                if (y + h >= inner.Y && y <= inner.Bottom)
                {
                    var row = new Rectangle(inner.X, (int)y, inner.Width, (int)h);
                    bool chosen = verse >= selectFrom && verse <= selectTo && selectFrom > 0;
                    if (chosen) Fill(g, row, 5, Color.FromArgb(44, 62, 120));
                    DrawText(g, verse.ToString(), smallBold, Theme.Accent, new Rectangle(row.X + 4, row.Y + 3, numberWidth, 20), StringAlignment.Near);
                    Paragraph(g, version.Text[passageStart + i], normal, Theme.Text, new Rectangle(row.X + numberWidth, row.Y + 3, textWidth, row.Height));
                    var visible = Rectangle.Intersect(row, inner);
                    int pick = verse;
                    if (visible.Height > 0) hits.Add(new Hit { Area = visible, Click = () => { selectFrom = selectTo = pick; } });
                }
                y += h;
            }
            g.Clip = oldClip;
            scrollers.Add(new Scroller { Area = area, State = passageScroll, Max = max, Step = 60 });
            ScrollBar(g, area, passageScroll, max, Math.Max(30, inner.Height * inner.Height / Math.Max(1, (int)total)));
        }

        void ChooseBible(string code)
        {
            bibleCode = code;
            passageHeights = null;
            var version = Bible.Get(code);
            if (version == null) return;
            if (bibleQuery.Text.Trim().Length > 0) DoBibleSearch();
            else if (passageStart >= 0) OpenChapter(version, passageBook, passageChapter, selectFrom, selectTo);
        }

        void DoBibleSearch()
        {
            var version = Bible.Get(bibleCode);
            string query = bibleQuery.Text.Trim();
            if (version == null || query.Length == 0) return;
            bibleMessage = "";
            bibleResults = new List<int>();
            resultScroll.Value = 0;

            BibleReference reference;
            if (Bible.TryParse(query, out reference))
            {
                int length;
                if (version.ChapterStart(reference.Book, reference.Chapter, out length) < 0)
                {
                    bibleMessage = Bible.BookNames[reference.Book] + " has " + version.ChaptersIn(reference.Book) + " chapters.";
                    return;
                }
                OpenChapter(version, reference.Book, reference.Chapter, reference.FromVerse, reference.ToVerse);
                return;
            }

            string corrected;
            bibleResults = version.Search(query, out corrected, 60);
            if (bibleResults.Count == 0) bibleMessage = "No verse found. Try fewer or different words.";
            else if (corrected != null) bibleMessage = "(showing results for: " + corrected + ")";
            Focus();
        }

        void OpenPassage(BibleVersion version, int verseIndex)
        {
            OpenChapter(version, version.Book[verseIndex], version.Chapter[verseIndex], version.Verse[verseIndex], version.Verse[verseIndex]);
        }

        void OpenChapter(BibleVersion version, int book, int chapter, int from, int to)
        {
            int length;
            int start = version.ChapterStart(book, chapter, out length);
            if (start < 0) return;
            passageBook = book; passageChapter = chapter; passageStart = start; passageLength = length;
            int last = version.Verse[start + length - 1];
            selectFrom = from > 0 ? Math.Min(from, last) : 0;
            selectTo = from > 0 ? Math.Max(selectFrom, Math.Min(to, last)) : 0;
            passageHeights = null;
            passageNeedsScroll = true;
            passageScroll.Value = 0;
        }

        void ExtendSelection(BibleVersion version, int by)
        {
            if (selectFrom <= 0) return;
            int last = version.Verse[passageStart + passageLength - 1];
            selectTo = Settings.Clamp(selectTo + by, selectFrom, last);
        }

        /// <summary>The verse as a full screen slide, or on a panel beside the camera.</summary>
        void ShowScriptureSlide(BibleVersion version, bool beside)
        {
            if (selectFrom <= 0 || passageStart < 0) return;
            var text = new System.Text.StringBuilder();
            for (int i = 0; i < passageLength; i++)
            {
                int verse = version.Verse[passageStart + i];
                if (verse < selectFrom || verse > selectTo) continue;
                if (text.Length > 0) text.Append(' ');
                if (selectTo > selectFrom) text.Append(Rich.VerseStart).Append(verse).Append(Rich.VerseEnd);
                text.Append(version.Text[passageStart + i]);
            }
            studio.Overlays.ShowAnnouncement(SelectionTitle(version), text.ToString(), beside);
        }

        void ShowScripture(BibleVersion version)
        {
            if (selectFrom <= 0 || passageStart < 0) return;
            var text = new System.Text.StringBuilder();
            for (int i = 0; i < passageLength; i++)
            {
                int verse = version.Verse[passageStart + i];
                if (verse < selectFrom || verse > selectTo) continue;
                if (text.Length > 0) text.Append(' ');
                if (selectTo > selectFrom) text.Append(verse).Append(' ');
                text.Append(version.Text[passageStart + i]);
            }
            studio.Overlays.ShowLower(1, SelectionTitle(version), text.ToString());
            LowerSource = 7;
        }
    }
}
