using System;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

#if !PERSONAL_BUILD
[assembly: AssemblyTitle("MultiCam")]
[assembly: AssemblyProduct("MultiCam")]
[assembly: AssemblyVersion("1.0.0.0")]
#endif

namespace MultiCam
{
#if !PERSONAL_BUILD
    // This is the public MultiCam.exe: phones + EasyWorship only. The Movie Dashboard and Real
    // Cameras modes live in the separate, personal-only build (see PersonalProgram.cs) and are not
    // part of this entry point, so they can never end up in the public download.
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (args.Length >= 4 && args[0] == "--selftest")
                return SelfTest.Run(args[1], args[2], args[3]);

            bool first;
            using (var mutex = new Mutex(true, "MultiCam.SingleInstance", out first))
            {
                if (!first)
                {
                    MessageBox.Show("MultiCam is already open.", "MultiCam");
                    return 0;
                }

                var settings = Settings.Load();
                using (var studio = new Studio(settings.Width, settings.Height, settings))
                {
                    studio.Transition = settings.Transition;
                    studio.TransitionMs = settings.TransitionMs;
                    PhoneServer server;
                    try { server = new PhoneServer(studio); }
                    catch (Exception e)
                    {
                        MessageBox.Show("MultiCam could not open its network port.\n\n" + e.Message, "MultiCam");
                        return 1;
                    }
                    using (server)
                    using (var recorder = new Recorder(studio, settings))
                    {
                        if (studio.CameraError != null)
                            MessageBox.Show(studio.CameraError, "MultiCam", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        Application.Run(new MainForm(studio, settings, recorder));
                    }
                }
            }
            return 0;
        }
    }
#endif
}
