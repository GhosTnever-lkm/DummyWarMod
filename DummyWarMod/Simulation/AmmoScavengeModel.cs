using System;
using System.Collections.Generic;

namespace DummyWarMod.Simulation
{
    public enum AmmoCompatGroup
    {
        None = 0,
        Rifle545 = 1,
        Rifle556 = 2,
        Rifle762x39 = 3,
        Rifle762x51 = 4,
        Rifle762x54R = 5,
        Subsonic9x39 = 6,
        Smg9x19 = 7,
        Smg45Acp = 8,
        Pistol9x18 = 9,
        Pistol50Ae = 10,
        Shotgun12ga = 11,
        Shotgun23mm = 12,
        Magnum338 = 13,
        AntiMat50Bmg = 14,
        Belt556 = 15,
        Belt762x54R = 16,
        Belt762x51 = 17
    }

    public struct AmmoScavengeResult
    {
        public bool CanScavenge;
        public int TotalRoundsTaken;
        public int MagazinesAdded;
        public int DonorRemainingRounds;
        public int DonorSpareRemoved;
    }

    /// <summary>
    /// Pure deterministic trophy-ammo scavenging rules (IDEA-008):
    /// - Normalizes Latin/Cyrillic caliber strings & WeaponDef.Id across vanilla + 15 custom weapons.
    /// - Keeps belt-fed machine guns separate from box-fed rifles, excludes launchers/rockets,
    ///   respects shell-by-shell shotguns and caps total spare magazines to prevent infinite hoarding.
    /// </summary>
    public static class AmmoScavengeModel
    {
        public const int DefaultMaxSpareMags = 8;

        public static AmmoCompatGroup ResolveGroup(string weaponId, string caliber, int magazineSize, bool isLauncher, bool isMachineGun)
        {
            if (isLauncher) return AmmoCompatGroup.None;

            string id = (weaponId ?? "").Trim().ToLowerInvariant();
            string cal = NormalizeCaliber(caliber);

            // Explicit WeaponId overrides first (handles all 31 weapons unambiguously!)
            if (id.Contains("rpg") || id.Contains("at4") || id.Contains("launcher") || id.Contains("vog"))
                return AmmoCompatGroup.None;
            if (id == "pkm" || id == "pkp")
                return AmmoCompatGroup.Belt762x54R;
            if (id == "m249" || id == "minimi")
                return AmmoCompatGroup.Belt556;
            if (id == "m60" || id == "m240")
                return AmmoCompatGroup.Belt762x51;
            if (id == "ks23" || id == "ks23m")
                return AmmoCompatGroup.Shotgun23mm;
            if (id == "asval" || id == "vss" || cal.Contains("9x39"))
                return AmmoCompatGroup.Subsonic9x39;
            if (id == "awm" || cal.Contains("338"))
                return AmmoCompatGroup.Magnum338;
            if (id == "barrett" || id == "m82" || cal.Contains("50bmg") || cal.Contains("12.7x99"))
                return AmmoCompatGroup.AntiMat50Bmg;
            if (id == "deagle" || cal.Contains("50ae"))
                return AmmoCompatGroup.Pistol50Ae;
            if (id == "aps" || id == "pm" || id == "makarov" || cal.Contains("9x18"))
                return AmmoCompatGroup.Pistol9x18;
            if (id == "vector" || id == "m1911" || cal.Contains("45acp") || cal.StartsWith(".45") || cal.Contains("11.43"))
                return AmmoCompatGroup.Smg45Acp;

            // Caliber-based grouping (box vs belt respected for heavy machine guns >= 75 rd)
            if (cal.Contains("5.45"))
                return AmmoCompatGroup.Rifle545; // AK-74, AKS-74U, RPK-74M all share 5.45 mags!
            if (cal.Contains("5.56"))
                return (isMachineGun && magazineSize >= 75) ? AmmoCompatGroup.Belt556 : AmmoCompatGroup.Rifle556;
            if (cal.Contains("7.62x39"))
                return AmmoCompatGroup.Rifle762x39;
            if (cal.Contains("7.62x54"))
                return (isMachineGun && magazineSize >= 50) ? AmmoCompatGroup.Belt762x54R : AmmoCompatGroup.Rifle762x54R;
            if (cal.Contains("7.62x51") || cal.Contains("308"))
                return (isMachineGun && magazineSize >= 50) ? AmmoCompatGroup.Belt762x51 : AmmoCompatGroup.Rifle762x51;
            if (cal.Contains("9x19") || cal.Contains("9mm"))
                return AmmoCompatGroup.Smg9x19;
            if (cal.Contains("12ga") || cal.Contains("12/70") || cal.Contains("12kal") || cal.Contains("12gauge"))
                return AmmoCompatGroup.Shotgun12ga;
            if (cal.Contains("23x75") || cal.Contains("4ga"))
                return AmmoCompatGroup.Shotgun23mm;

            return AmmoCompatGroup.None;
        }

        public static bool AreCompatible(AmmoCompatGroup receiver, AmmoCompatGroup donor)
        {
            return receiver != AmmoCompatGroup.None && receiver == donor;
        }

        public static string NormalizeCaliber(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = raw.Trim().ToLowerInvariant();
            s = s.Replace(" ", "").Replace("\t", "").Replace("×", "x").Replace("х", "x")
                 .Replace("мм", "mm").Replace("кал.", "kal").Replace("кал", "kal")
                 .Replace("gauge", "ga").Replace("-", "");
            return s;
        }

        /// <summary>
        /// Computes exact magazine/round transfer from donor dropped gun to receiver gun.
        /// Writes taken magazines into `outAddedMags` (caller appends to receiver.Spare & removes from donor.Spare / sets donor.Rounds).
        /// </summary>
        public static AmmoScavengeResult PlanTransfer(
            AmmoCompatGroup receiverGroup,
            AmmoCompatGroup donorGroup,
            int receiverMagCap,
            int receiverCurrentSpareCount,
            bool receiverBoxMagazine,
            int donorLoadedRounds,
            IList<int> donorSpareMags,
            List<int> outAddedMags,
            int maxSpareMags = DefaultMaxSpareMags)
        {
            outAddedMags?.Clear();
            var res = new AmmoScavengeResult { DonorRemainingRounds = Math.Max(0, donorLoadedRounds) };
            if (!AreCompatible(receiverGroup, donorGroup)) return res;

            int cap = Math.Max(1, receiverMagCap);
            int maxSlots = Math.Max(1, maxSpareMags);
            int freeSlots = maxSlots - Math.Max(0, receiverCurrentSpareCount);
            if (freeSlots <= 0) return res;

            // 1. Pull non-empty spare magazines from donor first
            if (donorSpareMags != null)
            {
                for (int i = 0; i < donorSpareMags.Count && freeSlots > 0; i++)
                {
                    int rds = donorSpareMags[i];
                    if (rds <= 0) continue;
                    int clamped = Math.Min(rds, cap);
                    outAddedMags?.Add(clamped);
                    res.TotalRoundsTaken += clamped;
                    res.MagazinesAdded++;
                    res.DonorSpareRemoved++;
                    freeSlots--;
                }
            }

            // 2. Also strip the magazine / shells currently loaded in the dropped gun!
            int loaded = Math.Max(0, donorLoadedRounds);
            if (loaded > 0 && freeSlots > 0)
            {
                int taken = Math.Min(loaded, cap);
                outAddedMags?.Add(taken);
                res.TotalRoundsTaken += taken;
                res.MagazinesAdded++;
                res.DonorRemainingRounds = loaded - taken;
            }

            res.CanScavenge = res.TotalRoundsTaken > 0;
            return res;
        }
    }
}
