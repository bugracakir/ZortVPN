using System;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace NordProfiles
{
    internal static class UserCleanup
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length == 1 && args[0] == "--startup-tasks")
            {
                try { AutoStart.RemoveInstalledTasks(); return 0; }
                catch { return 1; }
            }
            using (var identity = WindowsIdentity.GetCurrent())
                if (identity.IsSystem) return 0;
            bool force = args.Length >= 1 && args[0] == "1";
            int msiUi;
            int bundleUi;
            bool interactive = Environment.UserInteractive &&
                ((args.Length >= 2 && Int32.TryParse(args[1], out msiUi) && (msiUi & 7) >= 3) ||
                 (args.Length >= 3 && Int32.TryParse(args[2], out bundleUi) && bundleUi >= 4));
            try
            {
                Credentials.Forget();
                string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NordProfiles");
                if (!Directory.Exists(data)) return 0;
                if (force || (interactive && MessageBox.Show(
                    "İndirilen NordVPN profilleri ve yerel test geçmişi de silinsin mi?",
                    "ZortVPN", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes))
                    ClearFiles(data);
                return 0;
            }
            catch (Exception ex)
            {
                if (interactive) MessageBox.Show("Yerel veriler temizlenemedi.\n\n" + ex.Message,
                    "ZortVPN", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 1;
            }
        }

        internal static void ClearFiles(string directory)
        {
            var data = new DirectoryInfo(directory);
            if (!IsOrdinary(data)) return;
            var profiles = new DirectoryInfo(Path.Combine(data.FullName, "profiles"));
            if (IsOrdinary(profiles))
            {
                var fileName = new Regex(@"^" + Profile.HostPattern + @"\.(tcp|udp)\.ovpn(\.[a-f0-9]{32}\.tmp)?$",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                foreach (var file in profiles.EnumerateFiles().Where(file => fileName.IsMatch(file.Name)))
                    file.Delete();
                if (!profiles.EnumerateFileSystemInfos().Any()) profiles.Delete();
            }
            var result = new Regex(@"^(results|countries|preferences)\.json(\.[a-f0-9]{32}\.tmp)?$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            foreach (var file in data.EnumerateFiles().Where(file => result.IsMatch(file.Name)))
                file.Delete();
            if (!data.EnumerateFileSystemInfos().Any()) data.Delete();
        }

        private static bool IsOrdinary(DirectoryInfo directory)
        {
            return directory.Exists && (directory.Attributes & FileAttributes.ReparsePoint) == 0;
        }
    }
}
