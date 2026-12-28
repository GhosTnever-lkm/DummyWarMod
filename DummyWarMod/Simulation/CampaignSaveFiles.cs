using System;
using System.IO;
using System.Text;

namespace DummyWarMod.Simulation
{
    /// <summary>Campaign file persistence independent of the game runtime, for isolated file tests.</summary>
    public static class CampaignSaveFiles
    {
        public static SquadCampaignRoster Load(string path, out bool recoveredFromBackup,
            Action<string, Exception> onReadFailure = null)
        {
            SquadCampaignRoster roster = Read(path, onReadFailure);
            recoveredFromBackup = false;
            if (roster == null)
            {
                roster = Read(path + ".bak", onReadFailure);
                recoveredFromBackup = roster != null;
            }
            return roster ?? new SquadCampaignRoster();
        }

        private static SquadCampaignRoster Read(string path, Action<string, Exception> onReadFailure)
        {
            if (!File.Exists(path)) return null;
            try
            {
                return ReadRoster(path);
            }
            catch (Exception ex)
            {
                onReadFailure?.Invoke(path, ex);
                return null;
            }
        }

        private static SquadCampaignRoster ReadRoster(string path) =>
            SquadCampaignModel.Deserialize(File.ReadAllText(path, Encoding.UTF8));

        private static bool CanRotatePrimary(string path)
        {
            // The file may have changed since Load. Never promote bad data to .bak.
            // This assumes a single writer; an external concurrent write between validation and replacement is not locked.
            try { ReadRoster(path); return true; }
            catch (FormatException) { return false; } // I/O errors must fail the save instead.
        }

        public static bool TrySave(string path, SquadCampaignRoster roster, bool recoveredFromBackup,
            out Exception error)
        {
            error = null;
            try
            {
                string directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                string tmp = path + ".tmp";
                string json = SquadCampaignModel.Serialize(roster);
                SquadCampaignModel.Deserialize(json); // Never publish a candidate the loader would reject.
                File.WriteAllText(tmp, json, new UTF8Encoding(false));
                if (File.Exists(path))
                {
                    string backup = !recoveredFromBackup && CanRotatePrimary(path) ? path + ".bak" : null;
                    File.Replace(tmp, path, backup);
                }
                else File.Move(tmp, path);
                return true;
            }
            catch (Exception ex)
            {
                error = ex;
                return false;
            }
        }
    }
}
