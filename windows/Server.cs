using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace MultiCam
{
    /// <summary>
    /// Phone to laptop: "MCAM", version 1, id, name (each: 1 length byte + UTF-8), then messages:
    ///   'F' rotation(1 byte, quarter turns) length(4 bytes, big endian) JPEG
    ///   'H' still here
    ///   'K' message id(4) status(1: 1 shown, 2 OK, 3 can't)         (version 2)
    ///   'I' what the camera can do: flags(1) white balance modes(1) 0 0   (version 2)
    /// Laptop to phone, one byte each: 'A' frame received, 'L' on air, 'P' preview,
    ///   'S' flip camera, '+' zoom in, '-' zoom out, 'B' still here
    /// and, for version 2 phones:
    ///   'T' message id(4) length(2) UTF-8 text
    ///   'C' setting key(1) value(2, signed): E brightness, W white balance, X/Y/F locks, J light
    /// </summary>
    class Connection
    {
        readonly TcpClient client;
        readonly object writeLock = new object();
        public NetworkStream Stream { get; private set; }
        public volatile int Version = 1;

        public Connection(TcpClient client)
        {
            this.client = client;
            client.NoDelay = true;
            client.ReceiveTimeout = 8000;
            client.SendTimeout = 2000;
            Stream = client.GetStream();
        }

        public void Send(char command)
        {
            try { lock (writeLock) Stream.WriteByte((byte)command); }
            catch (Exception) { Close(); }
        }

        bool WriteAll(byte[] data)
        {
            try { lock (writeLock) Stream.Write(data, 0, data.Length); return true; }
            catch (Exception) { Close(); return false; }
        }

        public bool SendMessage(int id, string text)
        {
            if (Version < 2) return false;
            var bytes = Encoding.UTF8.GetBytes(text);
            if (bytes.Length > 500) return false;
            var data = new byte[7 + bytes.Length];
            data[0] = (byte)'T';
            data[1] = (byte)(id >> 24); data[2] = (byte)(id >> 16); data[3] = (byte)(id >> 8); data[4] = (byte)id;
            data[5] = (byte)(bytes.Length >> 8); data[6] = (byte)bytes.Length;
            Buffer.BlockCopy(bytes, 0, data, 7, bytes.Length);
            return WriteAll(data);
        }

        public bool SendSetting(char key, int value)
        {
            if (Version < 2) return false;
            return WriteAll(new[] { (byte)'C', (byte)key, (byte)(value >> 8), (byte)value });
        }

        public void Close()
        {
            try { client.Close(); } catch (Exception) { }
        }
    }

    public class PhoneServer : IDisposable
    {
        public const int StreamPort = 47800;
        public const int DiscoveryPort = 47801;
        const int MaxFrameBytes = 3 * 1024 * 1024;

        readonly Studio studio;
        readonly TcpListener listener;
        readonly List<Connection> open = new List<Connection>();
        readonly Timer keepAlive;
        volatile bool running = true;

        public PhoneServer(Studio studio)
        {
            this.studio = studio;
            listener = new TcpListener(IPAddress.Any, StreamPort);
            listener.Start();
            new Thread(AcceptLoop) { IsBackground = true, Name = "accept" }.Start();
            new Thread(BeaconLoop) { IsBackground = true, Name = "beacon" }.Start();
            keepAlive = new Timer(delegate
            {
                Connection[] all;
                lock (open) all = open.ToArray();
                foreach (var c in all) c.Send('B');
            }, null, 2000, 2000);
        }

        void AcceptLoop()
        {
            while (running)
            {
                try
                {
                    var client = listener.AcceptTcpClient();
                    var link = new Connection(client);
                    lock (open)
                    {
                        if (open.Count >= Studio.MaxPhones * 2) { link.Close(); continue; }
                        open.Add(link);
                    }
                    new Thread(() => Serve(link)) { IsBackground = true, Name = "phone" }.Start();
                }
                catch (Exception)
                {
                    if (running) Thread.Sleep(200);
                }
            }
        }

        void Serve(Connection link)
        {
            Phone phone = null;
            try
            {
                var s = link.Stream;
                var magic = Read(s, 5);
                if (Encoding.ASCII.GetString(magic, 0, 4) != "MCAM" || (magic[4] < 1 || magic[4] > 3)) return;
                link.Version = magic[4];
                string id = ReadText(s);
                string name = ReadText(s);
                if (id.Length == 0) return;
                phone = studio.Attach(id, name.Length == 0 ? "Phone" : name, link);
                if (phone == null) return;

                while (running)
                {
                    int type = s.ReadByte();
                    if (type == 'H') continue;
                    if (type == 'K')
                    {
                        var ack = Read(s, 5);
                        studio.Messages.OnAck(phone, (ack[0] << 24) | (ack[1] << 16) | (ack[2] << 8) | ack[3], ack[4]);
                        continue;
                    }
                    if (type == 'D')
                    {
                        var d = Read(s, 3);
                        phone.Battery = d[0];
                        phone.Charging = d[1] != 0;
                        phone.WifiBars = d[2];
                        phone.StatusAt = Environment.TickCount;
                        continue;
                    }
                    if (type == 'I')
                    {
                        var caps = Read(s, 4);
                        phone.CapFlags = caps[0];
                        phone.CapWhiteBalance = caps[1];
                        phone.CapsKnown = true;
                        continue;
                    }
                    if (type != 'F') return;
                    var head = Read(s, 5);
                    int length = (head[1] << 24) | (head[2] << 16) | (head[3] << 8) | head[4];
                    if (length <= 0 || length > MaxFrameBytes) return;
                    var picture = Decode(Read(s, length), head[0] & 3);
                    // An older connection from the same phone must not overwrite the new one.
                    if (phone.Link != link) { picture.Dispose(); return; }
                    phone.SetFrame(picture);
                    link.Send('A');
                }
            }
            catch (Exception) { /* the phone left or sent bad data: it will reconnect */ }
            finally
            {
                if (phone != null) studio.Detach(phone, link);
                link.Close();
                lock (open) open.Remove(link);
            }
        }

        static Bitmap Decode(byte[] jpeg, int quarterTurns)
        {
            using (var memory = new MemoryStream(jpeg))
            using (var image = new Bitmap(memory))
            {
                if (image.Width > 4096 || image.Height > 4096) throw new InvalidDataException("picture too large");
                if (quarterTurns == 1) image.RotateFlip(RotateFlipType.Rotate90FlipNone);
                if (quarterTurns == 2) image.RotateFlip(RotateFlipType.Rotate180FlipNone);
                if (quarterTurns == 3) image.RotateFlip(RotateFlipType.Rotate270FlipNone);
                var copy = new Bitmap(image.Width, image.Height, PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(copy))
                    g.DrawImage(image, new Rectangle(0, 0, copy.Width, copy.Height));
                return copy;
            }
        }

        static byte[] Read(Stream s, int count)
        {
            var data = new byte[count];
            int done = 0;
            while (done < count)
            {
                int n = s.Read(data, done, count - done);
                if (n <= 0) throw new EndOfStreamException();
                done += n;
            }
            return data;
        }

        static string ReadText(Stream s)
        {
            int length = s.ReadByte();
            if (length < 0) throw new EndOfStreamException();
            return Encoding.UTF8.GetString(Read(s, length));
        }

        /// <summary>Announces the laptop every second so phones can find it by themselves.</summary>
        void BeaconLoop()
        {
            var message = Encoding.UTF8.GetBytes("MCAM1|" + StreamPort + "|" + Environment.MachineName);
            while (running)
            {
                foreach (var a in LocalAddresses())
                {
                    try
                    {
                        using (var udp = new UdpClient(new IPEndPoint(a.Address, 0)))
                        {
                            udp.EnableBroadcast = true;
                            udp.Send(message, message.Length, new IPEndPoint(IPAddress.Broadcast, DiscoveryPort));
                            if (a.Broadcast != null)
                                udp.Send(message, message.Length, new IPEndPoint(a.Broadcast, DiscoveryPort));
                        }
                    }
                    catch (Exception) { /* this network does not allow it; try the next */ }
                }
                Thread.Sleep(1000);
            }
        }

        public class LocalAddress
        {
            public IPAddress Address;
            public IPAddress Broadcast;
            public int Rank;
        }

        /// <summary>This laptop's network addresses, the most likely one first.</summary>
        public static List<LocalAddress> LocalAddresses()
        {
            var found = new List<LocalAddress>();
            try
            {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up ||
                        nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    var properties = nic.GetIPProperties();
                    foreach (var u in properties.UnicastAddresses)
                    {
                        if (u.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        var ip = u.Address.GetAddressBytes();
                        if (ip[0] == 169 && ip[1] == 254) continue;
                        IPAddress broadcast = null;
                        if (u.IPv4Mask != null)
                        {
                            var mask = u.IPv4Mask.GetAddressBytes();
                            var b = new byte[4];
                            for (int i = 0; i < 4; i++) b[i] = (byte)(ip[i] | ~mask[i]);
                            broadcast = new IPAddress(b);
                        }
                        int rank = nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? 0 : 2;
                        if (properties.GatewayAddresses.Count == 0) rank++;
                        found.Add(new LocalAddress { Address = u.Address, Broadcast = broadcast, Rank = rank });
                    }
                }
            }
            catch (Exception) { }
            found.Sort((x, y) => x.Rank.CompareTo(y.Rank));
            return found;
        }

        /// <summary>Used by the self test to imitate a dropped Wi-Fi link.</summary>
        internal void Drop(Phone phone)
        {
            var link = phone.Link;
            if (link != null) link.Close();
        }

        public void Dispose()
        {
            running = false;
            keepAlive.Dispose();
            listener.Stop();
            Connection[] all;
            lock (open) all = open.ToArray();
            foreach (var c in all) c.Close();
        }
    }
}
