using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;

namespace MultiCam
{
    /// <summary>Saves still pictures (JPG) of the on-air picture or of one camera.</summary>
    public static class Snapshots
    {
        public static string DefaultFolder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "MultiCam"); }
        }

        /// <summary>Saves the picture and returns the file name. phone null means what is on air.</summary>
        public static string Save(Studio studio, Phone phone, string folder)
        {
            Bitmap picture = phone == null ? studio.CopyOutputPicture() : phone.CopyPicture();
            if (picture == null) throw new InvalidOperationException("This camera has no picture yet.");
            using (picture)
            {
                Directory.CreateDirectory(folder);
                string stamp = DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss");
                string label = phone == null ? "" : " Camera " + phone.Slot + " " + Clean(phone.Name);
                string path = Path.Combine(folder, "MultiCam " + stamp + label + ".jpg");
                for (int n = 2; File.Exists(path); n++)
                    path = Path.Combine(folder, "MultiCam " + stamp + label + " (" + n + ").jpg");
                ImageCodecInfo jpeg = null;
                foreach (var codec in ImageCodecInfo.GetImageEncoders())
                    if (codec.MimeType == "image/jpeg") jpeg = codec;
                if (jpeg == null) throw new InvalidOperationException("This Windows cannot save JPG pictures.");
                using (var parameters = new EncoderParameters(1))
                {
                    parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 92L);
                    picture.Save(path, jpeg, parameters);
                }
                return path;
            }
        }

        static string Clean(string name)
        {
            var text = new StringBuilder();
            foreach (char c in name ?? "")
                text.Append(char.IsLetterOrDigit(c) ? c : ' ');
            string result = string.Join(" ", text.ToString().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
            return result.Length > 20 ? result.Substring(0, 20) : result;
        }
    }
}
