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
