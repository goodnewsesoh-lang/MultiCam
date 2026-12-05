using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MultiCam
{
    /// <summary>One message to one camera, and how far it got.</summary>
    public class Delivery
    {
        public int Slot;
        public string Name;
        // Sending, Delivered, Seen, Can't do it, Offline, Update the phone app, Failed
        public volatile string Status = "Sending";

        public int Rank
        {
            get
            {
                switch (Status)
                {
                    case "Sending": return 0;
                    case "Delivered": return 1;
                    case "Seen": case "Can't do it": return 2;
                    default: return 3;
                }
            }
        }
    }

    public class SentMessage
    {
        public int Id;
        public string Text;
        public DateTime Time;
        public string Target;
        public Delivery[] To;
    }

    public class MessageCenter
    {
        public const int MaxLength = 120;

        readonly Studio studio;
        readonly object gate = new object();
        readonly List<SentMessage> sent = new List<SentMessage>();
        readonly Dictionary<int, Dictionary<Phone, Delivery>> byPhone = new Dictionary<int, Dictionary<Phone, Delivery>>();
        readonly string quickFile;
        readonly string logFile;
        int nextId = 1;

        public readonly List<string> Quick = new List<string>();

        public MessageCenter(Studio studio, string folder)
        {
            this.studio = studio;
            quickFile = Path.Combine(folder, "quick-messages.txt");
            logFile = Path.Combine(folder, "messages.log");
            try
            {
                if (File.Exists(quickFile))
                    foreach (var line in File.ReadAllLines(quickFile, Encoding.UTF8))
                    {
                        if (line.Trim().Length > 0) Quick.Add(line.Trim());
                    }
                else Quick.AddRange(new[] {
                    "Zoom in", "Zoom out", "Hold steady", "Move left", "Move right",
                    "Face the pastor", "Get ready, you're next", "Switch camera", "Stand by" });
            }
            catch (Exception) { }
        }

        public void SaveQuick()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(quickFile));
                File.WriteAllLines(quickFile, Quick.ToArray(), Encoding.UTF8);
            }
            catch (Exception) { }
        }

        public List<SentMessage> Recent(int count)
        {
            lock (gate)
            {
                int from = Math.Max(0, sent.Count - count);
                var list = sent.GetRange(from, sent.Count - from);
                list.Reverse();
                return list;
            }
        }

        /// <summary>Sends to one camera, or to every connected camera when target is null.</summary>
        public SentMessage Send(Phone target, string text)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) return null;
            if (text.Length > MaxLength) text = text.Substring(0, MaxLength);

            var targets = new List<Phone>();
            if (target != null) targets.Add(target);
            else targets = studio.Phones().FindAll(p => p.Online);

            var message = new SentMessage { Text = text, Time = DateTime.Now };
            message.Target = target != null ? target.Slot + " " + target.Name : "All cameras";
            var deliveries = new List<Delivery>();
            var map = new Dictionary<Phone, Delivery>();

            lock (gate)
            {
                message.Id = nextId++;
                foreach (var phone in targets)
                {
                    var d = new Delivery { Slot = phone.Slot, Name = phone.Name };
                    var link = phone.Link;
                    if (link == null) d.Status = "Offline";
                    else if (link.Version < 2) d.Status = "Update the phone app";
                    map[phone] = d;
                    deliveries.Add(d);
                }
                message.To = deliveries.ToArray();
                byPhone[message.Id] = map;
                sent.Add(message);
                if (sent.Count > 200)
                {
                    byPhone.Remove(sent[0].Id);
                    sent.RemoveAt(0);
                }
            }

            foreach (var phone in targets)
            {
                var d = map[phone];
                var link = phone.Link;
                if (d.Status != "Sending" || link == null) continue;
                if (!link.SendMessage(message.Id, text)) d.Status = "Failed";
            }
            Log(message);
            return message;
        }

        /// <summary>The phone reports: 1 shown on screen, 2 the cameraman tapped OK, 3 the cameraman tapped Can't.</summary>
        internal void OnAck(Phone phone, int id, int status)
        {
            lock (gate)
            {
                Dictionary<Phone, Delivery> map;
                Delivery d;
                if (!byPhone.TryGetValue(id, out map) || !map.TryGetValue(phone, out d)) return;
                string next = status == 1 ? "Delivered" : status == 2 ? "Seen" : status == 3 ? "Can't do it" : null;
                if (next == null) return;
                var wanted = new Delivery { Status = next };
                if (wanted.Rank >= d.Rank) d.Status = next;
            }
        }

        void Log(SentMessage message)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(logFile));
                File.AppendAllText(logFile, message.Time.ToString("yyyy-MM-dd HH:mm:ss") + "\t" + message.Target + "\t" +
                                   message.Text + Environment.NewLine, Encoding.UTF8);
            }
            catch (Exception) { }
        }
    }
}
