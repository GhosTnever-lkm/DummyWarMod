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
        public int ExperienceXp;
        public int VeteranLevel = 1;
        public float Morale01 = 0.78f;
        public float Fatigue01;
        public string Specialization = "Универсал";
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

        public static string Serialize(SquadCampaignRoster roster)
        {
            var members = new List<object>();
            foreach (SquadMemberRecord m in roster.Members)
            {
                if (m == null) continue;
                members.Add(new Dictionary<string, object>
                {
                    ["Callsign"] = m.Callsign,
                    ["Role"] = m.Role,
                    ["PreferredWeaponId"] = m.PreferredWeaponId,
                    ["MissionsSurvived"] = m.MissionsSurvived,
                    ["Kills"] = m.Kills,
                    ["WoundsSurvived"] = m.WoundsSurvived,
                    ["ExperienceXp"] = m.ExperienceXp,
                    ["VeteranLevel"] = m.VeteranLevel,
                    ["Morale01"] = m.Morale01,
                    ["Fatigue01"] = m.Fatigue01,
                    ["Specialization"] = m.Specialization,
                    ["Alive"] = m.Alive
                });
            }
            return SaveJson.Write(new Dictionary<string, object>
            {
                ["CompletedMissions"] = roster.CompletedMissions,
                ["TotalLosses"] = roster.TotalLosses,
                ["Members"] = members
            });
        }

        public static SquadCampaignRoster Deserialize(string json)
        {
            var root = SaveJson.Read(json) as Dictionary<string, object>;
            var roster = new SquadCampaignRoster
            {
                CompletedMissions = SaveJson.GetInt(root, "CompletedMissions", 0),
                TotalLosses = SaveJson.GetInt(root, "TotalLosses", 0)
            };
            List<object> members = SaveJson.GetList(root, "Members");
            if (members == null) return roster;
            foreach (object item in members)
            {
                if (!(item is Dictionary<string, object> m)) continue;
                var d = new SquadMemberRecord();
                roster.Members.Add(new SquadMemberRecord
                {
                    Callsign = SaveJson.GetString(m, "Callsign", d.Callsign),
                    Role = SaveJson.GetString(m, "Role", d.Role),
                    PreferredWeaponId = SaveJson.GetString(m, "PreferredWeaponId", d.PreferredWeaponId),
                    MissionsSurvived = SaveJson.GetInt(m, "MissionsSurvived", 0),
                    Kills = SaveJson.GetInt(m, "Kills", 0),
                    WoundsSurvived = SaveJson.GetInt(m, "WoundsSurvived", 0),
                    ExperienceXp = SaveJson.GetInt(m, "ExperienceXp", 0),
                    VeteranLevel = SaveJson.GetInt(m, "VeteranLevel", d.VeteranLevel),
                    Morale01 = SaveJson.GetFloat(m, "Morale01", d.Morale01),
                    Fatigue01 = SaveJson.GetFloat(m, "Fatigue01", 0f),
                    Specialization = SaveJson.GetString(m, "Specialization", d.Specialization),
                    Alive = SaveJson.GetBool(m, "Alive", true)
                });
            }
            return roster;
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
                    UpdateMemberStateAfterMission(roster.Members[i], victory, killsPerSurvivor, false, false);
                }
            }
        }

        public static void RecordMissionOutcomeDetailed(
            SquadCampaignRoster roster,
            bool victory,
            int survivedCount,
            int totalKills,
            int woundedCount,
            bool secondaryCompleted)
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
            int woundsLeft = Math.Max(0, woundedCount);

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
                    bool wounded = woundsLeft > 0;
                    if (wounded) woundsLeft--;
                    UpdateMemberStateAfterMission(roster.Members[i], victory, killsPerSurvivor, wounded, secondaryCompleted);
                }
            }
        }

        public static int ComputeVeteranXpGain(bool victory, int kills, bool woundedSurvived, bool secondaryCompleted)
        {
            int xp = victory ? 55 : 22;
            xp += Math.Max(0, kills) * 14;
            if (woundedSurvived) xp += 18;
            if (secondaryCompleted) xp += 30;
            return Math.Max(0, xp);
        }

        public static int ComputeVeteranLevel(int xp)
        {
            int safeXp = Math.Max(0, xp);
            if (safeXp >= 600) return 6;
            if (safeXp >= 420) return 5;
            if (safeXp >= 270) return 4;
            if (safeXp >= 150) return 3;
            if (safeXp >= 65) return 2;
            return 1;
        }

        public static string ResolveSpecialization(string role)
        {
            if (string.IsNullOrEmpty(role)) return "Универсал";
            if (role.IndexOf("Снайпер", StringComparison.OrdinalIgnoreCase) >= 0) return "Меткий стрелок";
            if (role.IndexOf("Медик", StringComparison.OrdinalIgnoreCase) >= 0) return "Полевая медицина";
            if (role.IndexOf("Пулемёт", StringComparison.OrdinalIgnoreCase) >= 0) return "Подавление";
            if (role.IndexOf("Развед", StringComparison.OrdinalIgnoreCase) >= 0) return "Разведка";
            if (role.IndexOf("Командир", StringComparison.OrdinalIgnoreCase) >= 0) return "Тактика";
            return "Штурм CQB";
        }

        public static void UpdateMemberStateAfterMission(
            SquadMemberRecord member,
            bool victory,
            int killsEarned,
            bool woundedSurvived,
            bool secondaryCompleted)
        {
            if (member == null || !member.Alive) return;

            member.MissionsSurvived++;
            member.Kills += Math.Max(0, killsEarned);
            if (woundedSurvived) member.WoundsSurvived++;

            member.ExperienceXp += ComputeVeteranXpGain(victory, killsEarned, woundedSurvived, secondaryCompleted);
            member.VeteranLevel = ComputeVeteranLevel(member.ExperienceXp);
            if (string.IsNullOrEmpty(member.Specialization) || member.Specialization == "Универсал")
            {
                member.Specialization = ResolveSpecialization(member.Role);
            }

            float m = (float.IsNaN(member.Morale01) || float.IsInfinity(member.Morale01)) ? 0.72f : member.Morale01;
            float f = (float.IsNaN(member.Fatigue01) || float.IsInfinity(member.Fatigue01)) ? 0f : member.Fatigue01;

            m += victory ? 0.08f : -0.10f;
            if (secondaryCompleted) m += 0.05f;
            if (woundedSurvived) m -= 0.06f;

            f += woundedSurvived ? 0.24f : 0.14f;
            if (!victory) f += 0.05f;

            member.Morale01 = SimMath.Clamp(m, 0.20f, 1.0f);
            member.Fatigue01 = SimMath.Clamp01(f);
        }

        public static void ApplyRestRecovery(SquadCampaignRoster roster, float restHours)
        {
            if (roster == null || roster.Members == null) return;
            float safeHours = (float.IsNaN(restHours) || float.IsInfinity(restHours) || restHours <= 0f)
                ? 0f : SimMath.Clamp(restHours, 0f, 72f);
            if (safeHours <= 0f) return;

            float fatigueDrop = safeHours * 0.045f;
            float moralePull = SimMath.Clamp01(safeHours * 0.025f);
            for (int i = 0; i < roster.Members.Count; i++)
            {
                var mem = roster.Members[i];
                if (mem == null || !mem.Alive) continue;
                float f = (float.IsNaN(mem.Fatigue01) || float.IsInfinity(mem.Fatigue01)) ? 0f : mem.Fatigue01;
                float m = (float.IsNaN(mem.Morale01) || float.IsInfinity(mem.Morale01)) ? 0.72f : mem.Morale01;
                mem.Fatigue01 = SimMath.Clamp01(f - fatigueDrop);
                mem.Morale01 = SimMath.Clamp(SimMath.Lerp(m, 0.78f, moralePull), 0.20f, 1.0f);
            }
        }

        public static float GetEffectiveCombatReadiness01(SquadMemberRecord member)
        {
            if (member == null || !member.Alive) return 0f;
            float m = (float.IsNaN(member.Morale01) || float.IsInfinity(member.Morale01)) ? 0.75f : SimMath.Clamp01(member.Morale01);
            float f = (float.IsNaN(member.Fatigue01) || float.IsInfinity(member.Fatigue01)) ? 0f : SimMath.Clamp01(member.Fatigue01);
            int lvl = Math.Max(1, member.VeteranLevel);

            float vetBonus = (lvl - 1) * 0.04f;
            float moraleFactor = SimMath.Lerp(0.82f, 1.08f, m);
            float fatiguePenalty = f * 0.22f;
            return SimMath.Clamp(moraleFactor + vetBonus - fatiguePenalty, 0.55f, 1.25f);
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
