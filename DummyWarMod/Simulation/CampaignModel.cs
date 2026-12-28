using System;
using System.Collections.Generic;

namespace DummyWarMod.Simulation
{
    /// <summary>One mission the player may take at a stage, and what winning it gives.</summary>
    public sealed class CampaignOption
    {
        public string MissionId;
        public int Reserves;
        public int EnemyCut;
        public int EnemyCutMissions;
        public int RestDays;

        public string RewardRu
        {
            get
            {
                var parts = new List<string>();
                if (Reserves > 0) parts.Add($"пополнение +{Reserves}");
                if (EnemyCut > 0) parts.Add(EnemyCutMissions == 1
                    ? $"врагов на {EnemyCut} меньше в следующем бою"
                    : $"врагов на {EnemyCut} меньше в следующих {EnemyCutMissions} боях");
                if (RestDays > 0) parts.Add("отряд отдохнёт, раненые поправятся быстрее");
                return parts.Count > 0 ? string.Join(", ", parts) : "победа в операции";
            }
        }
    }

    public sealed class CampaignStage
    {
        public string TitleRu;
        public string BriefRu;
        /// <summary>Fewer enemies than in the standalone mission: the operation starts gently and gets harder.</summary>
        public int EnemyEase;
        public CampaignOption[] Options;
    }

    /// <summary>What happened to one named soldier in a battle.</summary>
    public struct SoldierBattleResult
    {
        public int SoldierId;
        public bool Alive;
        public bool Captured;
        public int Kills;
        /// <summary>The game's own wound severity, 0..1.</summary>
        public float Severity;
    }

    public enum SoldierFate { Fine, Wounded, Killed, Captured }

    public struct SoldierReport
    {
        public string Callsign;
        public SoldierFate Fate;
        public int WoundedDays;
        public int Kills;
        public int XpGained;
        /// <summary>New level, or 0 when he did not gain one.</summary>
        public int LevelUp;
    }

    public sealed class CampaignReport
    {
        public bool Victory;
        public List<SoldierReport> Soldiers = new List<SoldierReport>();
        public List<string> Recruits = new List<string>();
        /// <summary>What the battle changed for the following ones.</summary>
        public string ConsequenceRu = "";
    }

    /// <summary>How a soldier's record changes him in battle.</summary>
    public struct SoldierCombatEffect
    {
        public float AimErrorMult;
        public float ReactionMult;
        public float StartMorale;
        public float BraveryAdd;
        public int ExtraGrenades;
    }

    /// <summary>
    /// The campaign: a chain of missions where each result changes the next battle and the squad stays the same people.
    /// No Unity here: the game side only reports who survived.
    /// </summary>
    public static class CampaignModel
    {
        public const int SquadSize = 8;
        public const int TeamSize = 6;
        public const int MinTeam = 3;
        public const int MaxAlarm = 3;
        public const int MinAlarm = -2;
        public const int StartingReliefs = 2;
        /// <summary>A lost battle still wears the enemy out when the squad took this many with it.</summary>
        public const int CostlyWinKills = 2;
        private const int StartingReserves = 6;
        private const int JournalLimit = 40;
        private const float WoundSeverity = 0.25f;
        private const float BetweenBattlesRestHours = 10f;
        private const float RestDayHours = 14f;

        public static readonly CampaignStage[] Stages =
        {
            new CampaignStage
            {
                TitleRu = "Плацдарм",
                EnemyEase = 5,
                BriefRu = "Операция «Рубеж» начинается с особняка: отряду нужна база на въезде.",
                Options = new[] { new CampaignOption { MissionId = "m01_house_assault", Reserves = 3 } }
            },
            new CampaignStage
            {
                TitleRu = "Первый выбор",
                EnemyEase = 4,
                BriefRu = "Пока база держится, выберите: спасти заложников или ослабить врага ударом по складу.",
                Options = new[]
                {
                    new CampaignOption { MissionId = "m03_hostage_rescue", Reserves = 5 },
                    new CampaignOption { MissionId = "m07_depot_sabotage", Reserves = 2, EnemyCut = 2, EnemyCutMissions = 2 }
                }
            },
            new CampaignStage
            {
                TitleRu = "Контрудар",
                EnemyEase = 2,
                BriefRu = "Противник вернулся за особняком. Отбивайте волны или удерживайте точку по таймеру.",
                Options = new[] { new CampaignOption { MissionId = "m02_house_defense", Reserves = 3 } }
            },
            new CampaignStage
            {
                TitleRu = "Ночь или офицер",
                EnemyEase = 3,
                BriefRu = "После обороны выберите: дать отряду передышку или ослабить врага перед следующим боем.",
                Options = new[]
                {
                    new CampaignOption { MissionId = "m04_night_checkpoint", Reserves = 2, RestDays = 1 },
                    new CampaignOption { MissionId = "m05_hvt_crossroads", Reserves = 2, EnemyCut = 3, EnemyCutMissions = 1 }
                }
            },
            new CampaignStage
            {
                TitleRu = "Колонна",
                EnemyEase = 4,
                BriefRu = "Вызов по рации: конвой попал в засаду. Удержите периметр до эвакуации раненых.",
                Options = new[] { new CampaignOption { MissionId = "m08_convoy_ambush", Reserves = 4 } }
            },
            new CampaignStage
            {
                TitleRu = "Подступы",
                EnemyEase = 2,
                BriefRu = "К промзоне два пути: взять редут ради пополнения или ночью вывести из строя узлы связи.",
                Options = new[]
                {
                    new CampaignOption { MissionId = "m12_minefield_clearance", Reserves = 4 },
                    new CampaignOption { MissionId = "m13_night_ew_ambush", Reserves = 2, EnemyCut = 2, EnemyCutMissions = 2 }
                }
            },
            new CampaignStage
            {
                TitleRu = "Промзона",
                EnemyEase = 2,
                BriefRu = "Три сектора промзоны закрывают путь к рубежу. Возьмите их и дайте отряду передышку.",
                Options = new[] { new CampaignOption { MissionId = "m09_industrial_dom", Reserves = 2, RestDays = 1 } }
            },
            new CampaignStage
            {
                TitleRu = "Рубеж",
                EnemyEase = 2,
                BriefRu = "Весь путь от особняка вёл сюда. Захватите и удержите рубеж, чтобы завершить операцию.",
                Options = new[] { new CampaignOption { MissionId = "m11_armor_breakthrough" } }
            }
        };

        public static CampaignStage CurrentStage(SquadCampaignRoster r)
            => r.Outcome == CampaignOutcome.Running && r.Stage >= 0 && r.Stage < Stages.Length ? Stages[r.Stage] : null;

        /// <summary>Starts from the beginning. A squad that never went through a campaign keeps its soldiers.</summary>
        public static SquadCampaignRoster StartNew(SquadCampaignRoster previous)
        {
            var r = new SquadCampaignRoster { Outcome = CampaignOutcome.Running, Reserves = StartingReserves, ReliefsLeft = StartingReliefs };
            if (previous != null && previous.Outcome == CampaignOutcome.NotStarted)
            {
                r.Members.AddRange(previous.Members);
                r.NextSoldierId = previous.NextSoldierId;
            }
            SquadCampaignModel.FillWithStartingRoles(r);
            PickTeam(r, rebuild: true);
            AddJournal(r, r.Day, "операция «Рубеж» началась");
            return r;
        }

        // ---------------------------------------------------------------- team

        public static int DeployedCount(SquadCampaignRoster r)
        {
            int n = 0;
            foreach (SquadMemberRecord m in r.Members) if (m.Deployed) n++;
            return n;
        }

        private static int FitCount(SquadCampaignRoster r)
        {
            int n = 0;
            foreach (SquadMemberRecord m in r.Members) if (m.CanFight) n++;
            return n;
        }

        /// <summary>Sends a soldier to battle or leaves him to rest. False when he is wounded or the team is full.</summary>
        public static bool ToggleDeployed(SquadCampaignRoster r, SquadMemberRecord m)
        {
            if (!m.Deployed && (!m.CanFight || DeployedCount(r) >= TeamSize)) return false;
            m.Deployed = !m.Deployed;
            return true;
        }

        /// <summary>Fills free places with the most combat-ready soldiers; rebuild also reconsiders those already chosen.</summary>
        public static void PickTeam(SquadCampaignRoster r, bool rebuild)
        {
            foreach (SquadMemberRecord m in r.Members)
            {
                if (rebuild || !m.CanFight) m.Deployed = false;
            }
            while (DeployedCount(r) < TeamSize)
            {
                SquadMemberRecord best = null;
                foreach (SquadMemberRecord m in r.Members)
                {
                    if (m.Deployed || !m.CanFight) continue;
                    if (best == null || SquadCampaignModel.GetEffectiveCombatReadiness01(m) > SquadCampaignModel.GetEffectiveCombatReadiness01(best)) best = m;
                }
                if (best == null) return;
                best.Deployed = true;
            }
        }

        /// <summary>The chosen soldiers, the one who leads the group first.</summary>
        public static List<SquadMemberRecord> TeamInOrder(SquadCampaignRoster r)
        {
            var team = new List<SquadMemberRecord>();
            foreach (SquadMemberRecord m in r.Members) if (m.Deployed) team.Add(m);
            int lead = team.FindIndex(m => m.Role == SquadCampaignModel.RoleCommander);
            if (lead < 0)
            {
                for (int i = 0; i < team.Count; i++)
                    if (lead < 0 || team[i].ExperienceXp > team[lead].ExperienceXp) lead = i;
            }
            if (lead > 0)
            {
                SquadMemberRecord m = team[lead];
                team.RemoveAt(lead);
                team.Insert(0, m);
            }
            return team;
        }

        /// <summary>Null when the battle can start, otherwise the reason it cannot.</summary>
        public static string WhyCannotFightRu(SquadCampaignRoster r)
        {
            int fit = FitCount(r);
            if (fit == 0) return "Все бойцы ранены. Дайте отряду день отдыха.";
            int need = Math.Min(MinTeam, fit);
            return DeployedCount(r) < need ? $"Выберите хотя бы {need} бойцов." : null;
        }

        // ---------------------------------------------------------------- battle

        /// <summary>Extra (or missing) enemies of the next battle compared with the standalone mission.</summary>
        public static int EnemyChange(SquadCampaignRoster r)
            => r.Alarm - (r.Intel ? 1 : 0) - (r.EnemyCutMissions > 0 ? r.EnemyCut : 0);

        public static MissionDefinition BuildBattle(SquadCampaignRoster r, CampaignOption option)
        {
            MissionDefinition source = MissionCatalog.FindById(option.MissionId);
            MissionDefinition def = source.Clone();
            def.IsCampaign = true;
            if (def.ObjectiveKind == MissionObjectiveKind.WaveDefense)
                def.ObjectiveShortRu = "Отбить волны или удерживать позицию до окончания таймера";

            // Attached soldiers fill the places above the team; a place left empty by the squad stays empty.
            def.AllyCount = source.AllyCount - TeamSize + DeployedCount(r);

            // With several waves the change repeats in each of them, so take half.
            // A smaller team also meets fewer enemies: three soldiers are not sent against a full garrison.
            int change = EnemyChange(r) - CurrentStage(r).EnemyEase - (TeamSize - DeployedCount(r));
            if (source.TotalWaves >= 3) change = (change + Math.Sign(change)) / 2;
            def.EnemyCount = Math.Max(4, source.EnemyCount + change);
            return def;
        }

        public static SoldierCombatEffect GetCombatEffect(SquadCampaignRoster r, SquadMemberRecord m)
        {
            float readiness = SquadCampaignModel.GetEffectiveCombatReadiness01(m);
            var e = new SoldierCombatEffect
            {
                AimErrorMult = SimMath.Clamp(1f / readiness, 0.78f, 1.4f),
                ReactionMult = SimMath.Clamp(1f / readiness, 0.78f, 1.4f),
                StartMorale = 55f + 38f * SimMath.Clamp01(m.Morale01),
                BraveryAdd = (Math.Max(1, m.VeteranLevel) - 1) * 0.04f
            };
            switch (m.Role)
            {
                case SquadCampaignModel.RoleSniper: e.AimErrorMult *= 0.9f; break;
                case SquadCampaignModel.RoleScout: e.ReactionMult *= 0.85f; break;
                case SquadCampaignModel.RoleGunner: e.BraveryAdd += 0.08f; break;
                case SquadCampaignModel.RoleAssault: e.ExtraGrenades = 1; break;
            }
            foreach (SquadMemberRecord other in r.Members)
            {
                if (!other.Deployed || other == m || other.Role != SquadCampaignModel.RoleCommander) continue;
                e.StartMorale += 4f;
                break;
            }
            e.StartMorale = SimMath.Clamp(e.StartMorale, 40f, 100f);
            return e;
        }

        public static string RolePerkRu(string role)
        {
            switch (role)
            {
                case SquadCampaignModel.RoleCommander: return "мораль всей группы выше";
                case SquadCampaignModel.RoleGunner: return "меньше боится огня";
                case SquadCampaignModel.RoleSniper: return "стреляет точнее";
                case SquadCampaignModel.RoleMedic: return "раненые вернутся на день раньше";
                case SquadCampaignModel.RoleScout: return "реагирует быстрее";
                default: return "лишняя граната";
            }
        }

        public static CampaignReport FinishBattle(SquadCampaignRoster r, CampaignOption option, IList<SoldierBattleResult> results, bool victory, bool secondaryCompleted)
        {
            var report = new CampaignReport { Victory = victory };
            string place = MissionCatalog.FindById(option.MissionId).ShortTitleRu;

            int battleDay = r.Day;
            PassDay(r, BetweenBattlesRestHours, restDeployed: false);

            var lostRoles = new List<string>();
            bool medicSurvived = false;
            foreach (SoldierBattleResult res in results)
            {
                SquadMemberRecord m = Find(r, res.SoldierId);
                if (m == null) continue;
                // Comrades free their own after a victory; after a defeat a captured soldier is gone.
                if (res.Alive && !(res.Captured && !victory))
                {
                    if (m.Role == SquadCampaignModel.RoleMedic) medicSurvived = true;
                    continue;
                }
                lostRoles.Add(m.Role);
                m.Kills += Math.Max(0, res.Kills);
                r.Members.Remove(m);
                r.TotalLosses++;
                r.Fallen.Add(new FallenSoldierRecord
                {
                    Callsign = m.Callsign,
                    Rank = m.GetRankRu(),
                    Role = m.Role,
                    Kills = m.Kills,
                    Missions = m.MissionsSurvived + 1,
                    Day = battleDay,
                    PlaceRu = place,
                    Captured = res.Alive
                });
                report.Soldiers.Add(new SoldierReport
                {
                    Callsign = m.Callsign,
                    Fate = res.Alive ? SoldierFate.Captured : SoldierFate.Killed,
                    Kills = Math.Max(0, res.Kills)
                });
            }

            foreach (SoldierBattleResult res in results)
            {
                SquadMemberRecord m = Find(r, res.SoldierId);
                if (m == null) continue;
                float severity = float.IsNaN(res.Severity) ? 0f : res.Severity;
                bool wounded = severity >= WoundSeverity;
                int xpBefore = m.ExperienceXp, levelBefore = m.VeteranLevel;
                SquadCampaignModel.ApplyBattle(m, victory, res.Kills, wounded, secondaryCompleted, lostRoles.Count);
                if (wounded)
                {
                    int days = severity >= 0.75f ? 4 : (severity >= 0.5f ? 3 : 2);
                    m.WoundedDays = medicSurvived ? days - 1 : days;
                }
                report.Soldiers.Add(new SoldierReport
                {
                    Callsign = m.Callsign,
                    Fate = wounded ? SoldierFate.Wounded : SoldierFate.Fine,
                    WoundedDays = m.WoundedDays,
                    Kills = Math.Max(0, res.Kills),
                    XpGained = m.ExperienceXp - xpBefore,
                    LevelUp = m.VeteranLevel > levelBefore ? m.VeteranLevel : 0
                });
            }

            // Bonuses that worked in this battle are spent; new ones start with the next.
            if (r.EnemyCutMissions > 0 && --r.EnemyCutMissions == 0) r.EnemyCut = 0;
            r.Intel = secondaryCompleted;

            string outcomeRu;
            if (victory)
            {
                r.CompletedMissions++;
                r.Stage++;
                r.Alarm = 0;
                r.Reserves += option.Reserves;
                if (option.EnemyCut > 0)
                {
                    r.EnemyCut = Math.Max(r.EnemyCut, option.EnemyCut);
                    r.EnemyCutMissions = Math.Max(r.EnemyCutMissions, option.EnemyCutMissions);
                }
                for (int d = 0; d < option.RestDays; d++) PassDay(r, RestDayHours, restDeployed: true);
                if (r.Stage >= Stages.Length) r.Outcome = CampaignOutcome.Won;
                outcomeRu = "победа";
                report.ConsequenceRu = r.Outcome == CampaignOutcome.Won
                    ? "Операция «Рубеж» завершена."
                    : "Результат: " + option.RewardRu + (secondaryCompleted ? ", захвачены документы (врагов на 1 меньше)." : ".");
            }
            else
            {
                outcomeRu = "поражение";
                int kills = 0;
                foreach (SoldierBattleResult res in results) kills += Math.Max(0, res.Kills);
                // Without this a defeat takes soldiers and adds enemies at once, and the operation cannot be saved.
                if (kills >= CostlyWinKills)
                {
                    r.Alarm = Math.Max(MinAlarm, r.Alarm - 1);
                    report.ConsequenceRu = "Противник тоже понёс потери и не успеет их восполнить: следующий бой будет легче.";
                }
                else
                {
                    r.Alarm = Math.Min(MaxAlarm, r.Alarm + 1);
                    report.ConsequenceRu = "Противник почти не пострадал и подтянул резервы: следующий бой будет тяжелее.";
                }
            }

            foreach (string role in lostRoles)
            {
                if (r.Outcome != CampaignOutcome.Running || r.Reserves <= 0) break;
                r.Reserves--;
                report.Recruits.Add(SquadCampaignModel.AddRecruit(r, role).Callsign);
            }
            SendRelief(r, lostRoles, report);
            if (r.Members.Count == 0)
            {
                r.Outcome = CampaignOutcome.Lost;
                report.ConsequenceRu = "Отряда больше нет. Операция провалена.";
            }

            PickTeam(r, rebuild: false);
            AddJournal(r, battleDay, $"{place}: {outcomeRu}, " + (lostRoles.Count == 0 ? "без потерь" : $"потеряно бойцов: {lostRoles.Count}"));
            return report;
        }

        /// <summary>Twice per operation headquarters brings a shattered squad back to one full team.</summary>
        private static void SendRelief(SquadCampaignRoster r, List<string> lostRoles, CampaignReport report)
        {
            if (r.Outcome != CampaignOutcome.Running || r.ReliefsLeft <= 0 || r.Members.Count > TeamSize / 2) return;
            r.ReliefsLeft--;
            // The reserves took the first of the lost roles; continue from there.
            int next = report.Recruits.Count;
            while (r.Members.Count < TeamSize)
            {
                string role = next < lostRoles.Count ? lostRoles[next] : SquadCampaignModel.RoleAssault;
                next++;
                report.Recruits.Add(SquadCampaignModel.AddRecruit(r, role).Callsign);
            }
            report.ConsequenceRu += r.ReliefsLeft > 0
                ? " Штаб прислал подмогу. Так он поможет ещё один раз."
                : " Штаб прислал подмогу. Больше помощи не будет.";
        }

        /// <summary>The squad recovers, but the enemy uses the day too.</summary>
        public static void TakeRestDay(SquadCampaignRoster r)
        {
            if (r.Outcome != CampaignOutcome.Running) return;
            int today = r.Day;
            PassDay(r, RestDayHours, restDeployed: true);
            r.Alarm = Math.Min(MaxAlarm, r.Alarm + 1);
            PickTeam(r, rebuild: false);
            AddJournal(r, today, "отряд отдыхал, противник подтянул резервы");
        }

        private static void PassDay(SquadCampaignRoster r, float restHours, bool restDeployed)
        {
            r.Day++;
            foreach (SquadMemberRecord m in r.Members)
            {
                if (m.WoundedDays > 0) m.WoundedDays--;
                if (restDeployed || !m.Deployed) SquadCampaignModel.Rest(m, restHours);
            }
        }

        private static SquadMemberRecord Find(SquadCampaignRoster r, int id) => r.Members.Find(m => m.Id == id);

        private static void AddJournal(SquadCampaignRoster r, int day, string text)
        {
            r.Journal.Add($"День {day}: {text}");
            if (r.Journal.Count > JournalLimit) r.Journal.RemoveAt(0);
        }
    }
}
