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
        Environment = 6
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

        // Armed Enemy
        EnemyDemandSurrender = 20,
        EnemySuppressOrder = 21,
        EnemyFlankOrder = 22,
        EnemyThrowFlash = 23,

        // Ally
        AllyFollow = 30,
        AllyHold = 31,
        AllyTreat = 32,
        AllySuppress = 33,
        AllyFlank = 34,
        AllyFreeRoam = 35,
        AllyDragBody = 36,

        // Armed Enemy extra support
        EnemyMortarStrike = 24,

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

        // Environment / General Tactical / Self
        EnvSquadFollow = 60,
        EnvSquadHold = 61,
        EnvSquadSuppress = 62,
        EnvSelfBandage = 63,
        EnvCallMedic = 64,
        EnvDropWeapon = 65,
        EnvCycleAmmo = 66,
        EnvRadioFlare = 67,
        EnvCycleWeather = 68,
        EnvBreachDoor = 69
    }

    public struct RadialSectorDef
    {
        public RadialActionId ActionId;
        public string Icon;
        public string Label;
        public string Hint;
        public RadialAccentKind Accent;
        public bool Enabled;
    }

    public struct RadialContextState
    {
        public RadialContextKind Kind;
        public bool TargetWounded;
        public bool PlayerInVehicle;
        public bool VehicleFlipped;
        public bool PlayerArmed;
        public bool CanScavengeAmmo;
        public bool HasFlashbang;
        public bool PlayerWounded;
    }

    /// <summary>
    /// Pure-logic model for the Contextual Radial Interaction System (Hold Y).
    /// Handles context-driven sector layout, clockwise angle selection with deadzone,
    /// quick-tap fallback detection, and safe slow-motion time-scale calculation.
    /// Zero UnityEngine dependencies so it is 100% unit-testable.
    /// </summary>
    public static class RadialInteractionModel
    {
        public const float DefaultDeadzonePx = 30f;
        public const float MaxVirtualCursorRadiusPx = 155f;
        public const float QuickTapMaxDurationSec = 0.19f;
        public const float QuickTapMaxMovePx = 22f;
        public const float MinSlowMoScale = 0.05f;
        public const float MaxSlowMoScale = 1.00f;

        public static string ContextBadgeRu(RadialContextKind kind)
        {
            switch (kind)
            {
                case RadialContextKind.Prisoner: return "ПЛЕННЫЙ";
                case RadialContextKind.ArmedEnemy: return "ПРОТИВНИК";
                case RadialContextKind.Ally: return "СОЮЗНИК";
                case RadialContextKind.Vehicle: return "ТЕХНИКА";
                case RadialContextKind.GroundWeapon: return "ОРУЖИЕ";
                case RadialContextKind.Environment: return "ТАКТИКА";
                default: return "ВЗАИМОДЕЙСТВИЕ";
            }
        }

        public static List<RadialSectorDef> BuildSectors(in RadialContextState state)
        {
            var list = new List<RadialSectorDef>(6);
            switch (state.Kind)
            {
                case RadialContextKind.Prisoner:
                    list.Add(Sector(RadialActionId.PowFollow, ">>", "За мной", "Вести пленного за собой", RadialAccentKind.Good, true));
                    list.Add(Sector(RadialActionId.PowKneel, "v", "На колени", "Руки за голову, на месте", RadialAccentKind.Info, true));
                    list.Add(Sector(RadialActionId.PowDisarm, "X", "Обыскать", "Сбросить скрытое оружие", RadialAccentKind.Warn, true));
                    list.Add(Sector(RadialActionId.PowProne, "_", "Лечь", "Лицом в землю (безопасно)", RadialAccentKind.Info, true));
                    list.Add(Sector(RadialActionId.PowToRear, "<-", "В тыл", "Отправить в безопасную зону", RadialAccentKind.Good, true));
                    list.Add(Sector(RadialActionId.PowRelease, "O", "Отпустить", "Освободить пленного", RadialAccentKind.Danger, true));
                    break;

                case RadialContextKind.ArmedEnemy:
                    list.Add(Sector(RadialActionId.EnemyDemandSurrender, "!", "Сдавайся!", "Потребовать сложить оружие", RadialAccentKind.Warn, true));
                    list.Add(Sector(RadialActionId.EnemySuppressOrder, "///", "Подавить", "Приказ отряду: огонь по цели", RadialAccentKind.Danger, true));
                    list.Add(Sector(RadialActionId.EnemyFlankOrder, "<>", "Фланговать", "Приказ отряду: обойти цель", RadialAccentKind.Info, true));
                    list.Add(Sector(RadialActionId.EnemyThrowFlash, "*", "Светошумовая",
                        state.HasFlashbang ? "Ослепить цель флешкой" : "Нет светошумовых",
                        RadialAccentKind.Warn, state.HasFlashbang));
                    list.Add(Sector(RadialActionId.EnemyMortarStrike, "M!", "Миномёт", "Запросить миномётный залп по цели", RadialAccentKind.Danger, true));
                    break;

                case RadialContextKind.Ally:
                    list.Add(Sector(RadialActionId.AllyFollow, ">>", "За мной", "Бойцы следуют за вами", RadialAccentKind.Good, true));
                    list.Add(Sector(RadialActionId.AllyHold, "[]", "Держать", "Занять оборону сектора", RadialAccentKind.Info, true));
                    list.Add(Sector(RadialActionId.AllyTreat, "+", "Помочь",
                        state.TargetWounded ? "Перевязать раненого союзника" : "Союзник не требует перевязки",
                        RadialAccentKind.Good, state.TargetWounded));
                    list.Add(Sector(RadialActionId.AllyDragBody, "&&", "Тащить", "Схватить и оттащить бойца в укрытие", RadialAccentKind.Warn, true));
                    list.Add(Sector(RadialActionId.AllyFlank, "<>", "Фланговать", "Обходной манёвр отряда", RadialAccentKind.Info, true));
                    list.Add(Sector(RadialActionId.AllyFreeRoam, "~", "Вольно", "Снять приказы отряду", RadialAccentKind.Neutral, true));
                    break;

                case RadialContextKind.Vehicle:
                    list.Add(Sector(RadialActionId.VehEnterOrExit, state.PlayerInVehicle ? "<-" : "->",
                        state.PlayerInVehicle ? "Выйти" : "Сесть",
                        state.PlayerInVehicle ? "Покинуть технику" : "Занять свободное место",
                        RadialAccentKind.Good, true));
                    list.Add(Sector(RadialActionId.VehEnterDriver, "@", "За руль",
                        state.PlayerInVehicle ? "Пересесть на место водителя" : "Сесть водителем",
                        RadialAccentKind.Info, true));
                    list.Add(Sector(RadialActionId.VehUnstick, "^", "Вытолкнуть",
                        state.VehicleFlipped ? "Перевернуть и вытолкнуть" : "Подтолкнуть застрявшую технику",
                        RadialAccentKind.Warn, true));
                    list.Add(Sector(RadialActionId.VehSquadHold, "[]", "Охранять", "Отряд держит периметр у машины", RadialAccentKind.Neutral, true));
                    break;

                case RadialContextKind.GroundWeapon:
                    list.Add(Sector(RadialActionId.WpnPickup, "^", "Подобрать", "Взять оружие с земли", RadialAccentKind.Good, true));
                    list.Add(Sector(RadialActionId.WpnScavengeAmmo, "+", "Патроны",
                        state.CanScavengeAmmo ? "Забрать совместимые патроны" : "Другой калибр / пусто",
                        RadialAccentKind.Info, state.CanScavengeAmmo));
                    list.Add(Sector(RadialActionId.WpnDropHeld, "v", "Сбросить",
                        state.PlayerArmed ? "Выбросить текущее оружие" : "Руки пусты",
                        RadialAccentKind.Warn, state.PlayerArmed));
                    list.Add(Sector(RadialActionId.WpnWorkbench, "#", "Верстак", "Открыть обвесы и арсенал", RadialAccentKind.Neutral, true));
                    break;

                case RadialContextKind.Environment:
                default:
                    list.Add(Sector(RadialActionId.EnvSquadFollow, ">>", "За мной", "Собрать отряд рядом", RadialAccentKind.Good, true));
                    list.Add(Sector(RadialActionId.EnvSquadHold, "[]", "Держать точку", "Оборонять точку прицела", RadialAccentKind.Info, true));
                    list.Add(Sector(RadialActionId.EnvSquadSuppress, "///", "Огонь туда", "Подавлять точку прицела", RadialAccentKind.Warn, true));
                    list.Add(Sector(RadialActionId.EnvSelfBandage, "+", "Перевязка",
                        state.PlayerWounded ? "Остановить собственное кровотечение" : "Проверить перевязку",
                        RadialAccentKind.Good, true));
                    list.Add(Sector(RadialActionId.EnvCallMedic, "M+", "Медик!", "Позвать союзного медика", RadialAccentKind.Danger, true));
                    list.Add(Sector(RadialActionId.EnvCycleAmmo, "B", "Тип патронов",
                        state.PlayerArmed ? "Переключить FMJ / AP / HP / УС / Т" : "Руки пусты",
                        RadialAccentKind.Warn, state.PlayerArmed));
                    break;
            }
            return list;
        }

        private static RadialSectorDef Sector(RadialActionId id, string icon, string label, string hint, RadialAccentKind accent, bool enabled)
        {
            return new RadialSectorDef
            {
                ActionId = id,
                Icon = icon,
                Label = label,
                Hint = hint,
                Accent = accent,
                Enabled = enabled
            };
        }

        /// <summary>
        /// Selects a sector index [0..sectorCount-1] clockwise starting from 12 o'clock (0 deg = +Y, 90 deg = +X).
        /// Returns -1 when cursor is within the center deadzone or sectorCount <= 0.
        /// </summary>
        public static int SelectSectorIndex(float cursorX, float cursorY, int sectorCount, float deadzoneRadius = DefaultDeadzonePx)
        {
            if (float.IsNaN(cursorX) || float.IsInfinity(cursorX)) cursorX = 0f;
            if (float.IsNaN(cursorY) || float.IsInfinity(cursorY)) cursorY = 0f;
            if (float.IsNaN(deadzoneRadius) || float.IsInfinity(deadzoneRadius)) deadzoneRadius = 0f;
            cursorX = SimMath.Sanitize(cursorX); cursorY = SimMath.Sanitize(cursorY); deadzoneRadius = SimMath.Sanitize(deadzoneRadius);
            if (sectorCount <= 0) return -1;
            float distSq = cursorX * cursorX + cursorY * cursorY;
            if (distSq < deadzoneRadius * deadzoneRadius) return -1;

            // Clockwise angle from +Y (12 o'clock): atan2(x, y) in degrees normalized to [0, 360)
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

        /// <summary>
        /// Center angle (clockwise degrees from 12 o'clock) for sector i out of count.
        /// </summary>
        public static float ComputeSectorAngleDeg(int index, int count)
        {
            if (count <= 0) return 0f;
            return (360f / count) * index;
        }

        /// <summary>
        /// Computes 2D UI offset (x, y) on a circle of given radius for sector index (0 = top).
        /// </summary>
        public static void ComputeSectorPosition(int index, int count, float radius, out float x, out float y)
        {
            if (float.IsNaN(radius) || float.IsInfinity(radius)) radius = 0f;
            radius = SimMath.Sanitize(radius);
            float deg = ComputeSectorAngleDeg(index, count);
            double rad = deg * (Math.PI / 180.0);
            x = (float)(Math.Sin(rad) * radius);
            y = (float)(Math.Cos(rad) * radius);
        }

        /// <summary>
        /// Clamps virtual cursor vector inside max radius.
        /// </summary>
        public static void ClampCursor(ref float x, ref float y, float maxRadius = MaxVirtualCursorRadiusPx)
        {
            if (float.IsNaN(maxRadius) || float.IsInfinity(maxRadius)) maxRadius = 0f;
            maxRadius = SimMath.Sanitize(maxRadius);
            float lenSq = x * x + y * y;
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
            if (float.IsNaN(holdDurationSec) || float.IsInfinity(holdDurationSec)) holdDurationSec = 0f;
            if (float.IsNaN(cursorDisplacementPx) || float.IsInfinity(cursorDisplacementPx)) cursorDisplacementPx = 0f;
            holdDurationSec = SimMath.Sanitize(holdDurationSec); cursorDisplacementPx = SimMath.Sanitize(cursorDisplacementPx);
            return holdDurationSec > 0f
                && holdDurationSec <= QuickTapMaxDurationSec
                && cursorDisplacementPx <= QuickTapMaxMovePx;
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
                case RadialContextKind.Ally: return RadialActionId.AllyFollow;
                default: return RadialActionId.None;
            }
        }

        /// <summary>
        /// Computes safe tactical slow-motion time scale. Never unpauses a paused game (currentScale <= 0.01f).
        /// </summary>
        public static float ComputeSlowMoScale(float requestedScale, float currentScale, bool isPausedOrMenu)
        {
            if (float.IsNaN(requestedScale) || float.IsInfinity(requestedScale)) requestedScale = 0f;
            if (float.IsNaN(currentScale) || float.IsInfinity(currentScale)) currentScale = 0f;
            requestedScale = SimMath.Sanitize(requestedScale); currentScale = SimMath.Sanitize(currentScale);
            if (isPausedOrMenu || currentScale <= 0.01f)
                return currentScale;

            float clamped = requestedScale;
            if (clamped < MinSlowMoScale) clamped = MinSlowMoScale;
            if (clamped > MaxSlowMoScale) clamped = MaxSlowMoScale;
            return clamped < currentScale ? clamped : currentScale;
        }
    }
}
