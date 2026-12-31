using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace MultiCam
{
    /// <summary>Colours, styles and animation of the bars, the switching menu, and renaming cameras.</summary>
    public partial class Canvas
    {
        bool barLookOpen;
        static int[] customColors;
        int lastTransition = 1;

        /// <summary>For the automatic test: opens the look page of the bars.</summary>
        public void ShowLookForTest(int page) { ShowPageForTest(page); barLookOpen = true; }

        // ---------------------------------------------------------------- colour picking

        /// <summary>Opens the full colour picker (any colour). Calls back with the colour if one was chosen.</summary>
        void PickColor(Color start, Action<Color> chosen)
        {
            using (var dialog = new ColorDialog { FullOpen = true, AnyColor = true, Color = start, CustomColors = customColors })
            {
                if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
                customColors = dialog.CustomColors;
                chosen(Color.FromArgb(255, dialog.Color));
            }
        }

        /// <summary>A button with a square of the colour in it.</summary>
        void ColorButton(Graphics g, Flow flow, string label, Color color, Action click)
        {
            int width = (int)Math.Ceiling(g.MeasureString(label, normal).Width) + 52;
            var box = flow.Next(width);
            Fill(g, box, 8, box.Contains(mouse) ? Theme.PanelHover : Theme.Chip);
            var square = new Rectangle(box.X + 8, box.Y + 5, 24, box.Height - 10);
            Fill(g, Rectangle.Inflate(square, 1, 1), 5, Color.FromArgb(150, 160, 180));
            Fill(g, square, 5, color);
            DrawText(g, label, normal, Theme.Text, new Rectangle(box.X + 38, box.Y, box.Width - 42, box.Height), StringAlignment.Near);
            hits.Add(new Hit { Area = box, Click = click });
        }

        // ---------------------------------------------------------------- bar look page (lower third, sermon bar, scripture bar)

        void BarLookChanged() { settings.Save(); studio.Overlays.StyleChanged(); }

        void ShowBarSample()
        {
            studio.Overlays.ShowLower(lowerStyle, "SAMPLE HEADING", "This is how the words will look", settings.LowerMiddle);
            LowerSource = 5;
        }

        void DrawBarLook(Graphics g, Rectangle body)
        {
            var layers = studio.Overlays;
            int y = body.Y;
            var flow = new Flow(body.X, y, body.Width);
            Chip(g, flow, "◀  Back", false, true, () => barLookOpen = false, null);
            Chip(g, flow, layers.LowerVisible ? "Hide sample / bar" : "Show a sample", false, true,
                 () => { if (layers.LowerVisible) layers.HideLower(); else ShowBarSample(); }, null);
            y = flow.Bottom + 12;

            Section(g, body, ref y, "BAR BEHIND THE WORDS   (lower third, sermon, scripture)");
            flow = new Flow(body.X, y, body.Width);
            ColorButton(g, flow, "Bar colour", Settings.FromRgb(settings.BarColor), () => PickColor(Settings.FromRgb(settings.BarColor),
                c => { settings.BarColor = Settings.ToRgb(c); BarLookChanged(); }));
            ColorButton(g, flow, "Tag colour", Settings.FromRgb(settings.TagColor), () => PickColor(Settings.FromRgb(settings.TagColor),
                c => { settings.TagColor = Settings.ToRgb(c); BarLookChanged(); }));
            ColorButton(g, flow, "Highlight colour", Settings.FromRgb(settings.HighlightColor), () => PickColor(Settings.FromRgb(settings.HighlightColor),
                c => { settings.HighlightColor = Settings.ToRgb(c); BarLookChanged(); }));
            Chip(g, flow, "Dark (normal)", false, true, () => { settings.BarColor = 0x0C101C; settings.BarOpacity = 88; BarLookChanged(); }, null);
            y = flow.Bottom + 10;
            Slider(g, body, ref y, "BAR STRENGTH   (less = camera shows through)", settings.BarOpacity + "%", 10, 100, settings.BarOpacity,
                   v => { settings.BarOpacity = v; layers.StyleChanged(); }, () => settings.Save());

            Section(g, body, ref y, "STRIPE COLOUR");
            flow = new Flow(body.X, y, body.Width);
            for (int i = 0; i < Overlays.AccentNames.Length; i++)
            {
                int accent = i;
                Chip(g, flow, Overlays.AccentNames[i], settings.AccentIndex == i, true,
                     () => { settings.AccentIndex = accent; BarLookChanged(); layers.RefreshAnnouncement(); }, null);
            }
            ColorButton(g, flow, "Any colour", Overlays.AccentOf(settings), () => PickColor(Overlays.AccentOf(settings),
                c => { settings.AccentCustom = Settings.ToRgb(c); settings.AccentIndex = Overlays.AccentColors.Length; BarLookChanged(); layers.RefreshAnnouncement(); }));
            y = flow.Bottom + 12;

            Section(g, body, ref y, "HEADING");
            flow = new Flow(body.X, y, body.Width);
            Chip(g, flow, "Italic", settings.BarHeadItalic, true, () => { settings.BarHeadItalic = !settings.BarHeadItalic; BarLookChanged(); }, null);
            Chip(g, flow, "Underline", settings.BarHeadUnderline, true, () => { settings.BarHeadUnderline = !settings.BarHeadUnderline; BarLookChanged(); }, null);
            Chip(g, flow, "Centre", settings.BarHeadCenter, true, () => { settings.BarHeadCenter = !settings.BarHeadCenter; BarLookChanged(); }, null);
            Color headColor = settings.BarHeadColor >= 0 ? Settings.FromRgb(settings.BarHeadColor) : Overlays.AccentOf(settings);
            ColorButton(g, flow, "Heading colour", headColor, () => PickColor(headColor,
                c => { settings.BarHeadColor = Settings.ToRgb(c); BarLookChanged(); }));
            Chip(g, flow, "Same as stripe", settings.BarHeadColor < 0, true, () => { settings.BarHeadColor = -1; BarLookChanged(); }, null);
            y = flow.Bottom + 12;

            Section(g, body, ref y, "LOWER THIRD POSITION   (the scripture bar stays at the bottom left)");
            flow = new Flow(body.X, y, body.Width);
            Chip(g, flow, "Bottom left", !settings.LowerMiddle, true, () => SetMiddle(false), null);
            Chip(g, flow, "Bottom middle", settings.LowerMiddle, true, () => SetMiddle(true), null);
            y = flow.Bottom + 12;

            Section(g, body, ref y, "WHEN THE BAR COMES AND GOES");
            flow = new Flow(body.X, y, body.Width);
            string[] styles = { "Just appear", "Slide from left", "Slide up", "Fade" };
            for (int i = 0; i < styles.Length; i++)
            {
                int style = i;
                Chip(g, flow, styles[i], settings.AnimStyle == i, true, () => { settings.AnimStyle = style; settings.Save(); }, null);
            }
            y = flow.Bottom + 8;
            flow = new Flow(body.X, y, body.Width);
            int[] speeds = { 250, 450, 800, 1400 };
            string[] speedNames = { "Fast", "Normal", "Slow", "Very slow" };
            for (int i = 0; i < speeds.Length; i++)
            {
                int ms = speeds[i];
                Chip(g, flow, speedNames[i], settings.AnimMs == ms, settings.AnimStyle != 0, () => { settings.AnimMs = ms; settings.Save(); }, null);
            }
        }

        void SetMiddle(bool middle)
        {
            settings.LowerMiddle = middle;
            settings.Save();
            if (LowerSource == 5) studio.Overlays.SetLowerMiddle(middle);
        }

        // ---------------------------------------------------------------- switching between cameras

        void TransitionMenu()
        {
            var menu = new ContextMenuStrip();
            for (int i = 0; i < Studio.TransitionNames.Length; i++)
            {
                int kind = i;
                var item = new ToolStripMenuItem(Studio.TransitionNames[i]) { Checked = studio.Transition == i };
                item.Click += delegate
                {
                    studio.Transition = kind;
                    if (kind != 0) lastTransition = kind;
                    settings.Transition = kind;
                    settings.Fade = kind != 0;
                    settings.Save();
                    Invalidate();
                };
                menu.Items.Add(item);
            }
            menu.Items.Add(new ToolStripSeparator());
            int[] speeds = { 200, 400, 800, 1500, 2500 };
            string[] names = { "Very fast  (0.2 s)", "Normal  (0.4 s)", "Slow  (0.8 s)", "Very slow  (1.5 s)", "Longest  (2.5 s)" };
            for (int i = 0; i < speeds.Length; i++)
            {
                int ms = speeds[i];
                var item = new ToolStripMenuItem(names[i]) { Checked = studio.TransitionMs == ms, Enabled = studio.Transition != 0 };
                item.Click += delegate { studio.TransitionMs = ms; settings.TransitionMs = ms; settings.Save(); Invalidate(); };
                menu.Items.Add(item);
            }
            menu.Show(this, mouse);
        }

        // ---------------------------------------------------------------- camera names

        void RenameCamera(Phone phone)
        {
            var form = FindForm();
            string name = AskText(form, "Name this camera", "Name for camera " + phone.Slot + "   (leave empty to use the phone's own name)",
                                  studio.Profiles.Get(phone.Id).Nick);
            if (name == null) return;
            studio.RenameCamera(phone, name);
            Invalidate();
        }

        /// <summary>A small box asking for one line of text. Null if cancelled.</summary>
        static string AskText(IWin32Window owner, string title, string question, string initial)
        {
            using (var form = new Form())
            {
                form.Text = title;
                form.FormBorderStyle = FormBorderStyle.FixedDialog;
                form.StartPosition = FormStartPosition.CenterParent;
                form.MaximizeBox = form.MinimizeBox = false;
                form.ShowInTaskbar = false;
                form.ClientSize = new Size(420, 120);
                var label = new Label { Text = question, Left = 14, Top = 12, Width = 392, Height = 36 };
                var box = new TextBox { Left = 14, Top = 52, Width = 392, MaxLength = 24, Text = initial ?? "" };
                var ok = new Button { Text = "OK", Left = 232, Top = 84, Width = 84, DialogResult = DialogResult.OK };
                var cancel = new Button { Text = "Cancel", Left = 322, Top = 84, Width = 84, DialogResult = DialogResult.Cancel };
                form.Controls.AddRange(new Control[] { label, box, ok, cancel });
                form.AcceptButton = ok;
                form.CancelButton = cancel;
                return form.ShowDialog(owner) == DialogResult.OK ? box.Text : null;
            }
        }
    }
}
