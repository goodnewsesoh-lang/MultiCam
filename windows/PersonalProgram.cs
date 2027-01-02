#if PERSONAL_BUILD
using System;
using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("MultiCam Personal")]
[assembly: AssemblyProduct("MultiCam Personal")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace MultiCam
{
    // The entry point for the personal-only build: Movie Dashboard + Real Cameras. No phones, no
    // EasyWorship output, no Studio mode - that all lives in the separate public MultiCam.exe
    // (see Program.cs), built from this same source folder with a different compiler /define.
    static class PersonalProgram
    {
        [STAThread]
        static int Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool first;
            using (var mutex = new Mutex(true, "MultiCamPersonal.SingleInstance", out first))
            {
                if (!first)
                {
                    MessageBox.Show("This is already open.", "MultiCam Personal");
                    return 0;
                }

                var settings = Settings.Load();
                Application.Run(new PersonalForm(settings));
            }
            return 0;
        }
    }

    public class PersonalForm : Form
    {
        readonly Settings settings;
        readonly FakeDashboard dashboard;
        readonly RealViewer realViewer;
        readonly ModeBar modeBar;
        readonly Panel content = new Panel { Dock = DockStyle.Fill };

        public PersonalForm(Settings settings)
        {
            this.settings = settings;
            Text = "MultiCam Personal";
            BackColor = Theme.Background;
            ClientSize = new Size(1180, 720);
            MinimumSize = new Size(1000, 600);
            StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }

            dashboard = new FakeDashboard { Dock = DockStyle.Fill, Visible = true };
            realViewer = new RealViewer(settings) { Dock = DockStyle.Fill, Visible = false };
            content.Controls.Add(realViewer);
            content.Controls.Add(dashboard);

            modeBar = new ModeBar(
                new ModeBarItem(AppMode.Dashboard, "Movie Dashboard"),
                new ModeBarItem(AppMode.Real, "Real Cameras")) { Dock = DockStyle.Top };
            modeBar.ModeChanged += SwitchMode;
            modeBar.SetMode(AppMode.Dashboard);

            Controls.Add(content);
            Controls.Add(modeBar);
        }

        void SwitchMode(AppMode mode)
        {
            if (mode == AppMode.Real && modeBar.Mode != AppMode.Real)
            {
                if (!PasswordGate.Unlock(this, settings)) return;
            }
            dashboard.Visible = mode == AppMode.Dashboard;
            realViewer.Visible = mode == AppMode.Real;
            modeBar.SetMode(mode);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            WindowState = FormWindowState.Maximized;
        }
    }
}
#endif
