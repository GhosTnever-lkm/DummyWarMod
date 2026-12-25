using System;
using System.Collections.Generic;

namespace DummyWarMod.Simulation
{
    public sealed class SquadMemberRecord
    {
        /// <summary>Stable number: his character is generated from it, so he stays the same man in every battle.</summary>
        public int Id;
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
        /// <summary>Days until he can fight again; 0 = fit.</summary>
        public int WoundedDays;
        /// <summary>Chosen for the next battle.</summary>
        public bool Deployed;

        public bool CanFight => WoundedDays <= 0;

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

    public sealed class FallenSoldierRecord
    {
        public string Callsign = "";
        public string Rank = "";
        public string Role = "";
        public int Kills;
        public int Missions;
        public int Day;
        public string PlaceRu = "";
        public bool Captured;
    }

    public enum CampaignOutcome
    {
        NotStarted = 0,
        Running = 1,
        Won = 2,
        Lost = 3
    }

    public sealed class SquadCampaignRoster
    {
        public CampaignOutcome Outcome;
        public int Day = 1;
        /// <summary>Index of the current stage in <see cref="CampaignModel.Stages"/>.</summary>
        public int Stage;
        public int CompletedMissions;
        public int TotalLosses;
        /// <summary>Recruits who can still replace the fallen.</summary>
        public int Reserves;
        /// <summary>Emergency reinforcements headquarters can still send to a shattered squad.</summary>
        public int ReliefsLeft;
        /// <summary>Extra enemies in the next battle: grows with cheap defeats and rest days, falls (even below zero) when a defeat cost the enemy dearly, cleared by a victory.</summary>
        public int Alarm;
        /// <summary>The last battle brought documents: one enemy fewer in the next one.</summary>
        public bool Intel;
        public int EnemyCut;
        public int EnemyCutMissions;
        public int NextSoldierId = 1;
        public List<SquadMemberRecord> Members = new List<SquadMemberRecord>();
        public List<FallenSoldierRecord> Fallen = new List<FallenSoldierRecord>();
        public List<string> Journal = new List<string>();
    }

    /// <summary>One soldier of the campaign squad: experience, wear, rest, and how all of it is saved.</summary>
    public static class SquadCampaignModel
    {
        public const string RoleCommander = "Командир";
        public const string RoleAssault = "Штурмовик";
        public const string RoleGunner = "Пулемётчик";
        public const string RoleSniper = "Снайпер";
        public const string RoleMedic = "Медик";
        public const string RoleScout = "Разведчик";

        private static readonly string[] Callsigns =
        {
            "Гром", "Сокол", "Барс", "Кедр", "Ветер", "Гранит", "Волк", "Шторм", "Тайга", "Алмаз", "Скат", "Буран",
            "Клён", "Ястреб", "Рысь", "Дуб", "Иней", "Базальт", "Лис", "Вихрь", "Байкал", "Топаз", "Угорь", "Метель",
            "Ясень", "Беркут", "Соболь", "Вяз", "Туман", "Кремень", "Енот", "Заря", "Урал", "Янтарь", "Окунь", "Полюс"
        };

        private static readonly string[] StartingRoles =
        {
            RoleCommander, RoleAssault, RoleGunner, RoleSniper, RoleMedic, RoleScout, RoleAssault, RoleMedic
        };

        /// <summary>Weapons a role may take; the first one is issued to recruits.</summary>
        public static string[] WeaponsFor(string role)
        {
            switch (role)
            {
                case RoleGunner: return new[] { "rpk74", "pkm", "pkp", "m249" };
                case RoleSniper: return new[] { "svd", "vss", "m110" };
                case RoleMedic: return new[] { "aks74u", "vityaz", "mp5sd", "p90" };
                case RoleScout: return new[] { "asval", "x95", "mp7", "vector" };
                default: return new[] { "ak74m", "ak12", "hk416", "m4a1", "scarh", "asval" };
            }
        }

        public static string NextWeapon(SquadMemberRecord member)
        {
            string[] list = WeaponsFor(member.Role);
            return list[(Array.IndexOf(list, member.PreferredWeaponId) + 1) % list.Length];
        }

        /// <summary>Brings the squad to full strength with fresh soldiers.</summary>
        public static void FillWithStartingRoles(SquadCampaignRoster roster)
        {
            for (int i = roster.Members.Count; i < StartingRoles.Length; i++) AddRecruit(roster, StartingRoles[i]);
        }

        public static SquadMemberRecord AddRecruit(SquadCampaignRoster roster, string role)
        {
            var recruit = new SquadMemberRecord
            {
                Id = roster.NextSoldierId++,
                Callsign = FreeCallsign(roster),
                Role = role,
                PreferredWeaponId = WeaponsFor(role)[0]
            };
            roster.Members.Add(recruit);
            return recruit;
        }

        private static string FreeCallsign(SquadCampaignRoster roster)
        {
            // Callsigns of the fallen are not given to anyone else.
            var used = new HashSet<string>();
            foreach (SquadMemberRecord m in roster.Members) used.Add(m.Callsign);
            foreach (FallenSoldierRecord f in roster.Fallen) used.Add(f.Callsign);
            for (int round = 1; ; round++)
            {
                foreach (string name in Callsigns)
                {
                    string candidate = round == 1 ? name : name + "-" + round;
                    if (!used.Contains(candidate)) return candidate;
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

        private static readonly int[] LevelXp = { 0, 65, 150, 270, 420, 600 };

        public static int MaxLevel => LevelXp.Length;

        public static int ComputeVeteranLevel(int xp)
        {
            int level = 1;
            while (level < LevelXp.Length && xp >= LevelXp[level]) level++;
            return level;
        }

        /// <summary>Total XP at which the next level starts; 0 at the top level.</summary>
        public static int XpForNextLevel(int level) => level >= 1 && level < LevelXp.Length ? LevelXp[level] : 0;

        public static void ApplyBattle(SquadMemberRecord member, bool victory, int kills, bool wounded, bool secondaryCompleted, int comradesLost)
        {
            member.MissionsSurvived++;
            member.Kills += Math.Max(0, kills);
            if (wounded) member.WoundsSurvived++;
            member.ExperienceXp += ComputeVeteranXpGain(victory, kills, wounded, secondaryCompleted);
            member.VeteranLevel = ComputeVeteranLevel(member.ExperienceXp);

            float morale = Finite(member.Morale01, 0.72f) + (victory ? 0.08f : -0.10f);
            if (secondaryCompleted) morale += 0.05f;
            if (wounded) morale -= 0.06f;
            morale -= Math.Min(0.15f, 0.05f * comradesLost);
            member.Morale01 = SimMath.Clamp(morale, 0.20f, 1f);

            float fatigue = Finite(member.Fatigue01, 0f) + (wounded ? 0.24f : 0.14f) + (victory ? 0f : 0.05f);
            member.Fatigue01 = SimMath.Clamp01(fatigue);
        }

        public static void Rest(SquadMemberRecord member, float hours)
        {
            float h = SimMath.Clamp(Finite(hours, 0f), 0f, 72f);
            member.Fatigue01 = SimMath.Clamp01(Finite(member.Fatigue01, 0f) - h * 0.045f);
            member.Morale01 = SimMath.Clamp(SimMath.Lerp(Finite(member.Morale01, 0.72f), 0.78f, SimMath.Clamp01(h * 0.025f)), 0.20f, 1f);
        }

        /// <summary>1.0 = an ordinary fresh soldier. Grows with level and morale, falls with fatigue.</summary>
        public static float GetEffectiveCombatReadiness01(SquadMemberRecord member)
        {
            float moraleFactor = SimMath.Lerp(0.82f, 1.08f, SimMath.Clamp01(Finite(member.Morale01, 0.75f)));
            float fatiguePenalty = SimMath.Clamp01(Finite(member.Fatigue01, 0f)) * 0.22f;
            return SimMath.Clamp(moraleFactor + (Math.Max(1, member.VeteranLevel) - 1) * 0.04f - fatiguePenalty, 0.55f, 1.25f);
        }

        private static float Finite(float v, float fallback) => float.IsNaN(v) || float.IsInfinity(v) ? fallback : v;

        public static string Serialize(SquadCampaignRoster r)
        {
            var members = new List<object>();
            foreach (SquadMemberRecord m in r.Members)
            {
                members.Add(new Dictionary<string, object>
                {
                    ["Id"] = m.Id,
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
                    ["WoundedDays"] = m.WoundedDays,
                    ["Deployed"] = m.Deployed
                });
            }
            var fallen = new List<object>();
            foreach (FallenSoldierRecord f in r.Fallen)
            {
                fallen.Add(new Dictionary<string, object>
                {
                    ["Callsign"] = f.Callsign,
                    ["Rank"] = f.Rank,
                    ["Role"] = f.Role,
                    ["Kills"] = f.Kills,
                    ["Missions"] = f.Missions,
                    ["Day"] = f.Day,
                    ["PlaceRu"] = f.PlaceRu,
                    ["Captured"] = f.Captured
                });
            }
            var journal = new List<object>();
            foreach (string line in r.Journal) journal.Add(line);
            return SaveJson.Write(new Dictionary<string, object>
            {
                ["Outcome"] = (int)r.Outcome,
                ["Day"] = r.Day,
                ["Stage"] = r.Stage,
                ["CompletedMissions"] = r.CompletedMissions,
                ["TotalLosses"] = r.TotalLosses,
                ["Reserves"] = r.Reserves,
                ["ReliefsLeft"] = r.ReliefsLeft,
                ["Alarm"] = r.Alarm,
                ["Intel"] = r.Intel,
                ["EnemyCut"] = r.EnemyCut,
                ["EnemyCutMissions"] = r.EnemyCutMissions,
                ["NextSoldierId"] = r.NextSoldierId,
                ["Members"] = members,
                ["Fallen"] = fallen,
                ["Journal"] = journal
            });
        }

        /// <summary>Also reads files from before the campaign existed: those give a squad with Outcome = NotStarted.</summary>
        public static SquadCampaignRoster Deserialize(string json)
        {
            var root = SaveJson.Read(json) as Dictionary<string, object>;
            int outcome = SaveJson.GetInt(root, "Outcome", 0);
            var r = new SquadCampaignRoster
            {
                Outcome = outcome >= 0 && outcome <= (int)CampaignOutcome.Lost ? (CampaignOutcome)outcome : CampaignOutcome.NotStarted,
                Day = Math.Max(1, SaveJson.GetInt(root, "Day", 1)),
                Stage = SaveJson.GetInt(root, "Stage", 0),
                CompletedMissions = SaveJson.GetInt(root, "CompletedMissions", 0),
                TotalLosses = SaveJson.GetInt(root, "TotalLosses", 0),
                Reserves = Math.Max(0, SaveJson.GetInt(root, "Reserves", 0)),
                ReliefsLeft = Math.Max(0, SaveJson.GetInt(root, "ReliefsLeft", CampaignModel.StartingReliefs)),
                Alarm = Math.Max(CampaignModel.MinAlarm, Math.Min(CampaignModel.MaxAlarm, SaveJson.GetInt(root, "Alarm", 0))),
                Intel = SaveJson.GetBool(root, "Intel", false),
                EnemyCut = Math.Max(0, SaveJson.GetInt(root, "EnemyCut", 0)),
                EnemyCutMissions = Math.Max(0, SaveJson.GetInt(root, "EnemyCutMissions", 0)),
                NextSoldierId = Math.Max(1, SaveJson.GetInt(root, "NextSoldierId", 1))
            };
            foreach (Dictionary<string, object> m in Maps(root, "Members"))
            {
                if (!SaveJson.GetBool(m, "Alive", true)) continue; // old files kept the dead in the list
                var d = new SquadMemberRecord();
                r.Members.Add(new SquadMemberRecord
                {
                    Id = SaveJson.GetInt(m, "Id", 0),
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
                    WoundedDays = Math.Max(0, SaveJson.GetInt(m, "WoundedDays", 0)),
                    Deployed = SaveJson.GetBool(m, "Deployed", false)
                });
            }
            foreach (SquadMemberRecord m in r.Members) r.NextSoldierId = Math.Max(r.NextSoldierId, m.Id + 1);
            foreach (SquadMemberRecord m in r.Members)
            {
                if (m.Id <= 0) m.Id = r.NextSoldierId++;
            }
            foreach (Dictionary<string, object> f in Maps(root, "Fallen"))
            {
                r.Fallen.Add(new FallenSoldierRecord
                {
                    Callsign = SaveJson.GetString(f, "Callsign", ""),
                    Rank = SaveJson.GetString(f, "Rank", ""),
                    Role = SaveJson.GetString(f, "Role", ""),
                    Kills = SaveJson.GetInt(f, "Kills", 0),
                    Missions = SaveJson.GetInt(f, "Missions", 0),
                    Day = SaveJson.GetInt(f, "Day", 1),
                    PlaceRu = SaveJson.GetString(f, "PlaceRu", ""),
                    Captured = SaveJson.GetBool(f, "Captured", false)
                });
            }
            List<object> journal = SaveJson.GetList(root, "Journal");
            if (journal != null)
            {
                foreach (object line in journal)
                {
                    if (line is string s) r.Journal.Add(s);
                }
            }
            return r;
        }

        private static IEnumerable<Dictionary<string, object>> Maps(Dictionary<string, object> root, string key)
        {
            List<object> list = SaveJson.GetList(root, key);
            if (list == null) yield break;
            foreach (object item in list)
            {
                if (item is Dictionary<string, object> map) yield return map;
            }
        }
    }
}
