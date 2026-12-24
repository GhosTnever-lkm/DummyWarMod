using System;
using System.Collections.Generic;

namespace DummyWarMod.Simulation
{
    public enum RadialContextKind
    {
        None = 0,
        Prisoner = 1,
        ArmedEnemy = 2,
        Ally = 3,
        Vehicle = 4,
        GroundWeapon = 5,
        Environment = 6,
        Door = 7,
        HostileVehicle = 8
    }

    public enum RadialSubmenuKind
    {
        None = 0,
        SurrenderDialogue = 1
    }

    public enum RadialLanguage
    {
        Ru = 0,
        En = 1
    }

    public enum RadialAccentKind
    {
        Neutral = 0,
        Good = 1,
        Warn = 2,
        Danger = 3,
        Info = 4
    }

    public enum RadialActionId
    {
        None = 0,

        // Prisoner (Captive)
        PowFollow = 10,
        PowKneel = 11,
        PowProne = 12,
        PowDisarm = 13,
        PowToRear = 14,
        PowRelease = 15,
        PowInterrogate = 16,
        PowBindHands = 17,
        PowBandage = 18,
        PowGroupAllKneel = 19,
        PowGroupAllFollow = 70,

        // Armed Enemy & Surrender Dialogue Submenu
        EnemyDemandSurrender = 20,
        EnemySuppressOrder = 21,
        EnemyFlankOrder = 22,
        EnemyThrowFlash = 23,
        EnemyMortarStrike = 24,
        EnemyOpenSurrenderSubmenu = 25,
        SurrenderDropWeapon = 26,
        SurrenderWarningShot = 27,
        SurrenderPromiseMercy = 28,
        SubmenuBack = 29,

        // Ally (Individual / Fireteam + Squad Page 2)
        AllyFollow = 30,
        AllyHold = 31,
        AllyTreat = 32,
        AllySuppress = 33,
        AllyFlank = 34,
        AllyFreeRoam = 35,
        AllyDragBody = 36,
        AllyUnitFollow = 37,
        AllyUnitHold = 38,
        AllyUnitSuppress = 39,

        // Vehicle
        VehEnterDriver = 40,
        VehEnterOrExit = 41,
        VehUnstick = 42,
        VehSquadHold = 43,

        // Ground Weapon / Loot
        WpnPickup = 50,
        WpnScavengeAmmo = 51,
        WpnDropHeld = 52,
        WpnWorkbench = 53,

        // Environment / General Tactical / Self / Common
        EnvSquadFollow = 60,
        EnvSquadHold = 61,
        EnvSquadSuppress = 62,
        EnvSelfBandage = 63,
        EnvCallMedic = 64,
        EnvDropWeapon = 65,
        EnvCycleAmmo = 66,
        EnvRadioFlare = 67,
        EnvCycleWeather = 68,
        EnvBreachDoor = 69,
        EnvBlindShoutSurrender = 71,
        CommonPingTarget = 72,
        ToggleNextPage = 73,

        // Door context
        DoorOpenToggle = 80,
        DoorBreachKick = 81,
        DoorPeekCheck = 82,
        DoorOrderBreach = 83,

        // Extended Enemy & Hostile Vehicle actions (v3)
        EnemyFocusFire = 90,
        EnemySmokeScreen = 91,
        EnemyReconScan = 92,
        EnemyAirSupport = 93,
        EnemyLaunchFpv = 94,
        SwitchToEnvironment = 95
    }

    public struct RadialSectorDef
    {
        public RadialActionId ActionId;
        public string Icon;
        public string Label;
        public string Hint;
        public RadialAccentKind Accent;
        public bool Enabled;
        public bool RequiresHoldConfirm;
        public float HoldDurationSec;
    }

    public struct RadialContextState
    {
        public RadialContextKind Kind;
        public RadialSubmenuKind Submenu;
        public RadialLanguage Language;
        public int PageIndex; // 0 = Page 1, 1 = Page 2
        public bool TargetWounded;
        public bool TargetDisarmed;
        public bool TargetBound;
        public bool TargetInterrogated;
        public bool TargetTreated;
        public bool TargetArmed;
        public int NearbyPrisonerCount;
        public bool PlayerInVehicle;
        public bool VehicleFlipped;
        public bool PlayerArmed;
        public bool PlayerHasAmmo;
        public bool CanScavengeAmmo;
        public bool HasFlashbang;
        public bool PlayerWounded;
        public bool DoorIsOpen;
        public float TargetDistanceM;
        public bool TargetInVehicle;
    }

    public struct RadialReleaseResult
    {
        public RadialActionId ActionId;
        public bool WasQuickTap;
        public bool WasFlick;
    }

    /// <summary>
    /// Pure-logic model for the Contextual Radial Interaction System (Hold/Tap/Flick Y).
    /// Handles angle-prioritized LOS target scoring, stable 6-slot layouts with Page 2 &amp; submenus,
    /// RU/EN localization, flick gesture &amp; quick-tap resolution, hold-confirmation flags, and safe slow-mo.
    /// Zero UnityEngine dependencies so it is 100% unit-testable.
    /// </summary>
    public static class RadialInteractionModel
    {
        public const float DefaultDeadzonePx = 30f;
        public const float MaxVirtualCursorRadiusPx = 155f;
        public const float QuickTapMaxDurationSec = 0.19f;
        public const float QuickTapMaxMovePx = 22f;
        public const float FlickMaxDurationSec = 0.24f;
        public const float FlickMinDisplacementPx = 30f;
        public const float HoldConfirmDurationSec = 0.85f;
        public const float MinSlowMoScale = 0.05f;
        public const float MaxSlowMoScale = 1.00f;

        public const float ActorAngleWeight = 1.65f;
        public const float ActorDistanceWeight = 0.35f;
        public const float MaxSurrenderDemandDistM = 26f;
        public const float MaxHostileTargetDistM = 100f;
        public const float MaxAllyTargetDistM = 32f;

        public static bool IsSurrenderInRange(float distanceM)
        {
            if (float.IsNaN(distanceM) || float.IsInfinity(distanceM)) return false;
            if (distanceM <= 0f) return true;
            return distanceM <= MaxSurrenderDemandDistM;
        }

        public static float ComputeActorConeDeg(float distanceM, bool isHostile)
        {
            float d = SimMath.Clamp(SimMath.Sanitize(distanceM), 0f, MaxHostileTargetDistM);
            if (d <= 8f) return isHostile ? 28f : 25f;
            if (d <= 28f)
            {
                float t = (d - 8f) / 20f;
                return isHostile ? (28f - 8f * t) : (25f - 7f * t);
            }
            float tFar = SimMath.Clamp((d - 28f) / 72f, 0f, 1f);
            return isHostile ? (20f - 10f * tFar) : (18f - 8f * tFar);
        }

        private static string L(RadialLanguage lang, string ru, string en)
        {
            return lang == RadialLanguage.En ? en : ru;
        }

        public static RadialLanguage ParseLanguage(string code)
        {
            if (!string.IsNullOrEmpty(code) && code.Trim().StartsWith("en", StringComparison.OrdinalIgnoreCase))
                return RadialLanguage.En;
            return RadialLanguage.Ru;
        }

        /// <summary>
        /// Scores a visible candidate inside the aim cone (lower = better).
        /// Strongly weights angle to screen center so the player always picks whoever they actually aim at!
        /// </summary>
        public static float ScoreTargetCandidate(float angleDeg, float distanceM, bool isPrisoner, bool isDoor = false)
        {
            float ang = SimMath.Clamp(SimMath.Sanitize(angleDeg), 0f, 180f);
            float dist = SimMath.Clamp(SimMath.Sanitize(distanceM), 0f, 10000f);
            float score = ang * ActorAngleWeight + dist * ActorDistanceWeight;
            if (isPrisoner) score -= 1.8f;
            if (isDoor) score -= 0.9f;
            return (float.IsNaN(score) || float.IsInfinity(score)) ? 10000f : score;
        }

        /// <summary>
        /// Bounds-checked candidate scoring; returns PositiveInfinity when angle/distance are NaN/Inf or outside limits.
        /// </summary>
        public static float ScoreTargetCandidateSafe(
            float angleDeg,
            float distanceM,
            float maxAngleDeg,
            float maxDistanceM,
            bool isPrisoner,
            bool isDoor = false)
        {
            if (float.IsNaN(angleDeg) || float.IsInfinity(angleDeg)
                || float.IsNaN(distanceM) || float.IsInfinity(distanceM)
                || float.IsNaN(maxAngleDeg) || float.IsInfinity(maxAngleDeg)
                || float.IsNaN(maxDistanceM) || float.IsInfinity(maxDistanceM))
            {
                return float.PositiveInfinity;
            }
            if (angleDeg < 0f || angleDeg > maxAngleDeg || distanceM < 0f || distanceM > maxDistanceM)
            {
                return float.PositiveInfinity;
            }
            return ScoreTargetCandidate(angleDeg, distanceM, isPrisoner, isDoor);
        }

        /// <summary>
        /// Extended scoring for v3 reticle-first targeting:
        /// - Direct reticle raycast hits always dominate (even at 65m vs nearby door/weapon)
        /// - Distant hostile distance term is compressed so aimed enemies never lose to side clutter
        /// - Ground weapons receive a small penalty so dropped guns never steal focus from aimed soldiers
        /// </summary>
        public static float ScoreTargetCandidateEx(
            float angleDeg,
            float distanceM,
            float maxAngleDeg,
            float maxDistanceM,
            RadialContextKind kind,
            bool isDirectReticleHit)
        {
            if (float.IsNaN(angleDeg) || float.IsInfinity(angleDeg)
                || float.IsNaN(distanceM) || float.IsInfinity(distanceM)
                || float.IsNaN(maxAngleDeg) || float.IsInfinity(maxAngleDeg)
                || float.IsNaN(maxDistanceM) || float.IsInfinity(maxDistanceM))
            {
                return float.PositiveInfinity;
            }
            if (distanceM < 0f || distanceM > maxDistanceM)
                return float.PositiveInfinity;
            if (!isDirectReticleHit && (angleDeg < 0f || angleDeg > maxAngleDeg))
                return float.PositiveInfinity;

            float effDist = distanceM;
            if ((kind == RadialContextKind.ArmedEnemy || kind == RadialContextKind.HostileVehicle) && effDist > 24f)
            {
                effDist = 24f + (effDist - 24f) * 0.14f;
            }

            float ang = SimMath.Clamp(angleDeg, 0f, 180f);
            float score = ang * ActorAngleWeight + effDist * ActorDistanceWeight;
            if (kind == RadialContextKind.Prisoner) score -= 1.8f;
            else if (kind == RadialContextKind.GroundWeapon) score += 1.2f;
            else if (kind == RadialContextKind.Door && isDirectReticleHit) score -= 0.9f;

            if (isDirectReticleHit)
            {
                score -= 12.0f;
                if (kind == RadialContextKind.ArmedEnemy || kind == RadialContextKind.Prisoner || kind == RadialContextKind.HostileVehicle)
                    score -= 2.0f;
            }
            return (float.IsNaN(score) || float.IsInfinity(score)) ? float.PositiveInfinity : score;
        }

        public static string ContextBadgeRu(RadialContextKind kind)
        {
            return ContextBadge(kind, RadialLanguage.Ru);
        }

        public static string ContextBadge(RadialContextKind kind, RadialLanguage lang, RadialSubmenuKind submenu = RadialSubmenuKind.None)
        {
            if (submenu == RadialSubmenuKind.SurrenderDialogue)
                return L(lang, "СДАЧА · РЕПЛИКА", "SURRENDER · CALL");

            switch (kind)
            {
                case RadialContextKind.Prisoner: return L(lang, "ПЛЕННЫЙ", "PRISONER");
                case RadialContextKind.ArmedEnemy: return L(lang, "ПРОТИВНИК", "HOSTILE");
                case RadialContextKind.Ally: return L(lang, "СОЮЗНИК", "ALLY");
                case RadialContextKind.Vehicle: return L(lang, "ТЕХНИКА", "VEHICLE");
                case RadialContextKind.HostileVehicle: return L(lang, "ВРАЖ. ТЕХНИКА", "HOSTILE VEH");
                case RadialContextKind.GroundWeapon: return L(lang, "ОРУЖИЕ", "WEAPON");
                case RadialContextKind.Door: return L(lang, "ДВЕРЬ", "DOOR");
                case RadialContextKind.Environment: return L(lang, "ТАКТИКА", "TACTICS");
                default: return L(lang, "ВЗАИМОДЕЙСТВИЕ", "INTERACT");
            }
        }

        public static int GetPageCount(RadialContextKind kind, RadialSubmenuKind submenu = RadialSubmenuKind.None)
        {
            if (submenu != RadialSubmenuKind.None) return 1;
            switch (kind)
            {
                case RadialContextKind.Prisoner:
                case RadialContextKind.ArmedEnemy:
                case RadialContextKind.Ally:
                case RadialContextKind.Environment:
                    return 2;
                default:
                    return 1;
            }
        }

        public static List<RadialSectorDef> BuildSectors(in RadialContextState state)
        {
            var list = new List<RadialSectorDef>(6);
            RadialLanguage lang = state.Language;

            // Submenu: Surrender Dialogue (4 realistic tactical choices + Back)
            if (state.Submenu == RadialSubmenuKind.SurrenderDialogue)
            {
                list.Add(Sector(RadialActionId.EnemyDemandSurrender, "!", L(lang, "Сдавайся!", "Surrender!"),
                    L(lang, "Обычное требование (давление +1)", "Standard demand (pressure +1)"), RadialAccentKind.Warn, true));
                list.Add(Sector(RadialActionId.SurrenderDropWeapon, "!!", L(lang, "Брось оружие!", "Drop weapon!"),
                    state.TargetArmed
                        ? L(lang, "Быстрее ломает вооружённого, риск огня", "Faster vs armed target, snap-fire risk")
                        : L(lang, "Противник без оружия", "Target is unarmed"),
                    RadialAccentKind.Danger, true));
                list.Add(Sector(RadialActionId.SurrenderWarningShot, "*!", L(lang, "Выстрел в воздух", "Warning shot"),
                    (state.PlayerArmed && state.PlayerHasAmmo)
                        ? L(lang, "Сильное давление, но шум привлечёт врагов", "High pressure, loud shot alerts enemies")
                        : L(lang, "Нужно заряженное оружие", "Requires loaded weapon"),
                    RadialAccentKind.Danger, state.PlayerArmed && state.PlayerHasAmmo));
                list.Add(Sector(RadialActionId.SurrenderPromiseMercy, "+", L(lang, "Не буду стрелять", "Hold fire / Mercy"),
                    L(lang, "Повышает доверие, снижает шанс обмана", "Builds trust, lowers fake-surrender risk"), RadialAccentKind.Good, true));
                list.Add(Sector(RadialActionId.SubmenuBack, "<-", L(lang, "Назад", "Back"),
                    L(lang, "Вернуться к действиям по врагу", "Return to hostile wheel"), RadialAccentKind.Neutral, true));
                return list;
            }

            int page = SimMath.Clamp(state.PageIndex, 0, Math.Max(0, GetPageCount(state.Kind) - 1));

            switch (state.Kind)
            {
                case RadialContextKind.Prisoner:
                    if (page == 0)
                    {
                        string followHint = state.TargetDisarmed || state.TargetBound
                            ? L(lang, "Вести пленного за собой", "Escort prisoner behind you")
                            : L(lang, "⚠ НЕ ОБЫСКАН! Может выхватить оружие", "⚠ UNSEARCHED! May conceal weapon");
                        list.Add(Sector(RadialActionId.PowFollow, ">>", L(lang, "За мной", "Follow me"),
                            followHint, (state.TargetDisarmed || state.TargetBound) ? RadialAccentKind.Good : RadialAccentKind.Warn, true));
                        list.Add(Sector(RadialActionId.PowKneel, "v", L(lang, "На колени", "Kneel down"),
                            L(lang, "Руки за голову, ждать на месте", "Hands behind head, stay put"), RadialAccentKind.Info, true));
                        list.Add(Sector(RadialActionId.PowDisarm, "X", L(lang, "Обыскать", "Search / Disarm"),
                            state.TargetDisarmed
                                ? L(lang, "Уже полностью обыскан", "Already fully searched")
                                : L(lang, "Изъять скрытое оружие и патроны", "Confiscate hidden weapons & ammo"),
                            RadialAccentKind.Warn, true));
                        list.Add(Sector(RadialActionId.PowInterrogate, "?", L(lang, "Допрос", "Interrogate"),
                            state.TargetInterrogated
                                ? L(lang, "Данные уже получены", "Intel already extracted")
                                : (state.TargetTreated
                                    ? L(lang, "Раскроет много врагов на карте (перевязан)", "High intel yield on minimap (treated)")
                                    : L(lang, "Раскрыть позиции врагов на карте", "Reveal nearby enemies on minimap")),
                            RadialAccentKind.Info, !state.TargetInterrogated));
                        list.Add(Sector(RadialActionId.PowBindHands, "=", L(lang, "Связать руки", "Bind hands"),
                            state.TargetBound
                                ? L(lang, "Руки уже связаны", "Already restrained")
                                : L(lang, "2.4с: блокирует побег и ложную сдачу", "2.4s: prevents escape & ambush"),
                            RadialAccentKind.Good, !state.TargetBound));
                        list.Add(Sector(RadialActionId.PowBandage, "+", L(lang, "Перевязать", "Bandage POW"),
                            state.TargetWounded
                                ? L(lang, "Остановить кровь (+данные на допросе)", "Treat wounds (+intel, less escape)")
                                : L(lang, "Пленный не ранен", "Prisoner is not wounded"),
                            RadialAccentKind.Good, state.TargetWounded && !state.TargetTreated));
                    }
                    else
                    {
                        bool hasGroup = state.NearbyPrisonerCount >= 2;
                        list.Add(Sector(RadialActionId.PowGroupAllFollow, ">>*", L(lang, "Всем за мной", "All: Follow"),
                            hasGroup
                                ? L(lang, $"Вести всех пленных ({state.NearbyPrisonerCount})", $"Escort all prisoners ({state.NearbyPrisonerCount})")
                                : L(lang, "Вести пленных в радиусе 16м", "Escort prisoners within 16m"),
                            RadialAccentKind.Good, true));
                        list.Add(Sector(RadialActionId.PowGroupAllKneel, "v*", L(lang, "Всем на колени", "All: Kneel"),
                            hasGroup
                                ? L(lang, $"Поставить всех на колени ({state.NearbyPrisonerCount})", $"Kneel all prisoners ({state.NearbyPrisonerCount})")
                                : L(lang, "Всех пленных в радиусе 16м на колени", "Kneel all prisoners within 16m"),
                            RadialAccentKind.Info, true));
                        list.Add(Sector(RadialActionId.PowProne, "_", L(lang, "Лечь", "Lie prone"),
                            L(lang, "Лицом в землю (безопасно)", "Face down on ground (safest)"), RadialAccentKind.Info, true));
                        list.Add(Sector(RadialActionId.PowToRear, "<-", L(lang, "В тыл", "Send to rear"),
                            L(lang, "Отправить в безопасную зону", "March to friendly rear point"), RadialAccentKind.Good, true));
                        list.Add(Sector(RadialActionId.CommonPingTarget, "o", L(lang, "Отметить", "Ping"),
                            L(lang, "Поставить тактическую 3D-метку", "Place 3D tactical marker"), RadialAccentKind.Info, true));
                        list.Add(Sector(RadialActionId.PowRelease, "O", L(lang, "Отпустить", "Release POW"),
                            L(lang, "Удерживайте 0.85с для подтверждения", "Hold 0.85s to confirm release"),
                            RadialAccentKind.Danger, true, requiresHoldConfirm: true, holdSec: HoldConfirmDurationSec));
                    }
                    break;

                case RadialContextKind.ArmedEnemy:
                    if (page == 0)
                    {
                        bool inSurrenderRange = IsSurrenderInRange(state.TargetDistanceM);
                        // Stable muscle-memory layout: Top(0)=Surrender dialogue, Left(5)=Flashbang!
                        list.Add(Sector(RadialActionId.EnemyOpenSurrenderSubmenu, "!", L(lang, "Сдавайся...", "Surrender..."),
                            inSurrenderRange
                                ? L(lang, "Открыть диалог сдачи (4 реплики)", "Open surrender dialogue (4 options)")
                                : L(lang, "Слишком далеко (>26 м)", "Too far (>26 m)"),
                            RadialAccentKind.Warn, inSurrenderRange));
                        list.Add(Sector(RadialActionId.EnemySuppressOrder, "///", L(lang, "Подавить", "Suppress"),
                            L(lang, "Приказ отряду: огонь по позиции цели", "Order squad: suppress target position"), RadialAccentKind.Danger, true));
                        list.Add(Sector(RadialActionId.EnemyFlankOrder, "<>", L(lang, "Фланговать", "Flank"),
                            L(lang, "Приказ отряду: обойти цель", "Order squad: flank target"), RadialAccentKind.Info, true));
                        list.Add(Sector(RadialActionId.CommonPingTarget, "o", L(lang, "Отметить", "Ping target"),
                            L(lang, "Поставить 3D-метку контакта", "Mark hostile with 3D ping"), RadialAccentKind.Warn, true));
                        list.Add(Sector(RadialActionId.EnemyMortarStrike, "M!", L(lang, "Миномёт", "Mortar"),
                            L(lang, "Залп точно по координатам цели", "Call mortar strike on target"), RadialAccentKind.Danger, true));
                        list.Add(Sector(RadialActionId.EnemyThrowFlash, "*", L(lang, "Светошумовая", "Flashbang"),
                            state.HasFlashbang
                                ? L(lang, "Ослепить цель флешкой (всегда слева)", "Throw flashbang (always left)")
                                : L(lang, "Нет светошумовых", "No flashbangs left"),
                            RadialAccentKind.Warn, state.HasFlashbang));
                    }
                    else
                    {
                        list.Add(Sector(RadialActionId.EnemyFocusFire, "X!", L(lang, "Фокус огня", "Focus fire"),
                            L(lang, "Весь отряд бьёт по этой цели", "Focus whole squad fire on target"), RadialAccentKind.Danger, true));
                        list.Add(Sector(RadialActionId.EnemySmokeScreen, "~", L(lang, "Дым по цели", "Smoke screen"),
                            L(lang, "Радио-дым в точку цели", "Call smoke barrage on target"), RadialAccentKind.Info, true));
                        list.Add(Sector(RadialActionId.EnemyReconScan, "@", L(lang, "Разведка", "Recon scan"),
                            L(lang, "Радарный скан вокруг цели (ATAK)", "Scan sector around target (ATAK)"), RadialAccentKind.Info, true));
                        list.Add(Sector(RadialActionId.EnemyAirSupport, "^!", L(lang, "Вертолёт CAS", "Gunship CAS"),
                            L(lang, "Вызвать союзный Ми-24П в бой", "Call allied Mi-24P gunship CAS"), RadialAccentKind.Warn, true));
                        list.Add(Sector(RadialActionId.EnemyLaunchFpv, ">>", L(lang, "FPV-дрон", "FPV drone"),
                            L(lang, "Запуск дрона + метка на цели", "Launch FPV drone + mark target"), RadialAccentKind.Danger, true));
                        list.Add(Sector(RadialActionId.SwitchToEnvironment, "..", L(lang, "К тактике", "To tactics"),
                            L(lang, "Переключить на общее меню отряда", "Switch to general squad wheel"), RadialAccentKind.Neutral, true));
                    }
                    break;

                case RadialContextKind.HostileVehicle:
                    list.Add(Sector(RadialActionId.EnemyFocusFire, "X!", L(lang, "Фокус огня", "Focus fire"),
                        L(lang, "Сосредоточить огонь по технике", "Focus squad fire on vehicle"), RadialAccentKind.Danger, true));
                    list.Add(Sector(RadialActionId.EnemyMortarStrike, "M!", L(lang, "Миномёт", "Mortar"),
                        L(lang, "Залп миномёта по технике", "Call mortar strike on vehicle"), RadialAccentKind.Danger, true));
                    list.Add(Sector(RadialActionId.EnemyFlankOrder, "<>", L(lang, "Фланговать", "Flank"),
                        L(lang, "Обойти технику с фланга", "Order squad to flank vehicle"), RadialAccentKind.Info, true));
                    list.Add(Sector(RadialActionId.CommonPingTarget, "o", L(lang, "Отметить", "Ping armor"),
                        L(lang, "3D-метка вражеской бронетехники", "Mark hostile armor with 3D ping"), RadialAccentKind.Warn, true));
                    list.Add(Sector(RadialActionId.EnemySmokeScreen, "~", L(lang, "Дым по цели", "Smoke screen"),
                        L(lang, "Ослепить технику дымовой завесой", "Blind vehicle with smoke screen"), RadialAccentKind.Info, true));
                    list.Add(Sector(RadialActionId.EnemyLaunchFpv, ">>", L(lang, "FPV-дрон", "FPV drone"),
                        L(lang, "Атаковать технику FPV-дроном", "Strike vehicle with FPV drone"), RadialAccentKind.Danger, true));
                    break;

                case RadialContextKind.Ally:
                    if (page == 0)
                    {
                        // Page 1: Direct orders to THIS soldier / fireteam!
                        list.Add(Sector(RadialActionId.AllyUnitFollow, ">", L(lang, "Ты: За мной", "You: Follow"),
                            L(lang, "Личный приказ этому бойцу идти с вами", "Direct order to this soldier"), RadialAccentKind.Good, true));
                        list.Add(Sector(RadialActionId.AllyUnitHold, "[]", L(lang, "Ты: Прикрой", "You: Hold here"),
                            L(lang, "Боец займёт и прикроет точку прицела", "Soldier holds aimed sector/door"), RadialAccentKind.Info, true));
                        list.Add(Sector(RadialActionId.AllyTreat, "+", L(lang, "Помочь", "Treat ally"),
                            state.TargetWounded
                                ? L(lang, "Перевязать раненого союзника", "Bandage wounded teammate")
                                : L(lang, "Союзник не требует перевязки", "Ally does not need treatment"),
                            RadialAccentKind.Good, state.TargetWounded));
                        list.Add(Sector(RadialActionId.AllyDragBody, "&&", L(lang, "Тащить", "Drag body"),
                            L(lang, "Схватить и оттащить бойца в укрытие", "Drag ally into cover"), RadialAccentKind.Warn, true));
                        list.Add(Sector(RadialActionId.AllyUnitSuppress, "///", L(lang, "Ты: Подави", "You: Suppress"),
                            L(lang, "Личный приказ: огонь по точке прицела", "Direct order: suppress aimed point"), RadialAccentKind.Warn, true));
                        list.Add(Sector(RadialActionId.ToggleNextPage, ">>", L(lang, "Весь отряд", "Whole squad"),
                            L(lang, "Стр. 2: команды всему отряду", "Page 2: squad-wide orders"), RadialAccentKind.Neutral, true));
                    }
                    else
                    {
                        // Page 2: Squad-wide orders
                        list.Add(Sector(RadialActionId.AllyFollow, ">>", L(lang, "Отряд: За мной", "Squad: Follow"),
                            L(lang, "Весь отряд следует за вами", "All nearby allies follow you"), RadialAccentKind.Good, true));
                        list.Add(Sector(RadialActionId.AllyHold, "[]", L(lang, "Отряд: Держать", "Squad: Hold"),
                            L(lang, "Занять оборону сектора отрядом", "Squad holds aimed sector"), RadialAccentKind.Info, true));
                        list.Add(Sector(RadialActionId.AllySuppress, "///", L(lang, "Отряд: Огонь", "Squad: Suppress"),
                            L(lang, "Подавить сектор огнём отряда", "Squad suppresses aimed point"), RadialAccentKind.Warn, true));
                        list.Add(Sector(RadialActionId.AllyFlank, "<>", L(lang, "Отряд: Фланг", "Squad: Flank"),
                            L(lang, "Обходной манёвр отряда", "Squad flanks target"), RadialAccentKind.Info, true));
                        list.Add(Sector(RadialActionId.CommonPingTarget, "o", L(lang, "Отметить", "Ping"),
                            L(lang, "Поставить 3D-метку точки", "Place 3D tactical ping"), RadialAccentKind.Info, true));
                        list.Add(Sector(RadialActionId.AllyFreeRoam, "~", L(lang, "Вольно", "Free roam"),
                            L(lang, "Снять приказы отряду", "Release squad to AI"), RadialAccentKind.Neutral, true));
                    }
                    break;

                case RadialContextKind.Door:
                    // Dedicated Door interaction context with Flashbang pinned on left (slot 5)!
                    list.Add(Sector(RadialActionId.DoorOpenToggle, "[]",
                        state.DoorIsOpen ? L(lang, "Закрыть", "Close door") : L(lang, "Открыть", "Open door"),
                        L(lang, "Тихо открыть / закрыть створку", "Quietly open or close door"), RadialAccentKind.Good, true));
                    list.Add(Sector(RadialActionId.DoorBreachKick, ">>", L(lang, "Выбить", "Kick breach"),
                        L(lang, "Резко выбить дверь ногой (шумно)", "Kick door open violently (loud)"), RadialAccentKind.Danger, true));
                    list.Add(Sector(RadialActionId.DoorPeekCheck, "?", L(lang, "Проверить", "Check / Listen"),
                        L(lang, "Прислушаться и проверить за дверью", "Listen & check threats behind door"), RadialAccentKind.Info, true));
                    list.Add(Sector(RadialActionId.DoorOrderBreach, "///", L(lang, "Штурм отрядом", "Squad breach"),
                        L(lang, "Приказ отряду занять и прикрыть проём", "Order squad to stack & breach"), RadialAccentKind.Warn, true));
                    list.Add(Sector(RadialActionId.CommonPingTarget, "o", L(lang, "Отметить", "Ping door"),
                        L(lang, "Поставить 3D-метку на дверь", "Mark doorway with 3D ping"), RadialAccentKind.Info, true));
                    list.Add(Sector(RadialActionId.EnemyThrowFlash, "*", L(lang, "Флешка в проём", "Flash room"),
                        state.HasFlashbang
                            ? L(lang, "Бросить светошумовую (всегда слева)", "Throw flashbang (always left)")
                            : L(lang, "Нет светошумовых", "No flashbangs left"),
                        RadialAccentKind.Warn, state.HasFlashbang));
                    break;

                case RadialContextKind.Vehicle:
                    list.Add(Sector(RadialActionId.VehEnterOrExit, state.PlayerInVehicle ? "<-" : "->",
                        state.PlayerInVehicle ? L(lang, "Выйти", "Exit") : L(lang, "Сесть", "Enter"),
                        state.PlayerInVehicle ? L(lang, "Покинуть технику", "Leave vehicle") : L(lang, "Занять свободное место", "Board vehicle"),
                        RadialAccentKind.Good, true));
                    list.Add(Sector(RadialActionId.VehEnterDriver, "@", L(lang, "За руль", "Driver seat"),
                        state.PlayerInVehicle ? L(lang, "Пересесть на место водителя", "Switch to driver seat") : L(lang, "Сесть водителем", "Enter as driver"),
                        RadialAccentKind.Info, true));
                    list.Add(Sector(RadialActionId.VehUnstick, "^", L(lang, "Вытолкнуть", "Unstick"),
                        state.VehicleFlipped ? L(lang, "Перевернуть и вытолкнуть", "Flip & unstick vehicle") : L(lang, "Подтолкнуть застрявшую технику", "Nudge stuck vehicle"),
                        RadialAccentKind.Warn, true));
                    list.Add(Sector(RadialActionId.VehSquadHold, "[]", L(lang, "Охранять", "Guard vehicle"),
                        L(lang, "Отряд держит периметр у машины", "Squad guards perimeter"), RadialAccentKind.Neutral, true));
                    list.Add(Sector(RadialActionId.CommonPingTarget, "o", L(lang, "Отметить", "Ping"),
                        L(lang, "Поставить 3D-метку на технику", "Mark vehicle with 3D ping"), RadialAccentKind.Info, true));
                    break;

                case RadialContextKind.GroundWeapon:
                    list.Add(Sector(RadialActionId.WpnPickup, "^", L(lang, "Подобрать", "Pick up"),
                        L(lang, "Взять оружие с земли", "Equip ground weapon"), RadialAccentKind.Good, true));
                    list.Add(Sector(RadialActionId.WpnScavengeAmmo, "+", L(lang, "Патроны", "Take ammo"),
                        state.CanScavengeAmmo ? L(lang, "Забрать совместимые патроны", "Scavenge matching ammo") : L(lang, "Другой калибр / пусто", "Wrong caliber / empty"),
                        RadialAccentKind.Info, state.CanScavengeAmmo));
                    list.Add(Sector(RadialActionId.WpnDropHeld, "v", L(lang, "Сбросить", "Drop held"),
                        state.PlayerArmed ? L(lang, "Выбросить текущее оружие", "Drop current weapon") : L(lang, "Руки пусты", "Hands empty"),
                        RadialAccentKind.Warn, state.PlayerArmed));
                    list.Add(Sector(RadialActionId.WpnWorkbench, "#", L(lang, "Верстак", "Workbench"),
                        L(lang, "Открыть обвесы и арсенал", "Open attachments & arsenal"), RadialAccentKind.Neutral, true));
                    break;

                case RadialContextKind.Environment:
                default:
                    if (page == 0)
                    {
                        // Page 1: Fast combat tactics + blind shout ("Сдавайтесь!" without needing LOS!) + Ping
                        list.Add(Sector(RadialActionId.EnvSquadFollow, ">>", L(lang, "За мной", "Squad: Follow"),
                            L(lang, "Собрать отряд рядом", "Rally squad to you"), RadialAccentKind.Good, true));
                        list.Add(Sector(RadialActionId.EnvSquadHold, "[]", L(lang, "Держать точку", "Hold point"),
                            L(lang, "Оборонять точку прицела", "Defend aimed location"), RadialAccentKind.Info, true));
                        list.Add(Sector(RadialActionId.EnvSquadSuppress, "///", L(lang, "Огонь туда", "Suppress point"),
                            L(lang, "Подавлять точку прицела", "Suppress aimed location"), RadialAccentKind.Warn, true));
                        list.Add(Sector(RadialActionId.CommonPingTarget, "o", L(lang, "Отметить", "Ping point"),
                            L(lang, "3D-метка точки для отряда", "Place 3D tactical ping"), RadialAccentKind.Info, true));
                        list.Add(Sector(RadialActionId.EnvSelfBandage, "+", L(lang, "Перевязка", "Bandage"),
                            state.PlayerWounded ? L(lang, "Остановить собственное кровотечение", "Stop own bleeding") : L(lang, "Проверить перевязку", "Self-aid check"),
                            RadialAccentKind.Good, true));
                        list.Add(Sector(RadialActionId.EnvBlindShoutSurrender, "!", L(lang, "Крик: Сдавайтесь!", "Shout: Surrender!"),
                            L(lang, "Крикнуть в комнату / за укрытие (14м)", "Shout into room / behind cover (14m)"), RadialAccentKind.Warn, true));
                    }
                    else
                    {
                        // Page 2: Rare tactical & utility actions (every action now reachable!)
                        list.Add(Sector(RadialActionId.EnvCallMedic, "M+", L(lang, "Медик!", "Call medic!"),
                            L(lang, "Позвать союзного медика", "Call nearby medic"), RadialAccentKind.Danger, true));
                        list.Add(Sector(RadialActionId.EnvRadioFlare, "*", L(lang, "Освет. ракета", "Illum flare"),
                            L(lang, "Запросить осветительную ракету", "Call illumination flare"), RadialAccentKind.Warn, true));
                        list.Add(Sector(RadialActionId.EnvCycleAmmo, "B", L(lang, "Тип патронов", "Ammo type"),
                            state.PlayerArmed ? L(lang, "Переключить FMJ / AP / HP / УС / Т", "Cycle FMJ / AP / HP / Sub / Tr") : L(lang, "Руки пусты", "Hands empty"),
                            RadialAccentKind.Warn, state.PlayerArmed));
                        list.Add(Sector(RadialActionId.EnvDropWeapon, "v", L(lang, "Сбросить ствол", "Drop weapon"),
                            state.PlayerArmed ? L(lang, "Выбросить текущее оружие", "Drop current weapon") : L(lang, "Руки пусты", "Hands empty"),
                            RadialAccentKind.Neutral, state.PlayerArmed));
                        list.Add(Sector(RadialActionId.EnvCycleWeather, "~", L(lang, "Погода", "Weather"),
                            L(lang, "Сменить погоду на карте", "Cycle weather mode"), RadialAccentKind.Info, true));
                        list.Add(Sector(RadialActionId.EnvBreachDoor, ">>", L(lang, "Выбить дверь", "Breach door"),
                            L(lang, "Выбить дверь перед собой", "Kick breach door ahead"), RadialAccentKind.Danger, true));
                    }
                    break;
            }
            return list;
        }

        private static RadialSectorDef Sector(
            RadialActionId id,
            string icon,
            string label,
            string hint,
            RadialAccentKind accent,
            bool enabled,
            bool requiresHoldConfirm = false,
            float holdSec = 0f)
        {
            return new RadialSectorDef
            {
                ActionId = id,
                Icon = icon,
                Label = label,
                Hint = hint,
                Accent = accent,
                Enabled = enabled,
                RequiresHoldConfirm = requiresHoldConfirm,
                HoldDurationSec = holdSec
            };
        }

        /// <summary>
        /// Selects a sector index [0..sectorCount-1] clockwise starting from 12 o'clock (0 deg = +Y, 90 deg = +X).
        /// Returns -1 when cursor is within the center deadzone or sectorCount &lt;= 0.
        /// </summary>
        public static int SelectSectorIndex(float cursorX, float cursorY, int sectorCount, float deadzoneRadius = DefaultDeadzonePx)
        {
            cursorX = SimMath.Sanitize(cursorX);
            cursorY = SimMath.Sanitize(cursorY);
            deadzoneRadius = SimMath.Sanitize(deadzoneRadius);
            if (sectorCount <= 0) return -1;
            float distSq = cursorX * cursorX + cursorY * cursorY;
            if (distSq < deadzoneRadius * deadzoneRadius) return -1;

            double rad = Math.Atan2(cursorX, cursorY);
            double deg = rad * (180.0 / Math.PI);
            if (deg < 0.0) deg += 360.0;

            double slice = 360.0 / sectorCount;
            double shifted = (deg + slice * 0.5) % 360.0;
            int idx = (int)Math.Floor(shifted / slice);
            if (idx < 0) idx = 0;
            if (idx >= sectorCount) idx = sectorCount - 1;
            return idx;
        }

        public static float ComputeSectorAngleDeg(int index, int count)
        {
            if (count <= 0) return 0f;
            return (360f / count) * index;
        }

        public static void ComputeSectorPosition(int index, int count, float radius, out float x, out float y)
        {
            radius = SimMath.Sanitize(radius);
            float deg = ComputeSectorAngleDeg(index, count);
            double rad = deg * (Math.PI / 180.0);
            x = (float)(Math.Sin(rad) * radius);
            y = (float)(Math.Cos(rad) * radius);
        }

        public static void ClampCursor(ref float x, ref float y, float maxRadius = MaxVirtualCursorRadiusPx)
        {
            x = SimMath.Sanitize(x);
            y = SimMath.Sanitize(y);
            maxRadius = SimMath.Max(0f, SimMath.Sanitize(maxRadius));
            float lenSq = x * x + y * y;
            if (float.IsNaN(lenSq) || float.IsInfinity(lenSq))
            {
                x = 0f;
                y = 0f;
                return;
            }
            float maxSq = maxRadius * maxRadius;
            if (lenSq > maxSq && lenSq > 1e-6f)
            {
                float inv = maxRadius / (float)Math.Sqrt(lenSq);
                x *= inv;
                y *= inv;
            }
        }

        /// <summary>
        /// Returns true if releasing Y very quickly without moving the mouse should trigger the primary quick action.
        /// </summary>
        public static bool ShouldTreatAsQuickTap(float holdDurationSec, float cursorDisplacementPx)
        {
            holdDurationSec = SimMath.Sanitize(holdDurationSec);
            cursorDisplacementPx = SimMath.Sanitize(cursorDisplacementPx);
            return holdDurationSec > 0f
                && holdDurationSec <= QuickTapMaxDurationSec
                && cursorDisplacementPx <= QuickTapMaxMovePx;
        }

        /// <summary>
        /// Returns true if the player performed a rapid directional flick (quick release &lt;= 0.24s + strong mouse move beyond deadzone).
        /// </summary>
        public static bool ShouldTreatAsFlick(float holdDurationSec, float cursorX, float cursorY)
        {
            holdDurationSec = SimMath.Sanitize(holdDurationSec);
            cursorX = SimMath.Sanitize(cursorX);
            cursorY = SimMath.Sanitize(cursorY);
            if (holdDurationSec <= 0f || holdDurationSec > FlickMaxDurationSec) return false;
            float distSq = cursorX * cursorX + cursorY * cursorY;
            return distSq >= FlickMinDisplacementPx * FlickMinDisplacementPx;
        }

        /// <summary>
        /// Unified release resolver: handles rapid Flick gestures, Quick-Tap (with optional config override),
        /// and standard hovered sector selection while blocking unconfirmed hold-confirm actions!
        /// </summary>
        public static RadialReleaseResult EvaluateReleaseAction(
            float holdDurationSec,
            float cursorX,
            float cursorY,
            float totalMovePx,
            IList<RadialSectorDef> activeSectors,
            RadialContextKind contextKind,
            RadialActionId configuredQuickTap = RadialActionId.None)
        {
            holdDurationSec = SimMath.Sanitize(holdDurationSec);
            cursorX = SimMath.Sanitize(cursorX);
            cursorY = SimMath.Sanitize(cursorY);
            totalMovePx = SimMath.Sanitize(totalMovePx);
            int count = activeSectors != null ? activeSectors.Count : 0;
            int hovered = SelectSectorIndex(cursorX, cursorY, count);

            // 1. Flick gesture: rapid swipe & release executes target sector immediately without waiting for menu anim!
            if (hovered >= 0 && hovered < count && activeSectors[hovered].Enabled)
            {
                RadialSectorDef sec = activeSectors[hovered];
                if (sec.RequiresHoldConfirm)
                {
                    // Dangerous actions (like Release POW) cannot be triggered by accidental flick/release!
                    return default;
                }
                bool isFlick = ShouldTreatAsFlick(holdDurationSec, cursorX, cursorY);
                return new RadialReleaseResult
                {
                    ActionId = sec.ActionId,
                    WasFlick = isFlick,
                    WasQuickTap = false
                };
            }

            // 2. Quick-tap without directional move -> configured or default reflex action
            if (ShouldTreatAsQuickTap(holdDurationSec, totalMovePx))
            {
                RadialActionId qt = configuredQuickTap != RadialActionId.None
                    ? configuredQuickTap
                    : GetQuickTapAction(contextKind);
                return new RadialReleaseResult
                {
                    ActionId = qt,
                    WasQuickTap = qt != RadialActionId.None,
                    WasFlick = false
                };
            }

            return default;
        }

        /// <summary>
        /// Parses an optional user config quick-tap override string (e.g. "PowDisarm", "EnemyThrowFlash", "CommonPingTarget").
        /// Returns RadialActionId.None when empty/default/invalid so built-in defaults apply.
        /// </summary>
        public static RadialActionId ParseActionIdOrDefault(string raw, RadialActionId fallback)
        {
            if (string.IsNullOrWhiteSpace(raw)) return fallback;
            string s = raw.Trim();
            if (string.Equals(s, "Default", StringComparison.OrdinalIgnoreCase)) return fallback;
            if (Enum.TryParse<RadialActionId>(s, ignoreCase: true, out RadialActionId parsed) && parsed != RadialActionId.None)
                return parsed;
            return fallback;
        }

        /// <summary>
        /// Primary quick-tap action for fast combat reflex tapping of Y.
        /// </summary>
        public static RadialActionId GetQuickTapAction(RadialContextKind kind)
        {
            switch (kind)
            {
                case RadialContextKind.ArmedEnemy: return RadialActionId.EnemyDemandSurrender;
                case RadialContextKind.Prisoner: return RadialActionId.PowFollow;
                case RadialContextKind.GroundWeapon: return RadialActionId.WpnPickup;
                case RadialContextKind.Vehicle: return RadialActionId.VehEnterOrExit;
                case RadialContextKind.HostileVehicle: return RadialActionId.CommonPingTarget;
                case RadialContextKind.Ally: return RadialActionId.AllyUnitFollow;
                case RadialContextKind.Door: return RadialActionId.DoorOpenToggle;
                case RadialContextKind.Environment: return RadialActionId.EnvBlindShoutSurrender;
                default: return RadialActionId.None;
            }
        }

        public static RadialActionId GetEffectiveQuickTapAction(
            RadialContextKind kind,
            float targetDistanceM,
            RadialActionId configuredOverride = RadialActionId.None)
        {
            if (configuredOverride != RadialActionId.None) return configuredOverride;
            if (kind == RadialContextKind.ArmedEnemy && !IsSurrenderInRange(targetDistanceM))
                return RadialActionId.CommonPingTarget;
            return GetQuickTapAction(kind);
        }

        /// <summary>
        /// Computes safe tactical slow-motion time scale. Never unpauses a paused game (currentScale &lt;= 0.01f).
        /// </summary>
        public static float ComputeSlowMoScale(float requestedScale, float currentScale, bool isPausedOrMenu)
        {
            requestedScale = SimMath.Sanitize(requestedScale);
            currentScale = SimMath.Sanitize(currentScale);
            if (isPausedOrMenu || currentScale <= 0.01f)
                return currentScale;

            float clamped = requestedScale;
            if (clamped < MinSlowMoScale) clamped = MinSlowMoScale;
            if (clamped > MaxSlowMoScale) clamped = MaxSlowMoScale;
            return clamped < currentScale ? clamped : currentScale;
        }
    }

    public enum RadialDrillStep
    {
        Inactive = 0,
        OpenWheelOrPing = 1,
        DemandSurrender = 2,
        DisarmAndBind = 3,
        InterrogatePow = 4,
        Completed = 5
    }

    /// <summary>
    /// Pure-logic state machine for the interactive 4-step CQB Y-Menu Training Drill.
    /// </summary>
    public static class RadialTrainingDrillModel
    {
        public static RadialDrillStep AdvanceStep(
            RadialDrillStep current,
            bool openedWheelOrPlacedPing,
            bool targetSurrendered,
            bool targetDisarmed,
            bool targetBound,
            bool targetInterrogated)
        {
            switch (current)
            {
                case RadialDrillStep.OpenWheelOrPing:
                    return openedWheelOrPlacedPing ? RadialDrillStep.DemandSurrender : current;
                case RadialDrillStep.DemandSurrender:
                    return targetSurrendered ? RadialDrillStep.DisarmAndBind : current;
                case RadialDrillStep.DisarmAndBind:
                    return (targetSurrendered && targetDisarmed && targetBound) ? RadialDrillStep.InterrogatePow : current;
                case RadialDrillStep.InterrogatePow:
                    return (targetSurrendered && targetInterrogated) ? RadialDrillStep.Completed : current;
                default:
                    return current;
            }
        }

        public static string GetStepTitle(RadialDrillStep step, RadialLanguage lang)
        {
            bool en = lang == RadialLanguage.En;
            switch (step)
            {
                case RadialDrillStep.OpenWheelOrPing:
                    return en ? "DRILL 1/4 · TACTICAL WHEEL & PING" : "ТРЕНИРОВКА 1/4 · КОЛЕСО [Y] И 3D-МЕТКА";
                case RadialDrillStep.DemandSurrender:
                    return en ? "DRILL 2/4 · SURRENDER DIALOGUE" : "ТРЕНИРОВКА 2/4 · ДИАЛОГ СДАЧИ В ПЛЕН";
                case RadialDrillStep.DisarmAndBind:
                    return en ? "DRILL 3/4 · SEARCH & BIND HANDS" : "ТРЕНИРОВКА 3/4 · ОБЫСК И СВЯЗЫВАНИЕ РУК";
                case RadialDrillStep.InterrogatePow:
                    return en ? "DRILL 4/4 · INTERROGATION (ATAK INTEL)" : "ТРЕНИРОВКА 4/4 · ДОПРОС И РАЗВЕДКА ATAK";
                case RadialDrillStep.Completed:
                    return en ? "TRAINING COMPLETE!" : "ТРЕНИРОВКА УСПЕШНО ПРОЙДЕНА!";
                default:
                    return "";
            }
        }

        public static string GetStepInstruction(RadialDrillStep step, RadialLanguage lang)
        {
            bool en = lang == RadialLanguage.En;
            switch (step)
            {
                case RadialDrillStep.OpenWheelOrPing:
                    return en
                        ? "Hold [Y] to open the radial wheel, flip Page 2 with [Tab], and select 'Ping' (or press [4])."
                        : "Зажмите [Y], полистайте Стр. 2 клавишей [Tab] и поставьте 3D-метку «Отметить» (или нажмите [4]).";
                case RadialDrillStep.DemandSurrender:
                    return en
                        ? "Aim at the target soldier ahead (clear LOS), hold [Y] -> [1] 'Surrender...' and choose a dialogue callout."
                        : "Наведите прицел на учебного противника впереди, зажмите [Y] -> [1] «Сдавайся...» и выберите реплику.";
                case RadialDrillStep.DisarmAndBind:
                    return en
                        ? "Aim at the prisoner, hold [Y] and execute [3] 'Search / Disarm' AND [5] 'Bind hands' (2.4s)."
                        : "Наведите на пленного, зажмите [Y] и выполните [3] «Обыскать», а затем [5] «Связать руки» (2.4 с).";
                case RadialDrillStep.InterrogatePow:
                    return en
                        ? "Hold [Y] on the bound prisoner and choose [4] 'Interrogate' (1.6s) to reveal distant enemies on ATAK [F6]."
                        : "Зажмите [Y] на связанном пленном и выберите [4] «Допрос» (1.6 с) — враги вскроются на миникарте ATAK [F6]!";
                case RadialDrillStep.Completed:
                    return en
                        ? "All radial mechanics mastered! Open Pause [Esc] -> '? Field Guide' anytime."
                        : "Все механики колеса [Y] освоены! Памятка всегда доступна в Паузе [Esc] -> «? Памятка».";
                default:
                    return "";
            }
        }
    }
}
