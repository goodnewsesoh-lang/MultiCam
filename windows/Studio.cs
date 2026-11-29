using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;

namespace MultiCam
{
    static class Native
    {
        [DllImport("softcam.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr scCreateCamera(int width, int height, float framerate);

        [DllImport("softcam.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern void scDeleteCamera(IntPtr camera);

        [DllImport("softcam.dll", CallingConvention = CallingConvention.Cdecl)]
        public static extern void scSendFrame(IntPtr camera, IntPtr image);

        [DllImport("softcam.dll", CallingConvention = CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.I1)]
        public static extern bool scIsConnected(IntPtr camera);

        [DllImport("kernel32.dll", EntryPoint = "RtlMoveMemory")]
        public static extern void CopyMemory(IntPtr destination, IntPtr source, UIntPtr length);
    }

    /// <summary>One phone. It keeps its number even if it disconnects and comes back.</summary>
    public class Phone
    {
        public readonly string Id;
        public readonly int Slot;
        public volatile string Name;
        internal Connection Link;          // guarded by Studio.Sync

        readonly object frameLock = new object();
        Bitmap frame;
        long frameCount;
        long fpsCount;
        readonly Stopwatch fpsClock = Stopwatch.StartNew();
        double fps;

        public Phone(string id, int slot) { Id = id; Slot = slot; }

        public bool Online { get { return Link != null; } }
        public long FrameCount { get { lock (frameLock) return frameCount; } }
        public bool HasFrame { get { lock (frameLock) return frame != null; } }

        public double Fps
        {
            get
            {
                lock (frameLock)
                {
                    double t = fpsClock.Elapsed.TotalSeconds;
                    if (t >= 1.0) { fps = fpsCount / t; fpsCount = 0; fpsClock.Restart(); }
                    return fps;
                }
            }
        }

        internal void SetFrame(Bitmap next)
        {
            lock (frameLock)
            {
                if (frame != null) frame.Dispose();
                frame = next;
                frameCount++;
                fpsCount++;
            }
        }

        internal void DropFrame()
        {
            lock (frameLock)
            {
                if (frame != null) frame.Dispose();
                frame = null;
            }
        }

        /// <summary>Draws the newest picture inside the area, keeping its shape.</summary>
        public bool Draw(Graphics g, Rectangle area)
        {
            lock (frameLock)
            {
                if (frame == null) return false;
                g.DrawImage(frame, Fit(frame.Size, area));
                return true;
            }
        }

        public static Rectangle Fit(Size source, Rectangle area)
        {
            double scale = Math.Min((double)area.Width / source.Width, (double)area.Height / source.Height);
            int w = (int)Math.Round(source.Width * scale);
            int h = (int)Math.Round(source.Height * scale);
            return new Rectangle(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
        }
    }

    /// <summary>Holds the phones, knows which one is on air, and feeds the virtual camera.</summary>
    public class Studio : IDisposable
    {
        public const int MaxPhones = 16;
        const int FadeMs = 400;

        public readonly object Sync = new object();
        public readonly int Width;
        public readonly int Height;
        public volatile bool Fade;
        public string CameraError { get; private set; }

        readonly List<Phone> phones = new List<Phone>();
        Phone program;
        bool black;

        readonly object outputLock = new object();
        readonly Bitmap output;
        readonly Bitmap fadeFrom;
        IntPtr camera = IntPtr.Zero;
        IntPtr sendBuffer;
        volatile bool receiverConnected;
        volatile bool running = true;
        readonly Thread mixer;

        public Studio(int width, int height)
        {
            Width = width;
            Height = height;
            output = new Bitmap(width, height, PixelFormat.Format24bppRgb);
            fadeFrom = new Bitmap(width, height, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(output)) g.Clear(Color.Black);
            sendBuffer = Marshal.AllocHGlobal(width * height * 3);

            try
            {
                camera = Native.scCreateCamera(width, height, 25f);
                if (camera == IntPtr.Zero)
                    CameraError = "The MultiCam Camera could not start.\n\nClose MultiCamTest (or any other copy) and open MultiCam again.";
            }
            catch (DllNotFoundException)
            {
                CameraError = "softcam.dll is missing. Run Install-MultiCam again.";
            }
            catch (BadImageFormatException)
            {
                CameraError = "softcam.dll is the wrong version. Run Install-MultiCam again.";
            }

            mixer = new Thread(MixLoop) { IsBackground = true, Name = "mixer", Priority = ThreadPriority.AboveNormal };
            mixer.Start();
        }

        public bool CameraRunning { get { return camera != IntPtr.Zero; } }
        public bool ReceiverConnected { get { return receiverConnected; } }
        public Phone Program { get { lock (Sync) return program; } }
        public bool Black { get { lock (Sync) return black; } }

        public List<Phone> Phones()
        {
            lock (Sync) return new List<Phone>(phones);
        }

        public Phone BySlot(int slot)
        {
            lock (Sync) return phones.Find(p => p.Slot == slot);
        }

        /// <summary>Puts a camera on air.</summary>
        public void Select(Phone phone)
        {
            if (phone == null) return;
            lock (Sync)
            {
                if (!phones.Contains(phone)) return;
                program = phone;
                black = false;
            }
            SendModes();
        }

        public void ToggleBlack()
        {
            lock (Sync) black = !black;
        }

        /// <summary>Sends a command (flip, zoom) to the camera that is on air.</summary>
        public void CommandProgram(char command)
        {
            Connection link = null;
            lock (Sync) if (program != null) link = program.Link;
            if (link != null) link.Send(command);
        }

        internal Phone Attach(string id, string name, Connection link)
        {
            Connection old = null;
            Phone phone;
            lock (Sync)
            {
                phone = phones.Find(p => p.Id == id);
                if (phone == null)
                {
                    if (phones.Count >= MaxPhones) return null;
                    int slot = 1;
                    while (phones.Exists(p => p.Slot == slot)) slot++;
                    phone = new Phone(id, slot);
                    phones.Add(phone);
                    phones.Sort((a, b) => a.Slot.CompareTo(b.Slot));
                }
                old = phone.Link;
                phone.Name = name;
                phone.Link = link;
            }
            if (old != null) old.Close();
            SendModes();
            return phone;
        }

        internal void Detach(Phone phone, Connection link)
        {
            lock (Sync) if (phone.Link == link) phone.Link = null;
        }

        public void Remove(Phone phone)
        {
            lock (Sync)
            {
                if (phone.Online) return;
                phones.Remove(phone);
                if (program == phone) { program = null; }
            }
            phone.DropFrame();
        }

        /// <summary>The camera on air sends full quality; the others send small previews.</summary>
        void SendModes()
        {
            var work = new List<KeyValuePair<Connection, char>>();
            lock (Sync)
                foreach (var p in phones)
                    if (p.Link != null)
                        work.Add(new KeyValuePair<Connection, char>(p.Link, p == program ? 'L' : 'P'));
            foreach (var item in work) item.Key.Send(item.Value);
        }

        /// <summary>Draws exactly what EasyWorship receives.</summary>
        public void DrawOutput(Graphics g, Rectangle area)
        {
            lock (outputLock) g.DrawImage(output, area);
        }

        public Color SampleOutput(int x, int y)
        {
            lock (outputLock) return output.GetPixel(x, y);
        }

        void MixLoop()
        {
            Phone shown = null;               // null means black
            var fadeClock = new Stopwatch();
            var full = new Rectangle(0, 0, Width, Height);

            while (running)
            {
                try
                {
                    Phone wanted;
                    lock (Sync) wanted = black ? null : program;
                    // Keep the old picture until the new camera has one to show.
                    if (wanted != null && !wanted.HasFrame) wanted = shown;

                    lock (outputLock)
                    {
                        if (wanted != shown)
                        {
                            if (Fade)
                            {
                                using (var g = Graphics.FromImage(fadeFrom)) g.DrawImageUnscaled(output, 0, 0);
                                fadeClock.Restart();
                            }
                            else fadeClock.Reset();
                            shown = wanted;
                        }

                        // A removed camera has no picture: hold the last output.
                        if (shown == null || shown.HasFrame)
                        {
                            using (var g = Graphics.FromImage(output))
                            {
                                g.InterpolationMode = InterpolationMode.Bilinear;
                                g.PixelOffsetMode = PixelOffsetMode.Half;
                                g.Clear(Color.Black);
                                if (shown != null) shown.Draw(g, full);

                                if (fadeClock.IsRunning)
                                {
                                    float alpha = 1f - (float)fadeClock.ElapsedMilliseconds / FadeMs;
                                    if (alpha <= 0f) fadeClock.Reset();
                                    else
                                        using (var attributes = new ImageAttributes())
                                        {
                                            attributes.SetColorMatrix(new ColorMatrix { Matrix33 = alpha });
                                            g.DrawImage(fadeFrom, full, 0, 0, Width, Height, GraphicsUnit.Pixel, attributes);
                                        }
                                }
                            }
                        }

                        if (camera != IntPtr.Zero)
                        {
                            var bits = output.LockBits(full, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                            try { Native.CopyMemory(sendBuffer, bits.Scan0, (UIntPtr)(uint)(Width * Height * 3)); }
                            finally { output.UnlockBits(bits); }
                        }
                    }

                    if (camera != IntPtr.Zero)
                    {
                        Native.scSendFrame(camera, sendBuffer);   // also keeps the 25 fps timing
                        receiverConnected = Native.scIsConnected(camera);
                        Thread.Sleep(1);
                    }
                    else Thread.Sleep(40);
                }
                catch (Exception e)
                {
                    Debug.WriteLine(e);
                    Thread.Sleep(100);
                }
            }
        }

        public void Dispose()
        {
            running = false;
            if (!mixer.Join(2000)) return;   // the process is closing anyway
            if (camera != IntPtr.Zero) Native.scDeleteCamera(camera);
            camera = IntPtr.Zero;
            Marshal.FreeHGlobal(sendBuffer);
            output.Dispose();
            fadeFrom.Dispose();
        }
    }
}
