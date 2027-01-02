using System;
using System.Drawing;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

namespace MultiCam
{
    /// <summary>A small local password check used to protect switching into Real Camera mode.</summary>
    static class PasswordGate
    {
        public static string Hash(string password)
        {
            using (var sha = SHA256.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes("MultiCam|" + (password ?? "")));
                return Convert.ToBase64String(bytes);
            }
        }

        /// <summary>Returns true if the user is let through (sets a password the first time, or enters the right one after).</summary>
        public static bool Unlock(IWin32Window owner, Settings settings)
        {
            if (string.IsNullOrEmpty(settings.RealModePasswordHash))
            {
                string chosen = AskPassword(owner, "Set a password",
                    "Choose a password to protect Real Camera mode. You will need it every time you switch to it.");
                if (chosen == null) return false;
                if (chosen.Length == 0)
                {
                    MessageBox.Show(owner, "Please enter a password.", "MultiCam");
                    return false;
                }
                settings.RealModePasswordHash = Hash(chosen);
                settings.Save();
                return true;
            }

            string entered = AskPassword(owner, "Enter password", "Enter the password for Real Camera mode.");
            if (entered == null) return false;
            if (Hash(entered) == settings.RealModePasswordHash) return true;
            MessageBox.Show(owner, "Wrong password.", "MultiCam");
            return false;
        }

        static string AskPassword(IWin32Window owner, string title, string question)
        {
            using (var form = new Form())
            {
                form.Text = title;
                form.FormBorderStyle = FormBorderStyle.FixedDialog;
                form.StartPosition = FormStartPosition.CenterParent;
                form.MaximizeBox = form.MinimizeBox = false;
                form.ShowInTaskbar = false;
                form.ClientSize = new Size(380, 130);
                var label = new Label { Text = question, Left = 14, Top = 12, Width = 352, Height = 44 };
                var box = new TextBox { Left = 14, Top = 58, Width = 352, UseSystemPasswordChar = true, MaxLength = 64 };
                var ok = new Button { Text = "OK", Left = 192, Top = 92, Width = 84, DialogResult = DialogResult.OK };
                var cancel = new Button { Text = "Cancel", Left = 282, Top = 92, Width = 84, DialogResult = DialogResult.Cancel };
                form.Controls.AddRange(new Control[] { label, box, ok, cancel });
                form.AcceptButton = ok;
                form.CancelButton = cancel;
                return form.ShowDialog(owner) == DialogResult.OK ? box.Text : null;
            }
        }
    }
}
