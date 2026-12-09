using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace NordProfiles
{
    internal static class ProfileExport
    {
        internal static void WriteForIos(string path, Profile profile, string user, string password)
        {
            if (Path.GetFullPath(path).Equals(Path.GetFullPath(profile.Path), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("iOS profilini farklı bir dosyaya kaydedin.");
            if (!ValidInlineCredential(user) || !ValidInlineCredential(password))
                throw new InvalidDataException("Servis bilgileri iOS profiline yazılabilecek biçimde değil.");

            string content;
            using (var input = File.OpenRead(profile.Path)) content = ProfileStore.Read(input);
            string validated = ProfileStore.Validate(profile, content);
            var output = new StringBuilder();
            using (var reader = new StringReader(validated))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (line == "ping-timer-rem") continue;
                    if (line == "auth-user-pass")
                        output.Append("<auth-user-pass>\n").Append(user).Append('\n')
                            .Append(password).Append("\n</auth-user-pass>\n");
                    else output.Append(line).Append('\n');
                }
            }
            ProfileStore.WriteAtomic(path, output.ToString());
        }

        private static bool ValidInlineCredential(string value)
        {
            return !String.IsNullOrWhiteSpace(value) && value == value.Trim() && !value.Any(Char.IsControl) &&
                value != "</auth-user-pass>";
        }

        internal static void Write(string path, IEnumerable<Profile> profiles, ProfileStore store)
        {
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            var evidence = new List<Evidence>();
            try
            {
                using (var archive = ZipFile.Open(temporary, ZipArchiveMode.Create))
                using (var sha = SHA256.Create())
                {
                    foreach (var profile in profiles.OrderBy(p => p.Name, StringComparer.Ordinal))
                    {
                        var result = store.GetResult(profile);
                        if (result == null || !Result.IsSuccess(result.Status)) continue;
                        string content;
                        using (var input = File.OpenRead(profile.Path)) content = ProfileStore.Read(input);
                        byte[] bytes = new UTF8Encoding(false).GetBytes(ProfileStore.Validate(profile, content));
                        using (var entry = archive.CreateEntry(profile.Name).Open()) entry.Write(bytes, 0, bytes.Length);
                        evidence.Add(new Evidence { Name = profile.Name, Status = result.Status,
                            VerifiedUtc = result.At.ToUniversalTime().ToString("o"),
                            Sha256 = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "") });
                    }
                    using (var writer = new StreamWriter(archive.CreateEntry("verified-profiles.json").Open(), new UTF8Encoding(false)))
                        writer.Write(new JavaScriptSerializer().Serialize(evidence));
                }
                if (evidence.Count == 0) throw new InvalidDataException("Dışa aktarılacak başarılı profil yok.");
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        public sealed class Evidence
        {
            public string Name { get; set; }
            public string Status { get; set; }
            public string VerifiedUtc { get; set; }
            public string Sha256 { get; set; }
        }
    }

    internal sealed partial class MainWindow
    {
        private void ExportSelectedForIos()
        {
            var profile = Selected(localGrid);
            if (profile == null || operation != null) return;

            using (var confirmation = new ConfirmDialog("iOS için dışa aktar",
                "Servis kullanıcı adı ve parolası .ovpn dosyasına açık metin olarak yazılır. Dosyayı yalnızca kendi cihazına aktar.",
                "Devam et", 190))
            {
                if (confirmation.ShowDialog(this) != DialogResult.OK) return;
            }

            try
            {
                var auth = Credentials.Load();
                if (auth == null && PromptCredentials()) auth = Credentials.Load();
                if (auth == null) return;

                using (var dialog = new SaveFileDialog { Filter = "OpenVPN profili (*.ovpn)|*.ovpn",
                    FileName = Path.GetFileNameWithoutExtension(profile.Name) + "-ios.ovpn",
                    DefaultExt = "ovpn", AddExtension = true, RestoreDirectory = true })
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    if (store.IsProfileDirectory(Path.GetDirectoryName(dialog.FileName)))
                        throw new InvalidDataException("iOS profilini ZortVPN profil klasörlerinin dışına kaydedin.");
                    ProfileExport.WriteForIos(dialog.FileName, profile, auth.User, auth.Password);
                    status.Text = "iOS profili kaydedildi. Dosyayı OpenVPN Connect’e aktarabilirsin.";
                }
            }
            catch (Exception ex) { status.Text = ex.Message; }
        }

        private void ExportVerifiedProfiles(List<Profile> profiles)
        {
            using (var dialog = new SaveFileDialog { Filter = "ZIP arşivi (*.zip)|*.zip",
                FileName = "ZortVPN-dogrulanmis-profiller.zip", AddExtension = true })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                ProfileExport.Write(dialog.FileName, profiles, store);
                status.Text = profiles.Count + " başarılı profil ZIP’e kaydedildi.";
            }
        }
    }
}
