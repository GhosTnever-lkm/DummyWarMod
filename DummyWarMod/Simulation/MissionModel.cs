using System;

namespace DummyWarMod.Simulation
{
    public enum MissionMapKind
    {
        CqbRoom = 0,
        TrenchRedoubt = 1,
        AssaultHouse = 2,
        HighwayCheckpoint = 3,
        UrbanCrossroads = 4,
        WarehouseDepot = 5,
        Labyrinth = 6
    }

    public enum MissionObjectiveKind
    {
        AssaultAndHold = 0,
        WaveDefense = 1,
        HostageRescue = 2,
        HvtElimination = 3,
        DemolitionRaid = 4,
        AmbushCasevac = 5,
        ThreeZoneDomination = 6,
        EmptySandbox = 7
    }

    public enum MissionStatus
    {
        NotStarted = 0,
        Active = 1,
        Victory = 2,
        Defeat = 3
    }

    public enum SecondaryObjectiveKind
    {
        None = 0,
        EvacuateWounded = 1,
        SecureIntel = 2,
        HoldSideSector = 3,
        CapturePrisoner = 4
    }

    public struct SecondaryObjectiveState
    {
        public SecondaryObjectiveKind Kind;
        public bool Completed;
        public bool Failed;
        public float Progress01;
        public int BonusXp;
        public string StatusRu;
    }

    public sealed class MissionDefinition
    {
        public string Id;
        public int Number;
        public string TitleRu;
        public string MapNameRu;
        public string BriefRu;
        public string ObjectiveShortRu;
        public MissionMapKind MapKind;
        public MissionObjectiveKind ObjectiveKind;
        /// <summary>0 = Day, 1 = Dusk, 2 = Night.</summary>
        public int RecommendedLighting;
        public int AllyCount;
        public int EnemyCount;
        public int TotalWaves;
        public int WaveEnemyAdd;
        public int HostageCount;
        public int MaxCivilianLosses;
        public int DemolitionTargets;
        public int WoundedVipCount;
        public float HoldTargetSec;
        public float CaptureRadiusM;
        public float ExtractionRadiusM;
        public int DominationScoreTarget;
        public bool GiveNightGearToAllies;
        public bool GiveDefenseBonus;
        /// <summary>A battle of the campaign: named soldiers take part and the result is final.</summary>
        public bool IsCampaign;

        /// <summary>Title without its catalog number.</summary>
        public string ShortTitleRu
        {
            get
            {
                int dot = TitleRu.IndexOf(". ", StringComparison.Ordinal);
                return dot >= 0 ? TitleRu.Substring(dot + 2) : TitleRu;
            }
        }

        public MissionDefinition Clone() => (MissionDefinition)MemberwiseClone();
    }

    public struct MissionTickInput
    {
        public float Dt;
        public int AliveAllies;
        public int AliveEnemies;
        public int CapturedEnemies;
        public int AlliesInPrimaryZone;
        public bool ApproachReached;
        public bool Flanking;
        public int EnemiesInPrimaryZone;
        public int AlliesInExtractZone;
        public bool PlayerInExtractZone;
        public bool PlayerAlive;
        public int AliveHostages;
        public int DeadHostages;
        public bool HvtAlive;
        public bool HvtCaptured;
        public int TargetsDestroyed;
        public int AliveWoundedVips;
        public int StabilizedVips;
        /// <summary>Per-zone owner for 3-Zone Domination: 0 = Alpha, 1 = Bravo, -1 = Contested/Neutral.</summary>
        public int Zone0Owner;
        public int Zone1Owner;
        public int Zone2Owner;
    }

    public struct MissionRuntimeState
    {
        public MissionStatus Status;
        public MissionStage Stage;
        public MissionResponse Response;
        public bool TookFlank;
        public float ElapsedSec;
        public float HoldProgressSec;
        public float EnemyHoldSec;
        public int CurrentWave;
        public float NextWaveCountdownSec;
        public bool SpawnWaveRequested;
        public int WaveSpawnSize;
        public bool PrimaryComplete;
        public bool HvtCapturedAliveBonus;
        public float AlphaScore;
        public float BravoScore;
        public int EnemiesRemainingAtCheck;
        public string StatusBannerRu;
        public string ProgressLineRu;
        public string ResultReasonRu;
    }

    /// <summary>
    /// Pure deterministic catalog and objective state machine for 14 Tactical Missions across 6 optimized maps.
    /// Zero UnityEngine dependency so every mission transition is 100% unit-testable.
    /// </summary>
    public static class MissionCatalog
    {
        public static readonly MissionDefinition[] All =
        {
            new MissionDefinition
            {
                Id = "m01_house_assault",
                Number = 1,
                TitleRu = "01. Штурм особняка",
                MapNameRu = "2-эт. особняк (58×44 м, 16 комнат)",
                BriefRu = "Штурмовая группа прорывается во двор и 2-этажный особняк, занятый гарнизоном с пулемётчиком на втором этаже.",
                ObjectiveShortRu = "Захватить и удержать штаб на 2-м этаже (20 с)",
                MapKind = MissionMapKind.AssaultHouse,
                ObjectiveKind = MissionObjectiveKind.AssaultAndHold,
                RecommendedLighting = 0,
                AllyCount = 8,
                EnemyCount = 12,
                TotalWaves = 1,
                HoldTargetSec = 20f,
                CaptureRadiusM = 5.5f
            },
            new MissionDefinition
            {
                Id = "m02_house_defense",
                Number = 2,
                TitleRu = "02. Оборона особняка",
                MapNameRu = "2-эт. особняк (58×44 м, 16 комнат)",
                BriefRu = "Ваш отряд (8 защитников) занял круговую оборону в 2-этажном доме в сумерках. Отбейте 3 нарастающие волны штурма с флангов.",
                ObjectiveShortRu = "Отбить 3 волны штурма и не сдать 2-й этаж",
                MapKind = MissionMapKind.AssaultHouse,
                ObjectiveKind = MissionObjectiveKind.WaveDefense,
                RecommendedLighting = 1,
                AllyCount = 8,
                EnemyCount = 6,
                TotalWaves = 3,
                WaveEnemyAdd = 2,
                HoldTargetSec = 25f,
                CaptureRadiusM = 5.5f,
                GiveDefenseBonus = true
            },
            new MissionDefinition
            {
                Id = "m03_hostage_rescue",
                Number = 3,
                TitleRu = "03. Спасение заложников",
                MapNameRu = "Комплекс CQB (44×32 м)",
                BriefRu = "В 13-комнатном здании удерживают 4 мирных заложников. Зачистите комнаты в тесном бою и сохраните мирных жителей.",
                ObjectiveShortRu = "Ликвидировать боевиков и спасти заложников (потерь < 2)",
                MapKind = MissionMapKind.CqbRoom,
                ObjectiveKind = MissionObjectiveKind.HostageRescue,
                RecommendedLighting = 0,
                AllyCount = 7,
                EnemyCount = 10,
                TotalWaves = 1,
                HostageCount = 4,
                MaxCivilianLosses = 2,
                HoldTargetSec = 10f,
                CaptureRadiusM = 5.0f
            },
            new MissionDefinition
            {
                Id = "m04_night_checkpoint",
                Number = 4,
                TitleRu = "04. Ночной рейд на блокпост",
                MapNameRu = "Блокпост на шоссе (66×40 м, 10 комнат)",
                BriefRu = "Ночная вылазка на укреплённый дорожный блокпост с бетонными змейками, ДОТом и вышкой. Включайте фонарь (J), ЛЦУ (K) или ПНВ/FLIR!",
                ObjectiveShortRu = "Захватить караульный пункт ночью (20 с)",
                MapKind = MissionMapKind.HighwayCheckpoint,
                ObjectiveKind = MissionObjectiveKind.AssaultAndHold,
                RecommendedLighting = 2,
                AllyCount = 8,
                EnemyCount = 10,
                TotalWaves = 1,
                HoldTargetSec = 20f,
                CaptureRadiusM = 5.5f,
                GiveNightGearToAllies = true
            },
            new MissionDefinition
            {
                Id = "m05_hvt_crossroads",
                Number = 5,
                TitleRu = "05. Охота на командира (HVT)",
                MapNameRu = "Городской перекрёсток (66×46 м, 18 комнат)",
                BriefRu = "Вражеский офицер укрывается в квартале под охраной бойцов и снайперов на 2-м этаже. Устраните его (или возьмите живым на Y!) и уйдите к эвакуации.",
                ObjectiveShortRu = "Убить или взять в плен HVT + выход к эвакуации",
                MapKind = MissionMapKind.UrbanCrossroads,
                ObjectiveKind = MissionObjectiveKind.HvtElimination,
                RecommendedLighting = 0,
                AllyCount = 8,
                EnemyCount = 12,
                TotalWaves = 1,
                ExtractionRadiusM = 6.0f
            },
            new MissionDefinition
            {
                Id = "m06_hill_redoubt",
                Number = 6,
                TitleRu = "06. Штурм высоты-редута",
                MapNameRu = "Окопный редут (56×36 м)",
                BriefRu = "Прорвите окопы полного профиля и блиндажи, ворвитесь на центральный холм-редут и удержите высоту против контратаки.",
                ObjectiveShortRu = "Захватить и удержать центральный холм (25 с)",
                MapKind = MissionMapKind.TrenchRedoubt,
                ObjectiveKind = MissionObjectiveKind.AssaultAndHold,
                RecommendedLighting = 0,
                AllyCount = 12,
                EnemyCount = 12,
                TotalWaves = 2,
                WaveEnemyAdd = 6,
                HoldTargetSec = 25f,
                CaptureRadiusM = 5.2f
            },
            new MissionDefinition
            {
                Id = "m07_depot_sabotage",
                Number = 7,
                TitleRu = "07. Диверсия на складе БК",
                MapNameRu = "Склад / Промзона (62×44 м, 12 помещений)",
                BriefRu = "Проникните в ангар промзоны, заминируйте на [E] и подорвите 2 склада боеприпасов, затем прорвитесь в зону эвакуации.",
                ObjectiveShortRu = "Подорвать 2 склада БК ([E]) + эвакуация",
                MapKind = MissionMapKind.WarehouseDepot,
                ObjectiveKind = MissionObjectiveKind.DemolitionRaid,
                RecommendedLighting = 1,
                AllyCount = 7,
                EnemyCount = 11,
                TotalWaves = 1,
                DemolitionTargets = 2,
                ExtractionRadiusM = 6.0f,
                GiveNightGearToAllies = true
            },
            new MissionDefinition
            {
                Id = "m08_convoy_ambush",
                Number = 8,
                TitleRu = "08. Засада и эвакуация (CASEVAC)",
                MapNameRu = "Блокпост на шоссе (66×40 м, 10 комнат)",
                BriefRu = "Ваш конвой попал в засаду с обоих флангов! В центре дороги двое тяжелораненых — прикройте медиков и удержите точку эвакуации 45 с.",
                ObjectiveShortRu = "Сохранить раненых и удержать периметр (45 с)",
                MapKind = MissionMapKind.HighwayCheckpoint,
                ObjectiveKind = MissionObjectiveKind.AmbushCasevac,
                RecommendedLighting = 1,
                AllyCount = 8,
                EnemyCount = 14,
                TotalWaves = 1,
                WoundedVipCount = 2,
                HoldTargetSec = 45f,
                CaptureRadiusM = 7.5f
            },
            new MissionDefinition
            {
                Id = "m09_industrial_dom",
                Number = 9,
                TitleRu = "09. Промзона: 3 сектора",
                MapNameRu = "Склад / Промзона (62×44 м, 12 помещений)",
                BriefRu = "Встречный тактический бой с подкреплениями за 3 сектора промзоны: Западный док, Центральный ангар и Восточный офис.",
                ObjectiveShortRu = "Набрать 100 очков контроля 3 секторов",
                MapKind = MissionMapKind.WarehouseDepot,
                ObjectiveKind = MissionObjectiveKind.ThreeZoneDomination,
                RecommendedLighting = 0,
                AllyCount = 12,
                EnemyCount = 12,
                TotalWaves = 1,
                DominationScoreTarget = 100,
                CaptureRadiusM = 6.0f
            },
            new MissionDefinition
            {
                Id = "m10_last_stand",
                Number = 10,
                TitleRu = "10. Последний рубеж",
                MapNameRu = "Окопный редут (56×36 м)",
                BriefRu = "Массированный штурм окопного редута в сумерках: 10 защитников держат линию траншей и холм против 3 волн (8 → 10 → 12 врагов).",
                ObjectiveShortRu = "Выдержать 3 волны штурма на редуте",
                MapKind = MissionMapKind.TrenchRedoubt,
                ObjectiveKind = MissionObjectiveKind.WaveDefense,
                RecommendedLighting = 1,
                AllyCount = 10,
                EnemyCount = 8,
                TotalWaves = 3,
                WaveEnemyAdd = 2,
                HoldTargetSec = 28f,
                CaptureRadiusM = 5.2f,
                GiveDefenseBonus = true
            },
            new MissionDefinition
            {
                Id = "m11_armor_breakthrough",
                Number = 11,
                TitleRu = "11. Танковый прорыв",
                MapNameRu = "Блокпост на шоссе (66×40 м, 10 комнат)",
                BriefRu = "Прорвите укреплённый рубеж с поддержкой бронетехники и дымовых завес ([Alt+G]), подавите расчёты ПТ и захватите контрольный узел.",
                ObjectiveShortRu = "Прорвать оборону и удержать рубеж (30 с)",
                MapKind = MissionMapKind.HighwayCheckpoint,
                ObjectiveKind = MissionObjectiveKind.AssaultAndHold,
                RecommendedLighting = 0,
                AllyCount = 10,
                EnemyCount = 14,
                TotalWaves = 2,
                WaveEnemyAdd = 5,
                HoldTargetSec = 30f,
                CaptureRadiusM = 6.5f
            },
            new MissionDefinition
            {
                Id = "m12_minefield_clearance",
                Number = 12,
                TitleRu = "12. Минное поле / Сапёр",
                MapNameRu = "Окопный редут (56×36 м)",
                BriefRu = "Подходы к редуту прикрыты инженерными заграждениями и огнём. Разминируйте опасные участки ([G]), прикройтесь дымом и захватите высоту.",
                ObjectiveShortRu = "Пройти заграждения и захватить редут (25 с)",
                MapKind = MissionMapKind.TrenchRedoubt,
                ObjectiveKind = MissionObjectiveKind.AssaultAndHold,
                RecommendedLighting = 1,
                AllyCount = 9,
                EnemyCount = 11,
                TotalWaves = 1,
                HoldTargetSec = 25f,
                CaptureRadiusM = 5.5f
            },
            new MissionDefinition
            {
                Id = "m13_night_ew_ambush",
                Number = 13,
                TitleRu = "13. Ночная засада РЭБ",
                MapNameRu = "Склад / Промзона (62×44 м, 12 помещений)",
                BriefRu = "Ночная операция под прикрытием РЭБ и прожекторов: подавите вражеский гарнизон, уничтожьте 2 узла связи/БК ([E]) и выйдите на точку эвакуации.",
                ObjectiveShortRu = "Подорвать 2 узла ([E]) + ночная эвакуация",
                MapKind = MissionMapKind.WarehouseDepot,
                ObjectiveKind = MissionObjectiveKind.DemolitionRaid,
                RecommendedLighting = 2,
                AllyCount = 8,
                EnemyCount = 12,
                TotalWaves = 1,
                DemolitionTargets = 2,
                ExtractionRadiusM = 6.0f,
                GiveNightGearToAllies = true
            },
            new MissionDefinition
            {
                Id = "m14_checkpoint_defense",
                Number = 14,
                TitleRu = "14. Оборона блокпоста",
                MapNameRu = "Городской перекрёсток (66×46 м, 18 комнат)",
                BriefRu = "Укрепите перекрёсток мешками с песком ([Alt+U]), минами и турелью, и удержите блокпост против 3 нарастающих волн противника.",
                ObjectiveShortRu = "Выдержать 3 волны штурма блокпоста",
                MapKind = MissionMapKind.UrbanCrossroads,
                ObjectiveKind = MissionObjectiveKind.WaveDefense,
                RecommendedLighting = 0,
                AllyCount = 10,
                EnemyCount = 9,
                TotalWaves = 3,
                WaveEnemyAdd = 3,
                HoldTargetSec = 25f,
                CaptureRadiusM = 6.0f,
                GiveDefenseBonus = true
            },
            new MissionDefinition
            {
                Id = "m15_labyrinth_hunt",
                Number = 15,
                TitleRu = "15. Сердце лабиринта",
                MapNameRu = "Лабиринт (60×36 м, новый каждый раз)",
                BriefRu = "Противник рассредоточен по коридорам. Найдите путь к центру, захватите площадь с маяком и удержите её, когда с востока подойдёт подкрепление.",
                ObjectiveShortRu = "Захватить центр лабиринта и удержать его (30 с)",
                MapKind = MissionMapKind.Labyrinth,
                ObjectiveKind = MissionObjectiveKind.AssaultAndHold,
                RecommendedLighting = 1,
                AllyCount = 8,
                EnemyCount = 10,
                TotalWaves = 2,
                WaveEnemyAdd = 4,
                HoldTargetSec = 30f,
                CaptureRadiusM = 6.0f
            }
        };

        public static MissionDefinition FindById(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            for (int i = 0; i < All.Length; i++)
            {
                if (string.Equals(All[i].Id, id, StringComparison.OrdinalIgnoreCase))
                    return All[i];
            }
            return null;
        }

        public static MissionDefinition GetNext(string currentId)
        {
            for (int i = 0; i < All.Length; i++)
            {
                if (string.Equals(All[i].Id, currentId, StringComparison.OrdinalIgnoreCase))
                    return All[(i + 1) % All.Length];
            }
            return All[0];
        }

        public static string MapNameRuFor(MissionMapKind kind)
        {
            switch (kind)
            {
                case MissionMapKind.AssaultHouse: return "2-эт. особняк (58×44 м)";
                case MissionMapKind.HighwayCheckpoint: return "Блокпост на шоссе (66×40 м)";
                case MissionMapKind.UrbanCrossroads: return "Городской перекрёсток (66×46 м)";
                case MissionMapKind.WarehouseDepot: return "Склад / Промзона (62×44 м)";
                case MissionMapKind.TrenchRedoubt: return "Окопный редут (56×36 м)";
                case MissionMapKind.Labyrinth: return "Лабиринт (60×36 м)";
                default: return "Комплекс CQB (44×32 м)";
            }
        }

        public static MissionDefinition CreateEmptySandbox(MissionMapKind mapKind, int lighting = 0)
        {
            return new MissionDefinition
            {
                Id = "m00_empty_sandbox_" + mapKind.ToString().ToLowerInvariant(),
                Number = 0,
                TitleRu = "00. Пустая песочница — " + MapNameRuFor(mapKind),
                MapNameRu = MapNameRuFor(mapKind),
                BriefRu = "Полностью пустая карта без ботов. Нажми [O] чтобы спавнить кукол, заморозить всех кроме себя, отключить ИИ ботов, менять оружие, погоду и время.",
                ObjectiveShortRu = "Свободный полигон (0 ботов) • Меню [O]: заморозка, ИИ, спавн, арсенал",
                MapKind = mapKind,
                ObjectiveKind = MissionObjectiveKind.EmptySandbox,
                RecommendedLighting = lighting < 0 ? 0 : (lighting > 2 ? 2 : lighting),
                AllyCount = 1,
                EnemyCount = 0,
                TotalWaves = 1
            };
        }

        public static string LightingLabelRu(int mode)
        {
            if (mode == 1) return "Сумерки";
            if (mode == 2) return "Ночь";
            return "День";
        }
    }

    public static class MissionModel
    {
        /// <summary>Seconds of uncontested objective control that complete each wave in the campaign.</summary>
        public const float CampaignDefenseHoldSec = 60f;

        /// <summary>Existing opponents count toward the next wave budget; they must not accumulate without a limit.</summary>
        public static int CampaignDefenseReinforcements(int waveBudget, int remainingOpponents)
            => Math.Max(0, Math.Max(0, waveBudget) - Math.Max(0, remainingOpponents));

        public static MissionRuntimeState CreateInitialState(MissionDefinition def)
        {
            var st = new MissionRuntimeState
            {
                Status = MissionStatus.Active,
                CurrentWave = 1,
                NextWaveCountdownSec = 0f,
                StatusBannerRu = def != null ? def.TitleRu : "Миссия",
                ProgressLineRu = def != null ? def.ObjectiveShortRu : ""
            };
            return st;
        }

        private static float SanitizeNonNeg(float v, float fallback = 0f)
        {
            return (float.IsNaN(v) || float.IsInfinity(v) || v < 0f) ? fallback : v;
        }

        public static MissionRuntimeState Step(MissionDefinition def, MissionRuntimeState st, in MissionTickInput inp)
        {
            st.SpawnWaveRequested = false;
            st.WaveSpawnSize = 0;

            if (def == null || st.Status == MissionStatus.Victory || st.Status == MissionStatus.Defeat)
                return st;

            st.ElapsedSec = SanitizeNonNeg(st.ElapsedSec);
            st.HoldProgressSec = SanitizeNonNeg(st.HoldProgressSec);
            st.EnemyHoldSec = SanitizeNonNeg(st.EnemyHoldSec);
            st.NextWaveCountdownSec = SanitizeNonNeg(st.NextWaveCountdownSec);
            st.AlphaScore = SanitizeNonNeg(st.AlphaScore);
            st.BravoScore = SanitizeNonNeg(st.BravoScore);

            float dt = (inp.Dt > 0f && !float.IsNaN(inp.Dt) && !float.IsInfinity(inp.Dt)) ? SimMath.Clamp(inp.Dt, 0f, 2f) : 0f;
            st.ElapsedSec += dt;
            st.EnemiesRemainingAtCheck = Math.Max(0, inp.AliveEnemies);

            // Empty sandbox never auto-ends in victory/defeat
            if (def.ObjectiveKind == MissionObjectiveKind.EmptySandbox)
            {
                int bots = Math.Max(0, inp.AliveEnemies) + Math.Max(0, inp.AliveAllies - 1);
                st.StatusBannerRu = def.TitleRu;
                st.ProgressLineRu = $"Песочница • Живых ботов: {bots} • [O] — заморозка, ИИ «куклы», спавн, арсенал";
                return st;
            }

            // Universal wipeout defeat check (after 3s grace for initial spawn settling)
            if (st.ElapsedSec >= 3.0f && inp.AliveAllies <= 0)
            {
                st.Status = MissionStatus.Defeat;
                st.ResultReasonRu = "Весь ваш отряд выведен из строя";
                st.StatusBannerRu = "ПОРАЖЕНИЕ — ОТРЯД ПОГИБ";
                st.ProgressLineRu = st.ResultReasonRu;
                return st;
            }

            switch (def.ObjectiveKind)
            {
                case MissionObjectiveKind.AssaultAndHold:
                    StepAssaultAndHold(def, ref st, in inp, dt);
                    break;
                case MissionObjectiveKind.WaveDefense:
                    StepWaveDefense(def, ref st, in inp, dt);
                    break;
                case MissionObjectiveKind.HostageRescue:
                    StepHostageRescue(def, ref st, in inp, dt);
                    break;
                case MissionObjectiveKind.HvtElimination:
                    StepHvtElimination(def, ref st, in inp, dt);
                    break;
                case MissionObjectiveKind.DemolitionRaid:
                    StepDemolitionRaid(def, ref st, in inp, dt);
                    break;
                case MissionObjectiveKind.AmbushCasevac:
                    StepAmbushCasevac(def, ref st, in inp, dt);
                    break;
                case MissionObjectiveKind.ThreeZoneDomination:
                    StepThreeZoneDomination(def, ref st, in inp, dt);
                    break;
            }

            if (st.Status == MissionStatus.Active)
                MissionTactics.Advance(def, ref st, in inp);
            return st;
        }

        private static void StepAssaultAndHold(MissionDefinition def, ref MissionRuntimeState st, in MissionTickInput inp, float dt)
        {
            float targetSec = Math.Max(5f, SanitizeNonNeg(def.HoldTargetSec, 20f));
            bool alliesControl = inp.AlliesInPrimaryZone > 0 && inp.AlliesInPrimaryZone > inp.EnemiesInPrimaryZone;
            bool contested = inp.AlliesInPrimaryZone > 0 && inp.EnemiesInPrimaryZone > 0 && inp.AlliesInPrimaryZone <= inp.EnemiesInPrimaryZone;

            // Optional counterattack wave at 45% capture progress
            if (def.TotalWaves > 1 && st.CurrentWave < def.TotalWaves && st.HoldProgressSec >= targetSec * 0.45f)
            {
                st.CurrentWave++;
                st.SpawnWaveRequested = true;
                st.WaveSpawnSize = Math.Max(4, def.WaveEnemyAdd);
            }

            if (alliesControl)
            {
                float speed = inp.AliveEnemies <= 0 ? 2.5f : 1.0f;
                st.HoldProgressSec = Math.Min(targetSec, st.HoldProgressSec + dt * speed);
            }
            else if (!contested && st.HoldProgressSec > 0f && inp.EnemiesInPrimaryZone > 0)
            {
                st.HoldProgressSec = Math.Max(0f, st.HoldProgressSec - dt * 0.45f);
            }

            if (st.HoldProgressSec >= targetSec)
            {
                st.PrimaryComplete = true;
                st.Status = MissionStatus.Victory;
                st.ResultReasonRu = $"Ключевая позиция захвачена и удержана за {FormatTime(st.ElapsedSec)}!";
                st.StatusBannerRu = "ПОБЕДА — ОБЪЕКТ ЗАХВАЧЕН!";
                st.ProgressLineRu = st.ResultReasonRu;
                return;
            }

            string zoneState = alliesControl ? "ЗАХВАТ ИДЁТ" : (contested ? "ОСПАРИВАЕТСЯ" : "ВОЙДИТЕ В ЗОНУ");
            st.StatusBannerRu = $"{def.TitleRu}  |  {zoneState}";
            st.ProgressLineRu = $"Удержание цели: {st.HoldProgressSec:0}/{targetSec:0} с  •  Союзники: {inp.AliveAllies}  •  Враги: {inp.AliveEnemies}";
        }

        private static void StepWaveDefense(MissionDefinition def, ref MissionRuntimeState st, in MissionTickInput inp, float dt)
        {
            int totalWaves = Math.Max(1, def.TotalWaves);
            float enemyCapSec = Math.Max(15f, SanitizeNonNeg(def.HoldTargetSec, 25f));

            bool enemiesCapturing = inp.EnemiesInPrimaryZone > 0 && inp.AlliesInPrimaryZone == 0;
            if (enemiesCapturing)
            {
                st.EnemyHoldSec += dt;
                if (st.EnemyHoldSec >= enemyCapSec)
                {
                    st.Status = MissionStatus.Defeat;
                    st.ResultReasonRu = "Противник захватил и удержал обороняемую позицию!";
                    st.StatusBannerRu = "ПОРАЖЕНИЕ — ПОЗИЦИЯ СДАНА";
                    st.ProgressLineRu = st.ResultReasonRu;
                    return;
                }
            }
            else if (st.EnemyHoldSec > 0f)
            {
                st.EnemyHoldSec = Math.Max(0f, st.EnemyHoldSec - dt * 1.2f);
            }

            // Campaign waves can also be completed by controlling the objective: a distant or stuck
            // opponent should not hold the entire operation hostage. Standalone missions keep their rules.
            bool zoneControlled = inp.AlliesInPrimaryZone > 0 && inp.EnemiesInPrimaryZone <= 0;
            if (def.IsCampaign && st.NextWaveCountdownSec <= 0f)
            {
                if (zoneControlled)
                    st.HoldProgressSec = Math.Min(CampaignDefenseHoldSec, st.HoldProgressSec + dt);
                else if (enemiesCapturing)
                    st.HoldProgressSec = Math.Max(0f, st.HoldProgressSec - dt);
            }

            bool heldObjective = def.IsCampaign && st.HoldProgressSec >= CampaignDefenseHoldSec;
            bool waveComplete = inp.AliveEnemies <= 0 || heldObjective ||
                (def.IsCampaign && st.NextWaveCountdownSec > 0f);
            // Once a campaign wave was completed, the break cannot be paused by a stray opponent.
            // Losing the position or the squad still takes precedence over completing a wave.
            if (st.ElapsedSec >= 5f && waveComplete)
            {
                if (st.CurrentWave >= totalWaves)
                {
                    st.PrimaryComplete = true;
                    st.Status = MissionStatus.Victory;
                    st.ResultReasonRu = def.IsCampaign
                        ? $"Позиция удержана: завершены все {totalWaves} волны за {FormatTime(st.ElapsedSec)}!"
                        : $"Все {totalWaves} волны штурма отбиты за {FormatTime(st.ElapsedSec)}!";
                    st.StatusBannerRu = "ПОБЕДА — ОБОРОНА ВЫСТОЯЛА!";
                    st.ProgressLineRu = st.ResultReasonRu;
                    return;
                }

                if (st.NextWaveCountdownSec <= 0f)
                {
                    st.NextWaveCountdownSec = 8.0f;
                }
                else
                {
                    st.NextWaveCountdownSec -= dt;
                    if (st.NextWaveCountdownSec <= 0f)
                    {
                        st.NextWaveCountdownSec = 0f;
                        st.CurrentWave++;
                        st.HoldProgressSec = 0f;
                        st.SpawnWaveRequested = true;
                        st.WaveSpawnSize = def.EnemyCount + (st.CurrentWave - 1) * Math.Max(1, def.WaveEnemyAdd);
                    }
                }
            }

            string warn = st.EnemyHoldSec > 1f ? $"  ⚠ ВРАГ В ЗОНЕ ({st.EnemyHoldSec:0}/{enemyCapSec:0}с)" : "";
            string waveInfo = st.NextWaveCountdownSec > 0.1f
                ? $"Волна {st.CurrentWave}/{totalWaves} отбита — следующая через {st.NextWaveCountdownSec:0} с"
                : $"Волна {st.CurrentWave}/{totalWaves}  •  Врагов: {inp.AliveEnemies}  •  Защитников: {inp.AliveAllies}{warn}";
            st.StatusBannerRu = $"{def.TitleRu}  |  ВОЛНА {st.CurrentWave}/{totalWaves}";
            if (def.IsCampaign && st.NextWaveCountdownSec <= 0.1f)
            {
                string holdState = zoneControlled ? "Удержание" : "Пауза удержания";
                waveInfo = $"Волна {st.CurrentWave}/{totalWaves}  •  {holdState} {st.HoldProgressSec:0}/{CampaignDefenseHoldSec:0} с  •  Враги: {inp.AliveEnemies}  •  Свои: {inp.AliveAllies}{warn}";
            }
            st.ProgressLineRu = waveInfo;
        }

        private static void StepHostageRescue(MissionDefinition def, ref MissionRuntimeState st, in MissionTickInput inp, float dt)
        {
            int maxLosses = Math.Max(1, def.MaxCivilianLosses);
            if (inp.DeadHostages >= maxLosses || (st.ElapsedSec >= 3f && inp.AliveHostages <= 0))
            {
                st.Status = MissionStatus.Defeat;
                st.ResultReasonRu = inp.DeadHostages >= maxLosses
                    ? $"Погибло слишком много мирных заложников ({inp.DeadHostages}/{def.HostageCount})!"
                    : "Не удалось найти выживших заложников";
                st.StatusBannerRu = "ПОРАЖЕНИЕ — ПОТЕРИ СРЕДИ ЗАЛОЖНИКОВ";
                st.ProgressLineRu = st.ResultReasonRu;
                return;
            }

            if (st.ElapsedSec >= 5f && inp.AliveEnemies <= 0)
            {
                st.PrimaryComplete = true;
                st.HoldProgressSec += dt;
                if (st.HoldProgressSec >= 3.0f)
                {
                    st.Status = MissionStatus.Victory;
                    st.ResultReasonRu = $"Здание зачищено! Спасено заложников: {inp.AliveHostages}/{def.HostageCount} ({FormatTime(st.ElapsedSec)})";
                    st.StatusBannerRu = "ПОБЕДА — ЗАЛОЖНИКИ СПАСЕНЫ!";
                    st.ProgressLineRu = st.ResultReasonRu;
                    return;
                }
            }

            st.StatusBannerRu = $"{def.TitleRu}  |  ЗАЛОЖНИКИ: {inp.AliveHostages}/{def.HostageCount}";
            st.ProgressLineRu = st.PrimaryComplete
                ? $"Боевики нейтрализованы — закрепление периметра ({st.HoldProgressSec:0}/3 с)"
                : $"Боевиков осталось: {inp.AliveEnemies}  •  Потерь мирных: {inp.DeadHostages} (макс < {maxLosses})  •  Бойцов: {inp.AliveAllies}";
        }

        private static void StepHvtElimination(MissionDefinition def, ref MissionRuntimeState st, in MissionTickInput inp, float dt)
        {
            bool hvtDone = !inp.HvtAlive || inp.HvtCaptured;
            if (hvtDone && !st.PrimaryComplete)
            {
                st.PrimaryComplete = true;
                st.HvtCapturedAliveBonus = inp.HvtCaptured;
            }

            if (st.PrimaryComplete)
            {
                bool extracted = AtExtraction(in inp);
                if (extracted)
                {
                    st.HoldProgressSec += dt;
                    if (st.HoldProgressSec >= 3.0f)
                    {
                        st.Status = MissionStatus.Victory;
                        string bonus = st.HvtCapturedAliveBonus ? " [БОНУС: ВЗЯТ ЖИВЫМ В ПЛЕН!]" : "";
                        st.ResultReasonRu = $"Цель HVT нейтрализована, отряд эвакуирован ({FormatTime(st.ElapsedSec)})!{bonus}";
                        st.StatusBannerRu = "ПОБЕДА — ЦЕЛЬ HVT ВЫПОЛНЕНА!";
                        st.ProgressLineRu = st.ResultReasonRu;
                        return;
                    }
                }
                else st.HoldProgressSec = 0f;

                st.StatusBannerRu = $"{def.TitleRu}  |  ЭВАКУАЦИЯ К ЗЕЛЁНОМУ МАЯКУ";
                st.ProgressLineRu = $"HVT {(st.HvtCapturedAliveBonus ? "В ПЛЕНУ!" : "ЛИКВИДИРОВАН!")}  •  Отходите в зону эвакуации ({st.HoldProgressSec:0}/3 с)  •  Врагов: {inp.AliveEnemies}";
                return;
            }

            st.StatusBannerRu = $"{def.TitleRu}  |  НАЙТИ КОМАНДИРА (HVT)";
            st.ProgressLineRu = $"Цель: Командир (красный маяк; можно взять живым на Y!)  •  Охрана: {inp.AliveEnemies}  •  Отряд: {inp.AliveAllies}";
        }

        private static bool AtExtraction(in MissionTickInput inp) => inp.PlayerInExtractZone ||
            inp.AlliesInExtractZone >= (inp.AliveAllies <= 1 || inp.AliveEnemies <= 0 ? 1 : 2);

        private static void StepDemolitionRaid(MissionDefinition def, ref MissionRuntimeState st, in MissionTickInput inp, float dt)
        {
            int req = Math.Max(1, def.DemolitionTargets);
            string targets = def.Number == 13 ? "Узлы связи" : "Склады БК";
            if (inp.TargetsDestroyed >= req)
            {
                st.PrimaryComplete = true;
            }

            if (st.PrimaryComplete)
            {
                bool extracted = AtExtraction(in inp);
                if (extracted)
                {
                    st.HoldProgressSec += dt;
                    if (st.HoldProgressSec >= 3.0f)
                    {
                        st.Status = MissionStatus.Victory;
                        st.ResultReasonRu = $"{targets} уничтожены, группа эвакуирована ({FormatTime(st.ElapsedSec)})!";
                        st.StatusBannerRu = "ПОБЕДА — ДИВЕРСИЯ УСПЕШНА!";
                        st.ProgressLineRu = st.ResultReasonRu;
                        return;
                    }
                }
                else st.HoldProgressSec = 0f;
                st.StatusBannerRu = $"{def.TitleRu}  |  ЭВАКУАЦИЯ";
                st.ProgressLineRu = $"{targets}: {inp.TargetsDestroyed}/{req}  •  Отходите к зелёному маяку ({st.HoldProgressSec:0}/3 с)";
                return;
            }

            st.StatusBannerRu = $"{def.TitleRu}  |  {targets}: {inp.TargetsDestroyed}/{req}";
            st.ProgressLineRu = $"У жёлтого маяка нажмите [E] (взрыв через 5 с)  •  Охрана: {inp.AliveEnemies}  •  Отряд: {inp.AliveAllies}";
        }

        private static void StepAmbushCasevac(MissionDefinition def, ref MissionRuntimeState st, in MissionTickInput inp, float dt)
        {
            float targetSec = Math.Max(15f, SanitizeNonNeg(def.HoldTargetSec, 45f));
            if (st.ElapsedSec >= 3.0f && def.WoundedVipCount > 0 && inp.AliveWoundedVips <= 0)
            {
                st.Status = MissionStatus.Defeat;
                st.ResultReasonRu = "Оба тяжелораненых бойца погибли до эвакуации!";
                st.StatusBannerRu = "ПОРАЖЕНИЕ — РАНЕНЫЕ ПОГИБЛИ";
                st.ProgressLineRu = st.ResultReasonRu;
                return;
            }

            bool perimeterHeld = inp.AlliesInPrimaryZone > 0 && inp.AlliesInPrimaryZone >= inp.EnemiesInPrimaryZone;
            if (perimeterHeld)
            {
                float speed = inp.AliveEnemies <= 0 ? 3.0f : 1.0f;
                st.HoldProgressSec = Math.Min(targetSec, st.HoldProgressSec + dt * speed);
            }

            if (st.HoldProgressSec >= targetSec)
            {
                st.PrimaryComplete = true;
                st.Status = MissionStatus.Victory;
                st.ResultReasonRu = $"Засада отбита! Эвакуировано раненых: {inp.AliveWoundedVips}/{def.WoundedVipCount} ({FormatTime(st.ElapsedSec)})";
                st.StatusBannerRu = "ПОБЕДА — ЭВАКУАЦИЯ ЗАВЕРШЕНА!";
                st.ProgressLineRu = st.ResultReasonRu;
                return;
            }

            st.StatusBannerRu = $"{def.TitleRu}  |  ЭВАКУАЦИЯ: {st.HoldProgressSec:0}/{targetSec:0} с";
            st.ProgressLineRu = $"Живых раненых: {inp.AliveWoundedVips}/{def.WoundedVipCount} (стабил.: {inp.StabilizedVips})  •  Врагов: {inp.AliveEnemies}  •  Бойцов: {inp.AliveAllies}";
        }

        private static void StepThreeZoneDomination(MissionDefinition def, ref MissionRuntimeState st, in MissionTickInput inp, float dt)
        {
            int targetScore = Math.Max(50, def.DominationScoreTarget);
            int alphaZones = (inp.Zone0Owner == 0 ? 1 : 0) + (inp.Zone1Owner == 0 ? 1 : 0) + (inp.Zone2Owner == 0 ? 1 : 0);
            int bravoZones = (inp.Zone0Owner == 1 ? 1 : 0) + (inp.Zone1Owner == 1 ? 1 : 0) + (inp.Zone2Owner == 1 ? 1 : 0);

            // Points accrue proportionally to held sectors (1 sector = 0.8/s, 2 = 1.9/s, 3 = 3.5/s)
            float alphaRate = alphaZones == 3 ? 3.5f : (alphaZones == 2 ? 1.9f : (alphaZones == 1 ? 0.8f : 0f));
            float bravoRate = bravoZones == 3 ? 3.5f : (bravoZones == 2 ? 1.9f : (bravoZones == 1 ? 0.8f : 0f));
            st.AlphaScore = Math.Min(targetScore, st.AlphaScore + alphaRate * dt);
            st.BravoScore = Math.Min(targetScore, st.BravoScore + bravoRate * dt);

            if (st.AlphaScore >= targetScore)
            {
                st.PrimaryComplete = true;
                st.Status = MissionStatus.Victory;
                st.ResultReasonRu = $"Промзона под контролем Альфы ({st.AlphaScore:0} : {st.BravoScore:0}) за {FormatTime(st.ElapsedSec)}!";
                st.StatusBannerRu = "ПОБЕДА — СЕКТОРА ЗАХВАЧЕНЫ!";
                st.ProgressLineRu = st.ResultReasonRu;
                return;
            }
            if (st.BravoScore >= targetScore)
            {
                st.Status = MissionStatus.Defeat;
                st.ResultReasonRu = $"Противник набрал {targetScore} очков контроля ({st.AlphaScore:0} : {st.BravoScore:0})!";
                st.StatusBannerRu = "ПОРАЖЕНИЕ — ПРОМЗОНА ПОТЕРЯНА";
                st.ProgressLineRu = st.ResultReasonRu;
                return;
            }

            string z0 = ZoneTag(inp.Zone0Owner);
            string z1 = ZoneTag(inp.Zone1Owner);
            string z2 = ZoneTag(inp.Zone2Owner);
            st.StatusBannerRu = $"{def.TitleRu}  |  АЛЬФА {st.AlphaScore:0} : {st.BravoScore:0} БРАВО (до {targetScore})";
            st.ProgressLineRu = $"Сектора [A:{z0}] [B:{z1}] [C:{z2}]  •  Альфа: {inp.AliveAllies}  •  Браво: {inp.AliveEnemies}";
        }

        private static string ZoneTag(int owner) => owner == 0 ? "А" : (owner == 1 ? "Б" : "—");

        /// <summary>
        /// Computes a fair reinforcement wave size with anti-snowball damping:
        /// shrinks the wave when the player squad has already suffered heavy losses
        /// and scales mildly up only when the squad is healthy and dominating.
        /// </summary>
        public static int ComputeBalancedWaveSize(
            int baseEnemyCount,
            int currentWave,
            int waveEnemyAdd,
            int aliveAllies,
            int initialAllies,
            float playerMomentum01 = 0.5f)
        {
            int safeBase = Math.Max(1, baseEnemyCount);
            int safeWave = Math.Max(1, currentWave);
            int safeAdd = Math.Max(0, waveEnemyAdd);
            int safeInitAllies = Math.Max(1, initialAllies);
            int safeAliveAllies = Math.Max(0, Math.Min(safeInitAllies * 2, aliveAllies));

            float momentum = (float.IsNaN(playerMomentum01) || float.IsInfinity(playerMomentum01))
                ? 0.5f : SimMath.Clamp01(playerMomentum01);

            float rawWave = safeBase + (safeWave - 1) * safeAdd;
            float allyRatio = SimMath.Clamp01((float)safeAliveAllies / safeInitAllies);

            // Anti-snowball factor: 0.62x when squad is down to <=25%, ~1.0x at full strength, up to 1.18x when dominating
            float antiSnowball = SimMath.Lerp(0.62f, 1.0f, allyRatio) * SimMath.Lerp(0.90f, 1.18f, momentum);
            int balanced = (int)Math.Round(rawWave * antiSnowball);

            int minWave = Math.Max(2, (int)Math.Ceiling(safeBase * 0.45f));
            int maxWave = Math.Max(minWave, (int)Math.Ceiling(rawWave * 1.25f));
            if (balanced < minWave) balanced = minWave;
            if (balanced > maxWave) balanced = maxWave;
            return balanced;
        }

        /// <summary>
        /// Selects a context-appropriate dynamic secondary objective for a mission definition.
        /// </summary>
        public static SecondaryObjectiveKind SelectSecondaryObjective(MissionDefinition def)
        {
            if (def == null || def.ObjectiveKind == MissionObjectiveKind.EmptySandbox)
                return SecondaryObjectiveKind.None;

            switch (def.ObjectiveKind)
            {
                case MissionObjectiveKind.AssaultAndHold:
                    return def.MapKind == MissionMapKind.AssaultHouse || def.MapKind == MissionMapKind.UrbanCrossroads
                        ? SecondaryObjectiveKind.SecureIntel
                        : SecondaryObjectiveKind.HoldSideSector;
                case MissionObjectiveKind.WaveDefense:
                    return SecondaryObjectiveKind.HoldSideSector;
                case MissionObjectiveKind.HostageRescue:
                    return SecondaryObjectiveKind.CapturePrisoner;
                case MissionObjectiveKind.AmbushCasevac:
                    return SecondaryObjectiveKind.EvacuateWounded;
                case MissionObjectiveKind.DemolitionRaid:
                case MissionObjectiveKind.HvtElimination:
                    return SecondaryObjectiveKind.SecureIntel;
                default:
                    return SecondaryObjectiveKind.EvacuateWounded;
            }
        }

        /// <summary>
        /// Pure progression step for a dynamic secondary objective (wounded evac, intel capture,
        /// side sector hold, or prisoner capture) with full NaN/Infinity guards.
        /// </summary>
        public static SecondaryObjectiveState StepSecondaryObjective(
            SecondaryObjectiveState state,
            float dt,
            bool conditionActive,
            bool failedCondition,
            float requiredDurationSec = 10f)
        {
            if (state.Kind == SecondaryObjectiveKind.None || state.Completed || state.Failed)
                return state;

            float safeDt = (float.IsNaN(dt) || float.IsInfinity(dt) || dt < 0f) ? 0f : SimMath.Clamp(dt, 0f, 2f);
            float safeReq = (float.IsNaN(requiredDurationSec) || float.IsInfinity(requiredDurationSec) || requiredDurationSec <= 0.5f)
                ? 10f : requiredDurationSec;
            float safeProg = (float.IsNaN(state.Progress01) || float.IsInfinity(state.Progress01))
                ? 0f : SimMath.Clamp01(state.Progress01);

            if (failedCondition)
            {
                state.Failed = true;
                state.Progress01 = safeProg;
                state.BonusXp = 0;
                state.StatusRu = "Вторичная цель провалена";
                return state;
            }

            if (conditionActive)
            {
                safeProg = SimMath.Clamp01(safeProg + safeDt / safeReq);
            }

            state.Progress01 = safeProg;
            if (safeProg >= 1f)
            {
                state.Completed = true;
                state.BonusXp = state.Kind == SecondaryObjectiveKind.CapturePrisoner ? 45 : 35;
                state.StatusRu = "Вторичная цель выполнена";
            }
            else
            {
                state.StatusRu = $"Вторичная цель: {(int)Math.Round(safeProg * 100f)}%";
            }
            return state;
        }

        public static string FormatTime(float sec)
        {
            if (float.IsNaN(sec) || float.IsInfinity(sec)) sec = 0f;
            sec = SimMath.Sanitize(sec);
            int s = Math.Max(0, (int)sec);
            return $"{s / 60:00}:{s % 60:00}";
        }
    }
}
