using System;
using System.Collections.Generic;

namespace DummyWarMod.Simulation
{
    [Serializable]
    public sealed class SquadMemberRecord
    {
        public string Callsign = "Боец";
        public string Role = "Штурмовик";
        public string PreferredWeaponId = "ak74m";
        public int MissionsSurvived;
        public int Kills;
        public int WoundsSurvived;
        public bool Alive = true;

        public string GetRankRu()
        {
            int score = MissionsSurvived * 3 + Kills;
            if (score >= 30) return "Капитан";
            if (score >= 20) return "Лейтенант";
            if (score >= 12) return "Старшина";
            if (score >= 6) return "Сержант";
            if (score >= 2) return "Ефрейтор";
            return "Рядовой";
        }
    }

    [Serializable]
    public sealed class SquadCampaignRoster
    {
        public int CompletedMissions;
        public int TotalLosses;
        public List<SquadMemberRecord> Members = new List<SquadMemberRecord>();
    }

    /// <summary>
    /// Pure simulation model for Persistent Squad Campaign mode:
    /// veterans carry callsigns, ranks, battle scars, and preferred weapons between missions.
    /// </summary>
    public static class SquadCampaignModel
    {
        private static readonly string[] Callsigns =
        {
            "Гром", "Сокол", "Барс", "Кедр", "Ветер", "Гранит",
            "Волк", "Шторм", "Тайга", "Алмаз", "Скат", "Буран"
        };

        private static readonly string[] Roles =
        {
            "Командир", "Штурмовик", "Пулемётчик", "Снайпер", "Медик", "Разведчик"
        };

        private static readonly string[] DefaultWeapons =
        {
            "ak74m", "asval", "rpk74", "vss", "aks74u", "scarh"
        };

        public static SquadCampaignRoster CreateDefaultRoster()
        {
            var r = new SquadCampaignRoster();
            for (int i = 0; i < 6; i++)
            {
                r.Members.Add(new SquadMemberRecord
                {
                    Callsign = Callsigns[i],
                    Role = Roles[i],
                    PreferredWeaponId = DefaultWeapons[i],
                    Alive = true
                });
            }
            return r;
        }

        public static void RecordMissionOutcome(SquadCampaignRoster roster, bool victory, int survivedCount, int totalKills)
        {
            if (roster == null || roster.Members == null || roster.Members.Count == 0) return;
            if (victory) roster.CompletedMissions++;

            int aliveIndices = 0;
            for (int i = 0; i < roster.Members.Count; i++)
            {
                if (roster.Members[i].Alive) aliveIndices++;
            }

            int losses = Math.Max(0, aliveIndices - Math.Max(0, survivedCount));
            int killsPerSurvivor = survivedCount > 0 ? Math.Max(0, totalKills / survivedCount) : 0;

            for (int i = roster.Members.Count - 1; i >= 0 && losses > 0; i--)
            {
                if (roster.Members[i].Alive)
                {
                    roster.Members[i].Alive = false;
                    roster.TotalLosses++;
                    losses--;
                }
            }

            for (int i = 0; i < roster.Members.Count; i++)
            {
                if (roster.Members[i].Alive)
                {
                    roster.Members[i].MissionsSurvived++;
                    roster.Members[i].Kills += killsPerSurvivor;
                }
            }
        }

        public static int RecruitReplacements(SquadCampaignRoster roster, int seed)
        {
            if (roster == null || roster.Members == null) return 0;
            int recruited = 0;
            for (int i = 0; i < roster.Members.Count; i++)
            {
                if (!roster.Members[i].Alive)
                {
                    int nameIdx = Math.Abs((seed + i * 7 + roster.TotalLosses * 3)) % Callsigns.Length;
                    roster.Members[i] = new SquadMemberRecord
                    {
                        Callsign = Callsigns[nameIdx] + "-" + (roster.TotalLosses + i + 1),
                        Role = Roles[i % Roles.Length],
                        PreferredWeaponId = DefaultWeapons[i % DefaultWeapons.Length],
                        Alive = true
                    };
                    recruited++;
                }
            }
            return recruited;
        }
    }
}
