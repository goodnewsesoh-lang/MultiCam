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
        public volatile string Name;          // what the laptop shows: the cameraman's own name for it, or else the phone's name
        public volatile string DeviceName;    // the name the phone gave itself
        internal Connection Link;          // guarded by Studio.Sync

        readonly object frameLock = new object();
        Bitmap frame;
        long frameCount;
        long fpsCount;
        readonly Stopwatch fpsClock = Stopwatch.StartNew();
        double fps;

        public Phone(string id, int slot) { Id = id; Slot = slot; }

        // what this phone's camera can do, as reported by the phone app
        public volatile bool CapsKnown;
        public volatile int CapFlags;
        public volatile int CapWhiteBalance;

        public const int CapExposureLock = 1, CapWhiteLock = 2, CapTorch = 4, CapZoom = 8, CapBrightness = 16, CapFocusLock = 32, CapSteady = 64;

        // reported by the phone every few seconds (255 = unknown)
        public volatile int Battery = 255, WifiBars = 255;
        public volatile bool Charging;
        public int StatusAt;

        public bool Can(int flag) { return !CapsKnown || (CapFlags & flag) != 0; }
        public bool CanWhiteBalance(int mode) { return mode == 0 || !CapsKnown || (CapWhiteBalance & (1 << mode)) != 0; }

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

        /// <summary>A copy of the newest picture (the half-size preview unless this camera is on air), or null.</summary>
        public Bitmap CopyPicture()
        {
            lock (frameLock)
            {
                return frame == null ? null : new Bitmap(frame);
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

        /// <summary>Fills the area with the middle of the picture, optionally zoomed in and moved. Zoom is in percent (100 = no zoom); pan is -100 to 100.</summary>
        public bool DrawCrop(Graphics g, Rectangle area, int zoom, int panX, int panY)
        {
            lock (frameLock)
            {
                if (frame == null) return false;
                double wanted = (double)area.Width / area.Height, have = (double)frame.Width / frame.Height;
                double sw, sh;
                if (have > wanted) { sh = frame.Height; sw = sh * wanted; }
                else { sw = frame.Width; sh = sw / wanted; }
                double z = Math.Max(100, Math.Min(300, zoom)) / 100.0;
                sw /= z; sh /= z;
                double room = (frame.Width - sw) / 2, roomY = (frame.Height - sh) / 2;
                double cx = frame.Width / 2.0 + Math.Max(-100, Math.Min(100, panX)) / 100.0 * room;
                double cy = frame.Height / 2.0 + Math.Max(-100, Math.Min(100, panY)) / 100.0 * roomY;
                var source = new RectangleF((float)(cx - sw / 2), (float)(cy - sh / 2), (float)sw, (float)sh);
                g.DrawImage(frame, area, source.X, source.Y, source.Width, source.Height, GraphicsUnit.Pixel);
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

        public readonly object Sync = new object();
        public readonly int Width;
        public readonly int Height;
        /// <summary>How the picture changes when another camera goes on air: 0 cut, 1 fade, 2 dip to black, 3 wipe right, 4 wipe left, 5 slide, 6 zoom.</summary>
        public volatile int Transition;
        public volatile int TransitionMs = 400;
        public static readonly string[] TransitionNames = { "Cut", "Fade", "Dip to black", "Wipe right", "Wipe left", "Slide", "Zoom" };

        /// <summary>True for any transition but Cut. Setting it to true chooses Fade if no transition was chosen yet.</summary>
        public bool Fade
        {
            get { return Transition != 0; }
            set { Transition = value ? (Transition == 0 ? 1 : Transition) : 0; }
        }
        public string CameraError { get; private set; }
        public readonly ProfileStore Profiles;
        public readonly MessageCenter Messages;

        readonly List<Phone> phones = new List<Phone>();
        Phone program;
        bool black;

        readonly object outputLock = new object();
        readonly Bitmap output;       // the camera picture only
        readonly Bitmap composed;     // camera picture plus logo and graphics: what EasyWorship, recordings and snapshots get
        public readonly Overlays Overlays;
        readonly Settings settings;
        /// <summary>Two or three cameras side by side (set up in Settings.Multi...) instead of the single camera on air.</summary>
        public volatile bool MultiOn;
        readonly Bitmap fadeFrom;
        IntPtr camera = IntPtr.Zero;
        IntPtr sendBuffer;
        volatile bool receiverConnected;
        volatile bool running = true;
        readonly Thread mixer;

        public Studio(int width, int height, Settings settings = null)
        {
            Width = width;
            Height = height;
            this.settings = settings ?? new Settings();
            Overlays = new Overlays(width, height, this.settings);
            Profiles = new ProfileStore(System.IO.Path.Combine(Settings.DataFolder, "cameras.txt"));
            Messages = new MessageCenter(this, Settings.DataFolder);
            output = new Bitmap(width, height, PixelFormat.Format24bppRgb);
            composed = new Bitmap(width, height, PixelFormat.Format24bppRgb);
            fadeFrom = new Bitmap(width, height, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(output)) g.Clear(Color.Black);
            using (var g = Graphics.FromImage(composed)) g.Clear(Color.Black);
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
                phone.DeviceName = name;
                var nick = Profiles.Get(id).Nick;
                phone.Name = string.IsNullOrWhiteSpace(nick) ? name : nick;
                phone.Link = link;
            }
            if (old != null) old.Close();
            SendModes();
            SendProfile(phone);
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

        /// <summary>Sends every saved picture setting of a phone (used when it connects).</summary>
        public void SendProfile(Phone phone)
        {
            var link = phone.Link;
            if (link == null || link.Version < 2) return;
            var p = Profiles.Get(phone.Id);
            link.SendSetting('E', p.Brightness);
            link.SendSetting('W', p.WhiteBalance);
            link.SendSetting('X', p.LockExposure ? 1 : 0);
            link.SendSetting('Y', p.LockWhite ? 1 : 0);
            link.SendSetting('F', p.LockFocus ? 1 : 0);
            if (link.Version >= 3) link.SendSetting('U', p.Locked ? 1 : 0);
        }

        void Send(Phone phone, char key, int value)
        {
            var link = phone.Link;
            if (link != null && link.Version >= 2) link.SendSetting(key, value);
        }

        /// <summary>Gives a camera a name of your own, such as Pulpit or Choir. An empty name goes back to the phone's own name.</summary>
        public void RenameCamera(Phone phone, string nick)
        {
            nick = (nick ?? "").Replace("|", " ").Trim();
            if (nick.Length > 24) nick = nick.Substring(0, 24).Trim();
            Profiles.Get(phone.Id).Nick = nick;
            Profiles.Save();
            phone.Name = nick.Length > 0 ? nick : (phone.DeviceName ?? phone.Name);
        }

        /// <summary>Stops the cameraman from changing zoom, focus, brightness and steady shot on his phone.</summary>
        public void SetLocked(Phone phone, bool locked)
        {
            Profiles.Get(phone.Id).Locked = locked;
            Profiles.Save();
            var link = phone.Link;
            if (link != null && link.Version >= 3) link.SendSetting('U', locked ? 1 : 0);
        }

        /// <summary>Asks the cameraman's phone to take a photo and keep it on the phone.</summary>
        public void TakePhotoOn(Phone phone)
        {
            var link = phone.Link;
            if (link != null && link.Version >= 3) link.SendSetting('Q', 1);
        }

        public void SetBrightness(Phone phone, int value, bool save, bool send = true)
        {
            value = Settings.Clamp(value, -100, 100);
            Profiles.Get(phone.Id).Brightness = value;
            if (send) Send(phone, 'E', value);
            if (save) Profiles.Save();
        }

        public void SetWhiteBalance(Phone phone, int mode)
        {
            Profiles.Get(phone.Id).WhiteBalance = Settings.Clamp(mode, 0, 4);
            Send(phone, 'W', mode);
            Profiles.Save();
        }

        /// <summary>key: 'X' brightness lock, 'Y' colour lock, 'F' focus lock.</summary>
        public void SetLock(Phone phone, char key, bool on)
        {
            var p = Profiles.Get(phone.Id);
            if (key == 'X') p.LockExposure = on;
            else if (key == 'Y') p.LockWhite = on;
            else if (key == 'F') p.LockFocus = on;
            else return;
            Send(phone, key, on ? 1 : 0);
            Profiles.Save();
        }

        public void ResetProfile(Phone phone)
        {
            Profiles.Get(phone.Id).Reset();
            Profiles.Save();
            SendProfile(phone);
        }

        /// <summary>0 dark church, 1 bright hall, 2 stage lights.</summary>
        public void ApplyPreset(Phone phone, int preset)
        {
            var p = Profiles.Get(phone.Id);
            p.Reset();
            if (preset == 0) p.Brightness = 40;
            else if (preset == 1) p.Brightness = -30;
            else if (preset == 2) { p.Brightness = -20; p.LockExposure = true; p.LockWhite = true; }
            Profiles.Save();
            SendProfile(phone);
        }

        public void ToggleTorch(Phone phone) { Send(phone, 'J', 0); }

        public void CommandPhone(Phone phone, char command)
        {
            var link = phone.Link;
            if (link != null) link.Send(command);
        }

        /// <summary>Copies the picture that is on air, as 24-bit rows from the top, for the recorder.</summary>
        public void CopyOutput(IntPtr destination)
        {
            lock (outputLock)
            {
                // The width is 640 or 1024, so a row is a multiple of 4 bytes and has no padding.
                var bits = composed.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                try { Native.CopyMemory(destination, bits.Scan0, (UIntPtr)(uint)(Width * Height * 3)); }
                finally { composed.UnlockBits(bits); }
            }
        }

        /// <summary>A copy of exactly what EasyWorship receives.</summary>
        public Bitmap CopyOutputPicture()
        {
            lock (outputLock) return new Bitmap(composed);
        }

        /// <summary>Draws exactly what EasyWorship receives.</summary>
        public void DrawOutput(Graphics g, Rectangle area)
        {
            lock (outputLock) g.DrawImage(composed, area);
        }

        public Color SampleOutput(int x, int y)
        {
            lock (outputLock) return composed.GetPixel(x, y);
        }

        static void DrawFaded(Graphics g, Bitmap picture, Rectangle full, float alpha)
        {
            if (alpha <= 0f) return;
            using (var attributes = new ImageAttributes())
            {
                attributes.SetColorMatrix(new ColorMatrix { Matrix33 = Math.Min(1f, alpha) });
                g.DrawImage(picture, full, 0, 0, full.Width, full.Height, GraphicsUnit.Pixel, attributes);
            }
        }

        /// <summary>Two or three cameras side by side, each cropped and zoomed as set, with the logos along the bottom.</summary>
        void DrawMulti(Graphics g, Phone[] chosen)
        {
            g.Clear(Settings.FromRgb(settings.MultiColor));
            int count = Math.Max(2, Math.Min(3, settings.MultiCount));
            float gap = Width * 0.02f, total = Width * 0.92f;
            float w = (total - gap * (count - 1)) / count;
            float x0 = Width * 0.04f, y = Height * 0.07f, h = Height * 0.70f;
            for (int i = 0; i < count; i++)
            {
                var area = new Rectangle((int)(x0 + i * (w + gap)), (int)y, (int)w, (int)h);
                g.FillRectangle(Brushes.Black, area);
                var phone = chosen[i];
                if (phone != null) phone.DrawCrop(g, area, settings.MultiZoom[i], settings.MultiPanX[i], settings.MultiPanY[i]);
            }
            Overlays.DrawBottomLogos(g, new Rectangle(0, (int)(Height * 0.80), Width, (int)(Height * 0.17)));
            string footer = settings.MultiFooter ?? "";
            if (footer.Length > 0)
                using (var font = new Font("Segoe UI", Height / 480f * 14, FontStyle.Bold, GraphicsUnit.Pixel))
                    g.DrawString(footer, font, Brushes.White, x0, Height * 0.915f);
        }

        void MixLoop()
        {
            Phone shown = null;               // null means black
            var fadeClock = new Stopwatch();
            var full = new Rectangle(0, 0, Width, Height);
            int kind = 1, duration = 400;

            while (running)
            {
                try
                {
                    Phone wanted;
                    bool blackNow;
                    lock (Sync) { blackNow = black; wanted = black ? null : program; }
                    bool multiNow = MultiOn && !blackNow;
                    var multiPhones = new Phone[3];
                    if (multiNow)
                        lock (Sync)
                            for (int i = 0; i < 3; i++)
                            {
                                int slot = settings.MultiSlot[i];
                                multiPhones[i] = slot == 0 ? null : phones.Find(p => p.Slot == slot);
                            }
                    // Keep the old picture until the new camera has one to show.
                    if (wanted != null && !wanted.HasFrame) wanted = shown;

                    lock (outputLock)
                    {
                        if (wanted != shown)
                        {
                            if (Transition != 0)
                            {
                                using (var g = Graphics.FromImage(fadeFrom)) g.DrawImageUnscaled(output, 0, 0);
                                fadeClock.Restart();
                                kind = Transition;
                                duration = Math.Max(100, TransitionMs);
                            }
                            else fadeClock.Reset();
                            shown = wanted;
                        }

                        if (multiNow) fadeClock.Reset();

                        // A removed camera has no picture: hold the last output.
                        if (shown == null || shown.HasFrame || multiNow)
                        {
                            float t = 1f;                      // how far the change has got, 0 to 1
                            if (fadeClock.IsRunning)
                            {
                                t = (float)fadeClock.ElapsedMilliseconds / duration;
                                if (t >= 1f) { fadeClock.Reset(); t = 1f; }
                            }
                            bool changing = fadeClock.IsRunning && !multiNow;
                            int shift = (int)(t * Width);

                            using (var g = Graphics.FromImage(output))
                            {
                                g.InterpolationMode = InterpolationMode.Bilinear;
                                g.PixelOffsetMode = PixelOffsetMode.Half;
                                g.Clear(Color.Black);
                                if (multiNow) DrawMulti(g, multiPhones);
                                else if (changing && kind == 5)
                                {
                                    // the new picture pushes the old one out to the left
                                    if (shown != null) shown.Draw(g, new Rectangle(Width - shift, 0, Width, Height));
                                    g.DrawImageUnscaled(fadeFrom, -shift, 0);
                                }
                                else if (changing && kind == 6)
                                {
                                    // the new picture grows in over the old one
                                    g.DrawImageUnscaled(fadeFrom, 0, 0);
                                    float scale = 0.4f + 0.6f * t;
                                    int w = (int)(Width * scale), h = (int)(Height * scale);
                                    var area = new Rectangle((Width - w) / 2, (Height - h) / 2, w, h);
                                    if (shown != null) shown.Draw(g, area);
                                    else g.FillRectangle(Brushes.Black, area);
                                }
                                else if (changing && kind == 2 && t < 0.5f)
                                {
                                    // old picture fades down to black, then the new one fades up
                                    DrawFaded(g, fadeFrom, full, 1f - 2f * t);
                                }
                                else
                                {
                                    if (shown != null) shown.Draw(g, full);
                                    if (changing)
                                    {
                                        if (kind == 1) DrawFaded(g, fadeFrom, full, 1f - t);
                                        else if (kind == 2)
                                        {
                                            using (var brush = new SolidBrush(Color.FromArgb((int)(255 * (2f - 2f * t)), 0, 0, 0)))
                                                g.FillRectangle(brush, full);
                                        }
                                        else if (kind == 3)
                                        {
                                            // new picture is uncovered from the left, the old one stays on the right
                                            var rest = new Rectangle(shift, 0, Width - shift, Height);
                                            g.DrawImage(fadeFrom, rest, rest.X, 0, rest.Width, rest.Height, GraphicsUnit.Pixel);
                                        }
                                        else if (kind == 4)
                                        {
                                            int keep = Width - shift;
                                            g.DrawImage(fadeFrom, new Rectangle(0, 0, keep, Height), 0, 0, keep, Height, GraphicsUnit.Pixel);
                                        }
                                    }
                                }
                            }
                        }

                        // camera picture + logo and graphics
                        using (var g = Graphics.FromImage(composed))
                        {
                            g.DrawImageUnscaled(output, 0, 0);
                            Overlays.Draw(g, blackNow, output);
                        }

                        if (camera != IntPtr.Zero)
                        {
                            var bits = composed.LockBits(full, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                            try { Native.CopyMemory(sendBuffer, bits.Scan0, (UIntPtr)(uint)(Width * Height * 3)); }
                            finally { composed.UnlockBits(bits); }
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
            composed.Dispose();
            fadeFrom.Dispose();
            Overlays.Dispose();
        }
    }
}
