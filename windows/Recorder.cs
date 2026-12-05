using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace MultiCam
{
    static class Mc
    {
        [DllImport("mcrec.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int mcrec_available();

        [DllImport("mcrec.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        public static extern IntPtr mcrec_open(string path, int width, int height, int fps, int bitrate, out int error);

        [DllImport("mcrec.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int mcrec_write(IntPtr handle, IntPtr bgr24, long time);

        [DllImport("mcrec.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern int mcrec_close(IntPtr handle);

        [StructLayout(LayoutKind.Sequential)]
        public struct Probe
        {
            public int Width;
            public int Height;
            public long Duration;
            public int Frames;
            public uint TopLeft;
            public uint BottomLeft;
        }

        [DllImport("mcrec.dll", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        public static extern int mcrec_probe(string path, ref Probe result);
    }

    /// <summary>Records what is on air to MP4 files, a new file every few minutes.</summary>
    public class Recorder : IDisposable
    {
        public const int Fps = 25;
        const int FrameMs = 1000 / Fps;
        const long LowSpace = 2L * 1024 * 1024 * 1024;
        const long StopSpace = 300L * 1024 * 1024;

        public static readonly string[] QualityNames = { "Small", "Good", "Better" };
        static readonly int[] Bitrates = { 1000000, 1500000, 2000000 };

        readonly Studio studio;
        readonly Settings settings;
        readonly object gate = new object();
        readonly List<string> files = new List<string>();
        readonly Stopwatch clock = new Stopwatch();
        Thread thread;
        volatile bool stopping;
        volatile bool running;
        volatile string error;
        volatile string current;
        string unavailable;
        bool checkedAvailable;

        public string Folder;
        public int PartSecondsOverride;     // used by the automatic test only

        public Recorder(Studio studio, Settings settings)
        {
            this.studio = studio;
            this.settings = settings;
            Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "MultiCam");
        }

        public bool Running { get { return running; } }
        public bool Stopping { get { return stopping && running; } }
        public string Error { get { return error; } }
        public TimeSpan Elapsed { get { return clock.Elapsed; } }

        /// <summary>Null if recording can work, otherwise the reason it cannot.</summary>
        public string Unavailable
        {
            get
            {
                if (!checkedAvailable)
                {
                    checkedAvailable = true;
                    try
                    {
                        if (Mc.mcrec_available() == 0)
                            unavailable = "This Windows has no H.264 video encoder, so recording is not available.";
                    }
                    catch (DllNotFoundException)
                    {
                        unavailable = "Recording is not available: mcrec.dll is missing. Run Install-MultiCam again.";
                    }
                    catch (BadImageFormatException)
                    {
                        unavailable = "Recording is not available: mcrec.dll is the wrong version.";
                    }
                    catch (Exception e)
                    {
                        unavailable = "Recording is not available: " + e.Message;
                    }
                }
                return unavailable;
            }
        }

        public int Bitrate(int quality)
        {
            double scale = studio.Width >= 1024 ? 1.5 : 1.0;
            return (int)(Bitrates[Settings.Clamp(quality, 0, 2)] * scale);
        }

        public double MegabytesPerHour(int quality)
        {
            return Bitrate(quality) / 8.0 * 3600 / 1e6;
        }

        public string CurrentFile { get { return current; } }

        public List<string> Files()
        {
            lock (gate) return new List<string>(files);
        }

        public long FreeSpace()
        {
            try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(Folder))).AvailableFreeSpace; }
            catch (Exception) { return -1; }
        }

        public bool Start()
        {
            if (running) return true;
            if (Unavailable != null) { error = Unavailable; return false; }
            try { Directory.CreateDirectory(Folder); }
            catch (Exception e) { error = "Cannot use the folder " + Folder + ": " + e.Message; return false; }
            long free = FreeSpace();
            if (free >= 0 && free < StopSpace * 2) { error = "Not enough free space to record."; return false; }

            error = null;
            stopping = false;
            running = true;
            clock.Restart();
            thread = new Thread(Run) { IsBackground = true, Name = "recorder" };
            thread.Start();
            return true;
        }

        public void Stop() { stopping = true; }

        /// <summary>Stops and waits until the last file is finished.</summary>
        public void StopAndWait(int milliseconds)
        {
            stopping = true;
            var t = thread;
            if (t != null) t.Join(milliseconds);
        }

        string PartPath(string session, int part)
        {
            return Path.Combine(Folder, "MultiCam " + session + " part " + part.ToString("00") + ".mp4");
        }

        IntPtr OpenPart(string session, int part, int bitrate)
        {
            string path = PartPath(session, part);
            int code;
            IntPtr handle = Mc.mcrec_open(path, studio.Width, studio.Height, Fps, bitrate, out code);
            if (handle == IntPtr.Zero)
                throw new Exception("The video file could not be started (code 0x" + code.ToString("x8") + ").");
            current = path;
            lock (gate) files.Add(path);
            return handle;
        }

        void Run()
        {
            IntPtr buffer = Marshal.AllocHGlobal(studio.Width * studio.Height * 3);
            var closers = new List<Thread>();
            IntPtr handle = IntPtr.Zero;
            try
            {
                string session = DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss");
                int bitrate = Bitrate(settings.RecordQuality);
                long partMs = PartSecondsOverride > 0 ? PartSecondsOverride * 1000L : settings.PartMinutes * 60L * 1000L;
                int part = 1;
                handle = OpenPart(session, part, bitrate);

                var timer = Stopwatch.StartNew();
                long n = 0;
                long partStart = 0;
                int failures = 0;

                while (!stopping)
                {
                    long due = n * FrameMs;
                    long now = timer.ElapsedMilliseconds;
                    if (now < due)
                    {
                        Thread.Sleep((int)Math.Min(due - now, 8));
                        continue;
                    }
                    if (now - due > 200)
                    {
                        // The laptop was too busy: jump ahead so that the video keeps the right time.
                        n = now / FrameMs;
                    }

                    if ((n - partStart) * FrameMs >= partMs)
                    {
                        // Open the next file first, so no picture is lost between the two.
                        IntPtr next = OpenPart(session, ++part, bitrate);
                        IntPtr old = handle;
                        handle = next;
                        partStart = n;
                        var closer = new Thread(() => { Mc.mcrec_close(old); }) { IsBackground = true };
                        closer.Start();
                        closers.Add(closer);
                    }

                    studio.CopyOutput(buffer);
                    int hr = Mc.mcrec_write(handle, buffer, (n - partStart) * FrameMs * 10000L);
                    if (hr != 0)
                    {
                        if (++failures > Fps) throw new Exception("Writing the video failed (code 0x" + hr.ToString("x8") + ").");
                    }
                    else failures = 0;
                    n++;

                    if (n % (Fps * 5) == 0)
                    {
                        long free = FreeSpace();
                        if (free >= 0 && free < StopSpace) throw new Exception("The disk is full. Recording stopped.");
                    }
                }
            }
            catch (Exception e)
            {
                error = e.Message;
            }
            finally
            {
                try
                {
                    if (handle != IntPtr.Zero) Mc.mcrec_close(handle);
                    foreach (var closer in closers) closer.Join(20000);
                }
                catch (Exception e) { if (error == null) error = e.Message; }
                Marshal.FreeHGlobal(buffer);
                clock.Stop();
                current = null;
                running = false;
            }
        }

        public void Dispose()
        {
            StopAndWait(20000);
        }
    }
}
