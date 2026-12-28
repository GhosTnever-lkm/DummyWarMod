using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Tactics;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace DummyWarMod.Diagnostics
{
    /// <summary>
    /// Centralized diagnostic & reflection verification layer:
    /// 1. Replaces silent empty catch blocks with rate-limited, context-tagged exception logging
    ///    (unwraps TargetInvocationException, logs first hit immediately, and throttles repeats per site
    ///    so 60Hz FixedUpdate/Update loops never spam LogOutput.log while NEVER hiding real bugs).
    /// 2. Validates every private/internal/patched game Type, ConstructorInfo, FieldInfo (including FieldType),
    ///    PropertyInfo (including getter/setter), MethodInfo (with explicit Type[] overload signatures),
    ///    and compiled TacticalReflectionCache delegate/FieldRef at plugin startup (Plugin.Awake)
    ///    before Harmony patches or gameplay ticks run.
    /// 3. Separates Critical vs Optional (non-critical) bindings so game updates report exact degradation scope.
    /// </summary>
    public static class ModDiagnostics
    {
        private sealed class SiteEntry
        {
            public int TotalCount;
            public int SuppressedSinceLastLog;
            public long NextLogTicks;
        }

        private static readonly object sync = new object();
        private const int MaxTrackedSites = 256;
        private const string OverflowSiteKey = "__OverflowSites__";
        private static readonly Dictionary<string, SiteEntry> sites = new Dictionary<string, SiteEntry>(64);
        private static readonly long ThrottleIntervalTicks = TimeSpan.FromSeconds(15).Ticks;

        public static int TotalCaughtExceptions { get; private set; }
        public static int UniqueCaughtSites { get; private set; }

        /// <summary>
        /// Clears per-site throttle entries (safe to call on scene transitions/unloads).
        /// </summary>
        public static void ResetCaughtStats()
        {
            lock (sync)
            {
                sites.Clear();
                TotalCaughtExceptions = 0;
                UniqueCaughtSites = 0;
            }
        }

        public static bool ReflectionHealthy { get; private set; }
        public static bool CriticalHealthy { get; private set; }
        public static int VerifiedBindingsCount { get; private set; }
        public static int MissingBindingsCount { get; private set; }
        public static int CriticalMissingCount { get; private set; }
        public static int NonCriticalMissingCount { get; private set; }
        public static int AmbiguousBindingsCount { get; private set; }
        public static readonly List<string> MissingBindings = new List<string>();
        public static readonly List<string> CriticalMissingBindings = new List<string>();
        public static readonly List<string> NonCriticalMissingBindings = new List<string>();

        public static void LogCaught(string site, Exception ex)
        {
            if (ex is TargetInvocationException tie && tie.InnerException != null)
            {
                ex = tie.InnerException;
            }

            string key = site ?? "UnknownSite";
            bool shouldLog = false;
            int suppressed = 0;
            int totalForSite = 0;

            long nowTicks = DateTime.UtcNow.Ticks;
            lock (sync)
            {
                TotalCaughtExceptions++;
                if (!sites.TryGetValue(key, out SiteEntry entry))
                {
                    if (sites.Count >= MaxTrackedSites)
                    {
                        key = OverflowSiteKey;
                        if (sites.TryGetValue(key, out entry))
                        {
                            entry.TotalCount++;
                            totalForSite = entry.TotalCount;
                            if (nowTicks >= entry.NextLogTicks)
                            {
                                suppressed = entry.SuppressedSinceLastLog;
                                entry.SuppressedSinceLastLog = 0;
                                entry.NextLogTicks = nowTicks + ThrottleIntervalTicks;
                                shouldLog = true;
                            }
                            else
                            {
                                entry.SuppressedSinceLastLog++;
                            }
                        }
                        else
                        {
                            entry = new SiteEntry { TotalCount = 1, SuppressedSinceLastLog = 0, NextLogTicks = nowTicks + ThrottleIntervalTicks };
                            sites[key] = entry;
                            UniqueCaughtSites = sites.Count;
                            shouldLog = true;
                            totalForSite = 1;
                        }
                    }
                    else
                    {
                        entry = new SiteEntry { TotalCount = 1, SuppressedSinceLastLog = 0, NextLogTicks = nowTicks + ThrottleIntervalTicks };
                        sites[key] = entry;
                        UniqueCaughtSites = sites.Count;
                        shouldLog = true;
                        totalForSite = 1;
                    }
                }
                else
                {
                    entry.TotalCount++;
                    totalForSite = entry.TotalCount;
                    if (nowTicks >= entry.NextLogTicks)
                    {
                        suppressed = entry.SuppressedSinceLastLog;
                        entry.SuppressedSinceLastLog = 0;
                        entry.NextLogTicks = nowTicks + ThrottleIntervalTicks;
                        shouldLog = true;
                    }
                    else
                    {
                        entry.SuppressedSinceLastLog++;
                    }
                }
            }

            if (shouldLog)
            {
                string errText = ex != null ? $"{ex.GetType().Name}: {ex.Message}" : "Unknown exception";
                string repeatSuffix = suppressed > 0 ? $" [+{suppressed} suppressed, total={totalForSite}]" : "";
                Plugin.Log?.LogWarning($"[Diagnostics:{key}] Handled exception — {errText}{repeatSuffix}");
            }
        }

        /// <summary>
        /// Validates all reflection & Harmony patch targets used across DummyWarMod at startup.
        /// Every method check supplies explicit parameter Type[] to detect overload changes or AmbiguousMatchException.
        /// Every field check validates FieldType to detect type drift across DummyWar updates.
        /// </summary>
        public static bool ValidateStartupReflection()
        {
            VerifiedBindingsCount = 0;
            MissingBindingsCount = 0;
            CriticalMissingCount = 0;
            NonCriticalMissingCount = 0;
            AmbiguousBindingsCount = 0;
            MissingBindings.Clear();
            CriticalMissingBindings.Clear();
            NonCriticalMissingBindings.Clear();

            void RecordMissing(string label, bool critical, string reason = null)
            {
                string entry = string.IsNullOrEmpty(reason) ? label : $"{label} [{reason}]";
                MissingBindingsCount++;
                MissingBindings.Add(entry);
                if (critical)
                {
                    CriticalMissingCount++;
                    CriticalMissingBindings.Add(entry);
                    Plugin.Log?.LogError($"[ReflectionCheck] MISSING CRITICAL BINDING: {entry}");
                }
                else
                {
                    NonCriticalMissingCount++;
                    NonCriticalMissingBindings.Add(entry);
                    Plugin.Log?.LogWarning($"[ReflectionCheck] MISSING OPTIONAL BINDING (safe degradation): {entry}");
                }
            }

            void Check(string label, object member, bool critical = true)
            {
                if (member != null)
                {
                    VerifiedBindingsCount++;
                }
                else
                {
                    RecordMissing(label, critical);
                }
            }

            void CheckFlag(string label, bool ok, bool critical = true)
            {
                if (ok)
                {
                    VerifiedBindingsCount++;
                }
                else
                {
                    RecordMissing(label, critical, "flag=false");
                }
            }

            void Field(Type t, string name, Type expectedType = null, bool critical = true)
            {
                string label = $"{t?.Name ?? "<null>"}.{name} (Field)";
                if (t == null)
                {
                    RecordMissing(label, critical, "declaring type missing");
                    return;
                }
                FieldInfo fi = null;
                try
                {
                    fi = AccessTools.Field(t, name);
                }
                catch (Exception ex)
                {
                    RecordMissing(label, critical, $"{ex.GetType().Name}: {ex.Message}");
                    return;
                }
                if (fi == null)
                {
                    RecordMissing(label, critical);
                    return;
                }
                if (expectedType != null && !expectedType.IsAssignableFrom(fi.FieldType))
                {
                    RecordMissing(label, critical, $"type drift: expected {expectedType.Name}, got {fi.FieldType.Name}");
                    return;
                }
                VerifiedBindingsCount++;
            }

            void Prop(Type t, string name, Type expectedType = null, bool requireGetter = true, bool requireSetter = false, bool critical = true)
            {
                string label = $"{t?.Name ?? "<null>"}.{name} (Property)";
                if (t == null)
                {
                    RecordMissing(label, critical, "declaring type missing");
                    return;
                }
                PropertyInfo pi = null;
                try
                {
                    pi = AccessTools.Property(t, name);
                }
                catch (Exception ex)
                {
                    RecordMissing(label, critical, $"{ex.GetType().Name}: {ex.Message}");
                    return;
                }
                if (pi == null)
                {
                    RecordMissing(label, critical);
                    return;
                }
                if (expectedType != null && !expectedType.IsAssignableFrom(pi.PropertyType))
                {
                    RecordMissing(label, critical, $"type drift: expected {expectedType.Name}, got {pi.PropertyType.Name}");
                    return;
                }
                if (requireGetter && pi.GetGetMethod(true) == null)
                {
                    RecordMissing(label, critical, "getter missing");
                    return;
                }
                if (requireSetter && pi.GetSetMethod(true) == null)
                {
                    RecordMissing(label, critical, "setter missing");
                    return;
                }
                VerifiedBindingsCount++;
            }

            void Method(Type t, string name, Type[] args, bool critical = true)
            {
                string label = $"{t?.Name ?? "<null>"}.{name} (Method)";
                if (t == null)
                {
                    RecordMissing(label, critical, "declaring type missing");
                    return;
                }
                if (args != null)
                {
                    for (int i = 0; i < args.Length; i++)
                    {
                        if (args[i] == null)
                        {
                            RecordMissing(label, critical, $"param[{i}] nested type missing");
                            return;
                        }
                    }
                }
                try
                {
                    MethodInfo mi = AccessTools.Method(t, name, args ?? Type.EmptyTypes);
                    if (mi != null)
                    {
                        VerifiedBindingsCount++;
                    }
                    else
                    {
                        RecordMissing(label, critical);
                    }
                }
                catch (AmbiguousMatchException)
                {
                    AmbiguousBindingsCount++;
                    RecordMissing(label, critical, "AmbiguousMatchException");
                }
                catch (Exception ex)
                {
                    RecordMissing(label, critical, $"{ex.GetType().Name}: {ex.Message}");
                }
            }

            void Ctor(Type t, Type[] args, bool critical = true)
            {
                string label = $"{t?.Name ?? "<null>"}..ctor({args?.Length ?? 0}) (Ctor)";
                if (t == null)
                {
                    RecordMissing(label, critical, "declaring type missing");
                    return;
                }
                try
                {
                    ConstructorInfo ci = AccessTools.Constructor(t, args ?? Type.EmptyTypes);
                    if (ci != null)
                    {
                        VerifiedBindingsCount++;
                    }
                    else
                    {
                        RecordMissing(label, critical);
                    }
                }
                catch (AmbiguousMatchException)
                {
                    AmbiguousBindingsCount++;
                    RecordMissing(label, critical, "AmbiguousMatchException");
                }
                catch (Exception ex)
                {
                    RecordMissing(label, critical, $"{ex.GetType().Name}: {ex.Message}");
                }
            }

            // =====================================================================
            // 1. BattleDirector (Autopilot, GunCam, PlayerPossession, TestLab)
            // =====================================================================
            Type tBd = typeof(BattleDirector);
            Field(tBd, "view", typeof(Camera), critical: true);
            Field(tBd, "camYaw", typeof(float), critical: true);
            Field(tBd, "camPitch", typeof(float), critical: true);
            Field(tBd, "aimBlend", typeof(float), critical: true);
            Field(tBd, "aimOn", typeof(bool), critical: true);
            Field(tBd, "crouchOn", typeof(bool), critical: false);
            Field(tBd, "runOn", typeof(bool), critical: false);
            Field(tBd, "proneOn", typeof(bool), critical: false);
            Field(tBd, "leanNow", typeof(float), critical: false);
            Field(tBd, "aimPoint", typeof(Vector3), critical: false);
            Field(tBd, "lastOwnShot", typeof(float), critical: false);
            Field(tBd, "shake", typeof(float), critical: false);
            Field(tBd, "punch", typeof(Vector3), critical: false);
            Field(tBd, "punchVelocity", typeof(Vector3), critical: false);
            Field(tBd, "climbPending", typeof(float), critical: false);
            Field(tBd, "yawPending", typeof(float), critical: false);
            Field(tBd, "cheek", typeof(Vector3), critical: false);
            Field(tBd, "cheekSet", typeof(bool), critical: false);
            Field(tBd, "eyes", typeof(Vector3), critical: false);
            Field(tBd, "eyesVelocity", typeof(Vector3), critical: false);
            Field(tBd, "eyesLast", typeof(Vector3), critical: false);
            Field(tBd, "eyesSet", typeof(bool), critical: false);
            Field(tBd, "lastHealth", typeof(float), critical: false);
            Field(tBd, "bandagePressedAt", typeof(float), critical: false);
            Field(tBd, "injectPressedAt", typeof(float), critical: false);
            Field(tBd, "medicPressedAt", typeof(float), critical: false);
            Field(tBd, "prisonPoint", typeof(Vector3[]), critical: false);
            Method(tBd, "ShowOwnHead", new[] { typeof(bool), typeof(bool) }, critical: false);
            Method(tBd, "Pocket", new[] { typeof(RagdollBody), typeof(Vector3), typeof(bool) }, critical: false);
            Method(tBd, "Possess", new[] { typeof(CombatBrain) }, critical: true);
            Method(tBd, "Control", Type.EmptyTypes, critical: true);
            Method(tBd, "DecideSurrender", new[] { typeof(CombatBrain) }, critical: true);
            Method(tBd, "FindPrison", new[] { typeof(int) }, critical: false);
            Method(tBd, "PrisonSlot", new[] { typeof(int) }, critical: false);
            Method(tBd, "Arrive", new[] { typeof(CombatBrain) }, critical: false);
            Method(tBd, "CaptorFor", new[] { typeof(CombatBrain), typeof(CombatBrain) }, critical: false); // overloaded (2-arg vs 3-arg)
            Method(tBd, "CaptorFor", new[] { typeof(CombatBrain), typeof(CombatBrain), typeof(bool) }, critical: false);

            // =====================================================================
            // 2. ArenaTarget & Physiology (Anatomy, Medical, Lethality, Death Physics, Dismemberment)
            // =====================================================================
            Type tAt = typeof(ArenaTarget);
            Field(tAt, "armourLooked", typeof(bool), critical: true);
            Field(tAt, "armoured", typeof(bool), critical: true);
            Field(tAt, "plate", typeof(bool), critical: true);
            Field(tAt, "helmet", typeof(bool), critical: true);
            Field(tAt, "trauma", typeof(float), critical: true);
            Field(tAt, "bleeding", typeof(WoundBleeding), critical: true);
            Field(tAt, "heartFailsAt", typeof(float), critical: true);
            Field(tAt, "deathFade", typeof(float), critical: false);
            Field(tAt, "spasm", typeof(float), critical: false);
            Field(tAt, "fencing", typeof(bool), critical: false);
            Field(tAt, "twitches", typeof(int), critical: false);
            Field(tAt, "nextTwitch", typeof(float), critical: false);
            Field(tAt, "ResidualReflexSeconds", typeof(float), critical: false);
            Field(tAt, "leanNow", typeof(float), critical: false);
            Method(tAt, "LookArmour", Type.EmptyTypes, critical: true);
            Method(tAt, "Initialize", new[] { typeof(RagdollBody), typeof(Vector3) }, critical: true);
            Method(tAt, "UpdateHealth", Type.EmptyTypes, critical: true);
            Method(tAt, "Enter", new[] { typeof(ActiveRagdollPhase) }, critical: true);
            Method(tAt, "Die", new[] { typeof(DeathCause) }, critical: true);
            Method(tAt, "FixedUpdate", Type.EmptyTypes, critical: true);
            Method(tAt, "DriveStandingPose", Type.EmptyTypes, critical: false);
            Method(tAt, "Drive", new[] { typeof(HitZone), typeof(Quaternion), typeof(float), typeof(float), typeof(float), typeof(float), typeof(float) }, critical: false);
            Method(tAt, "LoseLimb", new[] { typeof(HitZone) }, critical: true);
            Method(tAt, "Hit", new[] { typeof(HitZone), typeof(Vector3), typeof(Vector3), typeof(Vector3), typeof(float) }, critical: true);
            Method(tAt, "Blast", new[] { typeof(Vector3), typeof(float) }, critical: true);
            Method(tAt, "Stops", new[] { typeof(HitZone), typeof(Vector3), typeof(Vector3), typeof(float) }, critical: true);
            Method(tAt, "Blunt", new[] { typeof(HitZone), typeof(Vector3), typeof(Vector3), typeof(float), typeof(ArenaTarget.Protection) }, critical: true);
            Method(tAt, "BreakBone", new[] { typeof(HitZone), typeof(Vector3), typeof(Vector3), typeof(float) }, critical: true);
            Method(tAt, "Mangle", new[] { typeof(HitZone), typeof(Vector3), typeof(Vector3) }, critical: true);
            Method(tAt, "ApplyBloodLoss", new[] { typeof(float) }, critical: true);
            Method(tAt, "Freeze", Type.EmptyTypes, critical: true);
            Method(tAt, "MakeStatic", Type.EmptyTypes, critical: true);

            Method(typeof(Physiology), "Wound", new[] { typeof(Organ), typeof(float) }, critical: true);
            Method(typeof(Physiology), "Bleed", new[] { typeof(float) }, critical: true);
            Field(typeof(Physiology), "heartTarget", typeof(float), critical: false);

            // =====================================================================
            // 3. CombatBrain (Tactical AI, Pathfinding, Cover, Suppression, CASEVAC, Prisoners, Self-Aid)
            // =====================================================================
            Type tCb = typeof(CombatBrain);
            Type tOrdersRef = typeof(CombatOrders).MakeByRefType();
            Field(tCb, "target", typeof(ArenaTarget), critical: true);
            Field(tCb, "cover", typeof(CoverPoint), critical: true);
            Field(tCb, "path", typeof(NavMeshPath), critical: true);
            Field(tCb, "corners", typeof(Vector3[]), critical: true);
            Field(tCb, "cornerCount", typeof(int), critical: true);
            Field(tCb, "corner", typeof(int), critical: true);
            Field(tCb, "destination", typeof(Vector3), critical: true);
            Field(tCb, "hasDestination", typeof(bool), critical: true);
            Field(tCb, "nextPath", typeof(float), critical: true);
            Field(tCb, "lastPathAt", typeof(float), critical: true);
            Field(tCb, "pathsThisStep", typeof(int), critical: true);
            Field(tCb, "pathStep", typeof(int), critical: true);
            Field(tCb, "avoidPush", typeof(Vector3), critical: true);
            Field(tCb, "nextAvoid", typeof(float), critical: true);
            Field(tCb, "nextVaultLook", typeof(float), critical: false);
            Field(tCb, "giveWay", typeof(float), critical: false);
            Field(tCb, "casualty", typeof(CombatBrain), critical: true);
            Field(tCb, "dragging", typeof(CombatBrain), critical: true);
            Field(tCb, "rescuer", typeof(CombatBrain), critical: true);
            Field(tCb, "nextCasualtyLook", typeof(float), critical: false);
            Field(tCb, "rescueBlockUntil", typeof(float), critical: false);
            Field(tCb, "rescuedAt", typeof(float), critical: false);
            Field(tCb, "rescueTriedAt", typeof(float), critical: false);
            Field(tCb, "heardAt", typeof(Vector3), critical: true);
            Field(tCb, "heardTime", typeof(float), critical: true);
            Field(tCb, "enemy", typeof(CombatBrain), critical: true);
            Field(tCb, "enemyLastSeen", typeof(Vector3), critical: true);
            Field(tCb, "enemySeenAt", typeof(float), critical: true);
            Field(tCb, "enemyAcquiredAt", typeof(float), critical: true);
            Field(tCb, "seenPart", typeof(int), critical: true);
            Field(tCb, "panicUntil", typeof(float), critical: true);
            Field(tCb, "nextGrenadeLook", typeof(float), critical: true);
            Field(tCb, "aid", null, critical: true); // private nested enum CombatBrain.Aid
            Field(tCb, "aidTime", typeof(float), critical: true);
            Field(tCb, "aidDuration", typeof(float), critical: true);
            Prop(tCb, "Suppression", typeof(float), requireGetter: true, requireSetter: true, critical: true);
            Prop(tCb, "Danger", typeof(Vector3), requireGetter: true, requireSetter: false, critical: true);

            // CombatBrain called delegates & Harmony patch targets (ALL with explicit Type[]!)
            Method(tCb, "ThrowGrenade", new[] { typeof(Vector3) }, critical: true);
            Method(tCb, "Release", Type.EmptyTypes, critical: true); // overloaded (0-arg vs 2-arg)
            Method(tCb, "CallCoveringFire", new[] { typeof(float) }, critical: true);
            Method(tCb, "EndAid", Type.EmptyTypes, critical: true);
            Method(tCb, "Enter", new[] { typeof(CombatBrain.Mode) }, critical: true);
            Method(tCb, "Clear", new[] { typeof(Vector3), typeof(Vector3), typeof(RagdollBody) }, critical: true);
            Method(tCb, "Steer", new[] { typeof(Vector3), tOrdersRef }, critical: true);
            Method(tCb, "InCoverFrom", new[] { typeof(Vector3) }, critical: true);
            Method(tCb, "CanSee", new[] { typeof(Vector3), typeof(CombatBrain) }, critical: true);
            Method(tCb, "SelfAid", new[] { tOrdersRef }, critical: true);
            Method(tCb, "AidStep", new[] { typeof(float) }, critical: true);
            Method(tCb, "Fight", new[] { tOrdersRef }, critical: true);
            Method(tCb, "GoProneWhenPinned", new[] { tOrdersRef }, critical: true);
            Method(tCb, "AimWithError", new[] { typeof(Vector3), typeof(float) }, critical: true);
            Method(tCb, "Panic", new[] { tOrdersRef }, critical: true);
            Method(tCb, "FindCasualty", Type.EmptyTypes, critical: true);
            Method(tCb, "StartDrag", new[] { typeof(CombatBrain) }, critical: true);
            Method(tCb, "TryGrenade", Type.EmptyTypes, critical: true);
            Method(tCb, "ConsiderSurrender", Type.EmptyTypes, critical: true);
            Method(tCb, "Surrender", Type.EmptyTypes, critical: true);
            Method(tCb, "Captured", new[] { tOrdersRef }, critical: true);
            Method(tCb, "NextCorner", new[] { typeof(Vector3) }, critical: true);
            Method(tCb, "Avoid", new[] { tOrdersRef }, critical: true);
            Method(tCb, "Crowded", new[] { typeof(CoverPoint) }, critical: true);
            Method(tCb, "Advance", new[] { tOrdersRef }, critical: true);
            Method(tCb, "WantsSelfAid", Type.EmptyTypes, critical: true);
            Method(tCb, "Tick", Type.EmptyTypes, critical: true);
            Method(tCb, "Shoot", new[] { typeof(Vector3), typeof(float) }, critical: true);
            Method(tCb, "ClearOfFriends", new[] { typeof(Vector3), typeof(Vector3), typeof(float) }, critical: true);
            Method(tCb, "HearShot", new[] { typeof(Vector3), typeof(ArenaTarget) }, critical: true);
            Method(tCb, "MedBandage", new[] { typeof(CombatBrain), typeof(HitZone) }, critical: true);
            Method(tCb, "MedTourniquet", new[] { typeof(CombatBrain), typeof(HitZone) }, critical: true);
            Method(tCb, "MedTransfusion", new[] { typeof(CombatBrain) }, critical: true);
            Method(tCb, "MedSeal", new[] { typeof(CombatBrain) }, critical: true);
            Method(tCb, "MedNeedle", new[] { typeof(CombatBrain) }, critical: true);
            Method(tCb, "MedSplint", new[] { typeof(CombatBrain), typeof(HitZone) }, critical: true);
            Method(tCb, "MedInject", new[] { typeof(CombatBrain) }, critical: true);

            // =====================================================================
            // 4. Ballistics & Ballistics.Round
            // =====================================================================
            Type tBal = typeof(Ballistics);
            Type tRound = AccessTools.Inner(tBal, "Round");
            Check("Ballistics.Round (InnerType)", tRound, critical: true);
            Method(tBal, "Awake", Type.EmptyTypes, critical: false);
            Method(tBal, "Fire", new[] { typeof(ArenaTarget), typeof(Vector3), typeof(Vector3), typeof(WeaponDef), typeof(bool), typeof(Vector3), typeof(bool) }, critical: true);
            Method(tBal, "Draw", new[] { tRound, typeof(Transform) }, critical: false);
            Method(tBal, "Step", new[] { tRound, typeof(float) }, critical: true);
            Method(tBal, "Segment", new[] { tRound, typeof(Vector3), typeof(Vector3), typeof(Vector3).MakeByRefType() }, critical: true);
            Method(tBal, "Finish", new[] { tRound }, critical: true);
            Field(tBal, "StreakTime", typeof(float), critical: false);
            Field(tBal, "TracerLimit", typeof(int), critical: false);
            Field(tRound, "Position", typeof(Vector3), critical: true);
            Field(tRound, "Velocity", typeof(Vector3), critical: true);
            Field(tRound, "Drag", typeof(float), critical: true);
            Field(tRound, "Mass", typeof(float), critical: true);
            Field(tRound, "Done", typeof(bool), critical: true);
            Field(tRound, "End", typeof(string), critical: true);
            Field(tRound, "Fragment", typeof(bool), critical: true);
            Field(tRound, "Last", typeof(HitZone), critical: true);
            Field(tRound, "Travelled", typeof(float), critical: false);
            Field(tRound, "Age", typeof(float), critical: false);
            Field(tRound, "Pellet", typeof(bool), critical: false);
            Field(tRound, "Color", typeof(Color), critical: false);
            Field(tRound, "Line", typeof(LineRenderer), critical: false);
            Field(tRound, "Tracer", typeof(bool), critical: false);

            // =====================================================================
            // 5. CaptureMode, CapturePoint, ReconstructionDemo, SceneFlow, Input & Editor
            // =====================================================================
            Field(typeof(CaptureMode), "stuck", typeof(Dictionary<CapturePoint, float>[]), critical: true);
            Field(typeof(ReconstructionDemo), "traces", typeof(BloodTracePool), critical: false);
            Method(typeof(CaptureMode), "Send", new[] { typeof(CombatBrain), typeof(CapturePoint), typeof(bool), typeof(bool), typeof(Vector3), typeof(CaptureMode.Assault) }, critical: true);
            Method(typeof(CaptureMode), "Think", new[] { typeof(int) }, critical: true);
            Method(typeof(CapturePoint), "Push", new[] { typeof(float) }, critical: true);

            Field(typeof(ReconstructionDemo), "Dismemberment", typeof(bool), critical: false);
            Method(typeof(ReconstructionDemo), "Awake", Type.EmptyTypes, critical: true);
            Method(typeof(ReconstructionDemo), "Detonate", new[] { typeof(Vector3), typeof(ArenaTarget), typeof(float), typeof(float) }, critical: true);
            Method(typeof(ReconstructionDemo), "Sense", new[] { typeof(ArenaTarget), typeof(Vector3), typeof(Vector3) }, critical: true);
            Method(typeof(ReconstructionDemo), "ApplyShot", new[] { typeof(HitZone), typeof(Vector3), typeof(Vector3), typeof(Vector3), typeof(float), typeof(bool) }, critical: true); // overloaded (4-arg vs 6-arg)

            Field(typeof(SceneFlow), "Maps", typeof((string, string, string)[]), critical: false);
            Method(typeof(SceneFlow), "ToBattle", new[] { typeof(string) }, critical: false);
            Method(typeof(LoadingScreen), "Load", new[] { typeof(string), typeof(bool) }, critical: false);
            Method(typeof(SandboxEditor), "Hold", new[] { typeof(bool) }, critical: false);
            Method(typeof(Keys), "Down", new[] { typeof(Keys.Act) }, critical: true);

            // =====================================================================
            // 6. VFX, Optics, Blood, Atmosphere, UltraLook, Optimization & UI
            // =====================================================================
            Field(typeof(ShotEffects), "flashLight", typeof(Light), critical: false);
            Field(typeof(ShotEffects), "chips", typeof(ParticleSystem), critical: false);
            Field(typeof(ShotEffects), "gunSmoke", typeof(ParticleSystem), critical: false);
            Field(typeof(ShotEffects), "dust", typeof(ParticleSystem), critical: false);
            Field(typeof(ShotEffects), "sparks", typeof(ParticleSystem), critical: false);
            Method(typeof(ShotEffects), "Impact", new[] { typeof(RaycastHit), typeof(Vector3) }, critical: false);
            Method(typeof(ShotEffects), "Flash", new[] { typeof(Vector3), typeof(Vector3), typeof(float), typeof(ShotEffects.Muzzle), typeof(float) }, critical: false); // overloaded (3 overloads)
            Method(typeof(ShotEffects), "LateUpdate", Type.EmptyTypes, critical: false);

            Field(typeof(ScopeSight), "image", typeof(RenderTexture), critical: false);
            Field(typeof(ScopeSight), "view", typeof(Camera), critical: false);
            Field(typeof(ScopeSight), "material", typeof(Material), critical: false);
            Field(typeof(ScopeSight), "eyepiece", typeof(MeshRenderer), critical: false);
            Method(typeof(ScopeSight), "LateUpdate", Type.EmptyTypes, critical: false);

            Field(typeof(UltraLook), "m", typeof(Material), critical: false);
            Field(typeof(UltraLook), "sun", typeof(Light), critical: false);
            Field(typeof(UltraLook), "sunIntensity", typeof(float), critical: false);
            Field(typeof(UltraLook), "sunStrength", typeof(float), critical: false);
            Field(typeof(UltraLook), "ambient", typeof(float), critical: false);
            Field(typeof(UltraLook), "sunColour", typeof(Color), critical: false);
            Field(typeof(UltraLook), "sunShadows", typeof(LightShadows), critical: false);
            Field(typeof(UltraLook), "shadowDistance", typeof(float), critical: false);
            Field(typeof(UltraLook), "raised", typeof(bool), critical: false);
            Method(typeof(UltraLook), "Keep", new[] { typeof(Camera) }, critical: false);
            Method(typeof(UltraLook), "OnRenderImage", new[] { typeof(RenderTexture), typeof(RenderTexture) }, critical: false);
            Method(typeof(UltraLook), "Sun", new[] { typeof(bool) }, critical: false);
            Method(typeof(UltraLook), "Restore", Type.EmptyTypes, critical: false);

            Field(typeof(GameMenu), "settingsPanel", typeof(RectTransform), critical: false);
            Field(typeof(GameMenu), "settingsPages", typeof(List<RectTransform>), critical: false);
            Field(typeof(GameMenu), "settingsTabButtons", typeof(List<UIKit.ButtonParts>), critical: false);
            Method(typeof(GameMenu), "ShowSettingsTab", new[] { typeof(int), typeof(bool) }, critical: false);
            Method(typeof(GameMenu), "RebuildSettings", Type.EmptyTypes, critical: false);
            Method(typeof(GameMenu), "Update", Type.EmptyTypes, critical: false);
            Method(typeof(GameMenu), "ApplySettings", Type.EmptyTypes, critical: false);
            Method(typeof(GameMenu), "BuildSettings", Type.EmptyTypes, critical: false);
            Method(typeof(GameSettings), "Resolutions", Type.EmptyTypes, critical: false);
            Method(typeof(GameSettings), "ResolutionNames", Type.EmptyTypes, critical: false);
            Method(typeof(GameSettings), "Apply", new[] { typeof(bool) }, critical: false);
            Field(typeof(CommandWheel), "director", typeof(BattleDirector), critical: false);
            Field(typeof(CommandWheel), "chosen", typeof(int), critical: false);
            Field(typeof(CommandWheel), "aimAtOpen", typeof(Vector3), critical: false);
            Method(typeof(CommandWheel), "Update", Type.EmptyTypes, critical: false);
            Method(typeof(CommandWheel), "Give", new[] { typeof(CombatBrain), typeof(CommandOrders.Kind) }, critical: false);
            Method(typeof(CommandOrders), "Give", new[] { typeof(CombatBrain), typeof(CommandOrders.Kind), typeof(Vector3) }, critical: false);
            Method(typeof(CommandOrders), "Apply", new[] { typeof(int) }, critical: false);

            Method(typeof(UniformSkin), "SetCoarse", new[] { typeof(bool) }, critical: false);
            Type tWound = AccessTools.Inner(typeof(FleshDamage), "Wound");
            Check("FleshDamage.Wound (InnerType)", tWound, critical: false);
            Field(tWound, "Radius", typeof(float), critical: false);
            Field(tWound, "Exit", typeof(bool), critical: false);

            Type tSkin = AccessTools.Inner(typeof(FleshDamage), "Skin");
            Check("FleshDamage.Skin (InnerType)", tSkin, critical: false);
            Field(tSkin, "Zone", typeof(HitZone), critical: false);
            Field(tSkin, "Wounds", typeof(ICollection), critical: false);

            Method(typeof(FleshDamage), "FixedUpdate", Type.EmptyTypes, critical: false);
            Method(typeof(FleshDamage), "RegisterHit", new[] { typeof(HitZone), typeof(Vector3), typeof(Vector3), typeof(Vector3), typeof(bool), typeof(float) }, critical: false);
            Method(typeof(FleshDamage), "Crater", new[] { tWound, typeof(Vector3), typeof(Vector3) }, critical: false);
            Method(typeof(FleshDamage), "Stamp", new[] { tSkin, typeof(Vector3), typeof(float), typeof(float), typeof(float) }, critical: false);
            Method(typeof(FleshDamage), "Stump", new[] { typeof(HitZone), typeof(Vector3), typeof(Vector3) }, critical: false);

            Method(typeof(RagdollBody), "Part", new[] { typeof(string), typeof(BodyRegion), typeof(Vector3), typeof(Vector3), typeof(float), typeof(bool), typeof(PhysicMaterial), typeof(bool) }, critical: true);

            Field(typeof(Atmosphere), nameof(Atmosphere.SkyMaterial), typeof(Material), critical: false);
            Field(typeof(Atmosphere), nameof(Atmosphere.Zenith), typeof(Color), critical: false);
            Field(typeof(Atmosphere), nameof(Atmosphere.Horizon), typeof(Color), critical: false);
            Field(typeof(Atmosphere), nameof(Atmosphere.Dust), typeof(Color), critical: false);
            Field(typeof(Atmosphere), nameof(Atmosphere.Exposure), typeof(float), critical: false);
            Field(typeof(Atmosphere), "probe", typeof(ReflectionProbe), critical: false);
            Field(typeof(Atmosphere), "nextProbe", typeof(float), critical: false);
            Method(typeof(Atmosphere), "Start", Type.EmptyTypes, critical: false);
            Method(typeof(Atmosphere), "Update", Type.EmptyTypes, critical: false);
            Method(typeof(Atmosphere), "ApplySky", Type.EmptyTypes, critical: false);
            Method(typeof(Atmosphere), "BuildSky", Type.EmptyTypes, critical: false);

            Method(typeof(DistantWar), "Start", Type.EmptyTypes, critical: false);
            Field(typeof(NearLamp), "lamp", typeof(Light), critical: false);
            Method(typeof(NearLamp), "LateUpdate", Type.EmptyTypes, critical: false);
            Method(typeof(Acoustics), "Awake", Type.EmptyTypes, critical: false);
            Method(typeof(BattleUI), "Start", Type.EmptyTypes, critical: false);
            Method(typeof(BootSequence), "Start", Type.EmptyTypes, critical: false);

            Method(typeof(Detail), "Near", new[] { typeof(Vector3), typeof(float) }, critical: false);
            Ctor(typeof(BloodField), new[] { typeof(Vector3), typeof(float), typeof(float), typeof(int), typeof(int) }, critical: false);
            Method(typeof(BloodField), "Step", new[] { typeof(float) }, critical: false);
            Method(typeof(BloodSheets), "Step", new[] { typeof(float) }, critical: false);
            Method(typeof(BloodDroplets), "Emit", new[] { typeof(Vector3), typeof(Vector3), typeof(float), typeof(float), typeof(DropKind), typeof(int), typeof(float), typeof(float), typeof(float), typeof(short), typeof(sbyte) }, critical: false);
            Method(typeof(BloodDroplets), "Draw", Type.EmptyTypes, critical: false);
            Method(typeof(BloodTracePool), "TrackFoot", new[] { typeof(HitZone) }, critical: false);
            Method(typeof(BloodTracePool), "Draw", Type.EmptyTypes, critical: false);
            Method(typeof(CasingSystem), "Eject", new[] { typeof(Vector3), typeof(Transform), typeof(Vector3), typeof(WeaponDef) }, critical: false); // overloaded (3-arg vs 4-arg)
            Method(typeof(CasingSystem), "Update", Type.EmptyTypes, critical: false);

            // =====================================================================
            // 7. Weapons & Audio
            // =====================================================================
            Field(typeof(WeaponCatalog), nameof(WeaponCatalog.All), typeof(WeaponDef[]), critical: true);
            Field(typeof(WeaponDef), "kit", typeof(RifleKit), critical: true);
            Field(typeof(WeaponDef), "looked", typeof(bool), critical: true);
            Prop(typeof(WeaponDef), nameof(WeaponDef.Kit), typeof(RifleKit), requireGetter: true, requireSetter: false, critical: true);
            Field(typeof(CarriedRifle), "shape", typeof(BoxCollider), critical: true);
            Field(typeof(CarriedRifle), "magazineShape", typeof(BoxCollider), critical: true);
            Field(typeof(CarriedRifle), "def", typeof(WeaponDef), critical: true);
            Field(typeof(CarriedRifle), "kit", typeof(RifleKit), critical: true);
            Field(typeof(CarriedRifle), "shapeKnown", typeof(bool), critical: true);
            Field(typeof(CarriedRifle), "drive", typeof(float), critical: true);
            Field(typeof(CarriedRifle), "wallPush", typeof(float), critical: false);
            Field(typeof(CarriedRifle), "<Heat>k__BackingField", typeof(float), critical: false);
            Method(typeof(CarriedRifle), "Drop", new[] { typeof(Vector3), typeof(bool?) }, critical: true);
            Method(typeof(CarriedRifle), "Restore", new[] { typeof(bool) }, critical: true);
            Method(typeof(CarriedRifle), "Fired", new[] { typeof(float) }, critical: true);
            Method(typeof(CarriedRifle), "SetWeapon", new[] { typeof(WeaponDef) }, critical: true);
            Method(typeof(WeaponSounds), "For", new[] { typeof(WeaponDef) }, critical: false);
            Method(typeof(WeaponSounds), "ShotOf", new[] { typeof(WeaponDef), typeof(int), typeof(bool) }, critical: false);

            // =====================================================================
            // 8. Patched UnityEngine APIs (Resolution guard + TestLab determinism/error capture)
            // =====================================================================
            Method(typeof(Screen), nameof(Screen.SetResolution), new[] { typeof(int), typeof(int), typeof(FullScreenMode) }, critical: false);
            Method(typeof(Screen), nameof(Screen.SetResolution), new[] { typeof(int), typeof(int), typeof(FullScreenMode), typeof(RefreshRate) }, critical: false);
            Method(typeof(UnityEngine.Random), nameof(UnityEngine.Random.Range), new[] { typeof(float), typeof(float) }, critical: false);
            Method(typeof(UnityEngine.Random), nameof(UnityEngine.Random.Range), new[] { typeof(int), typeof(int) }, critical: false);
            Method(typeof(UnityEngine.Random), "get_value", Type.EmptyTypes, critical: false);
            Method(typeof(UnityEngine.Random), "get_insideUnitSphere", Type.EmptyTypes, critical: false);
            Method(typeof(UnityEngine.Random), "get_insideUnitCircle", Type.EmptyTypes, critical: false);
            Method(typeof(Debug), nameof(Debug.LogError), new[] { typeof(object) }, critical: false);
            Method(typeof(Debug), nameof(Debug.LogException), new[] { typeof(Exception) }, critical: false);

            // =====================================================================
            // 9. Initialize & verify ALL compiled fast TacticalReflectionCache bindings
            // =====================================================================
            TacticalReflectionCache.Initialize();

            // 9a. Ballistics.Round FieldInfos & FieldRefs
            Check("TacticalReflectionCache.RoundType", TacticalReflectionCache.RoundType, critical: true);
            Check("TacticalReflectionCache.fiRoundPos", TacticalReflectionCache.fiRoundPos, critical: true);
            Check("TacticalReflectionCache.fiRoundVel", TacticalReflectionCache.fiRoundVel, critical: true);
            Check("TacticalReflectionCache.fiRoundDrag", TacticalReflectionCache.fiRoundDrag, critical: true);
            Check("TacticalReflectionCache.fiRoundMass", TacticalReflectionCache.fiRoundMass, critical: true);
            Check("TacticalReflectionCache.fiRoundDone", TacticalReflectionCache.fiRoundDone, critical: true);
            Check("TacticalReflectionCache.fiRoundEnd", TacticalReflectionCache.fiRoundEnd, critical: true);
            Check("TacticalReflectionCache.fiRoundFrag", TacticalReflectionCache.fiRoundFrag, critical: true);
            Check("TacticalReflectionCache.fiRoundLast", TacticalReflectionCache.fiRoundLast, critical: true);
            Check("TacticalReflectionCache.fiRoundTravelled", TacticalReflectionCache.fiRoundTravelled, critical: false);
            Check("TacticalReflectionCache.fiRoundAge", TacticalReflectionCache.fiRoundAge, critical: false);
            Check("TacticalReflectionCache.fiRoundPellet", TacticalReflectionCache.fiRoundPellet, critical: false);
            Check("TacticalReflectionCache.fiRoundColor", TacticalReflectionCache.fiRoundColor, critical: false);
            Check("TacticalReflectionCache.fiRoundLine", TacticalReflectionCache.fiRoundLine, critical: false);
            Check("TacticalReflectionCache.fiRoundTracer", TacticalReflectionCache.fiRoundTracer, critical: false);
            Check("TacticalReflectionCache.RoundPosRef", TacticalReflectionCache.RoundPosRef, critical: true);
            Check("TacticalReflectionCache.RoundVelRef", TacticalReflectionCache.RoundVelRef, critical: true);
            Check("TacticalReflectionCache.RoundDragRef", TacticalReflectionCache.RoundDragRef, critical: true);
            Check("TacticalReflectionCache.RoundMassRef", TacticalReflectionCache.RoundMassRef, critical: true);
            Check("TacticalReflectionCache.RoundDoneRef", TacticalReflectionCache.RoundDoneRef, critical: true);
            Check("TacticalReflectionCache.RoundEndRef", TacticalReflectionCache.RoundEndRef, critical: true);
            Check("TacticalReflectionCache.RoundFragRef", TacticalReflectionCache.RoundFragRef, critical: true);
            Check("TacticalReflectionCache.RoundLastRef", TacticalReflectionCache.RoundLastRef, critical: true);
            Check("TacticalReflectionCache.RoundTravelledRef", TacticalReflectionCache.RoundTravelledRef, critical: false);
            Check("TacticalReflectionCache.RoundAgeRef", TacticalReflectionCache.RoundAgeRef, critical: false);
            Check("TacticalReflectionCache.RoundPelletRef", TacticalReflectionCache.RoundPelletRef, critical: false);
            Check("TacticalReflectionCache.RoundColorRef", TacticalReflectionCache.RoundColorRef, critical: false);
            Check("TacticalReflectionCache.RoundLineRef", TacticalReflectionCache.RoundLineRef, critical: false);
            Check("TacticalReflectionCache.RoundTracerRef", TacticalReflectionCache.RoundTracerRef, critical: false);
            CheckFlag("TacticalReflectionCache.RoundRefsReady", TacticalReflectionCache.RoundRefsReady, critical: true);

            // 9b. CombatBrain FieldRefs & Delegates
            Check("TacticalReflectionCache.BrainTargetRef", TacticalReflectionCache.BrainTargetRef, critical: true);
            Check("TacticalReflectionCache.BrainCoverRef", TacticalReflectionCache.BrainCoverRef, critical: true);
            Check("TacticalReflectionCache.BrainPathRef", TacticalReflectionCache.BrainPathRef, critical: true);
            Check("TacticalReflectionCache.BrainCornersRef", TacticalReflectionCache.BrainCornersRef, critical: true);
            Check("TacticalReflectionCache.BrainCornerCountRef", TacticalReflectionCache.BrainCornerCountRef, critical: true);
            Check("TacticalReflectionCache.BrainCornerRef", TacticalReflectionCache.BrainCornerRef, critical: true);
            Check("TacticalReflectionCache.BrainDestRef", TacticalReflectionCache.BrainDestRef, critical: true);
            Check("TacticalReflectionCache.BrainHasDestRef", TacticalReflectionCache.BrainHasDestRef, critical: true);
            Check("TacticalReflectionCache.BrainNextPathRef", TacticalReflectionCache.BrainNextPathRef, critical: true);
            Check("TacticalReflectionCache.BrainLastPathAtRef", TacticalReflectionCache.BrainLastPathAtRef, critical: true);
            Check("TacticalReflectionCache.BrainPathsThisStepStaticRef", TacticalReflectionCache.BrainPathsThisStepStaticRef, critical: true);
            Check("TacticalReflectionCache.BrainPathStepFrameStaticRef", TacticalReflectionCache.BrainPathStepFrameStaticRef, critical: true);
            Check("TacticalReflectionCache.BrainAvoidPushRef", TacticalReflectionCache.BrainAvoidPushRef, critical: true);
            Check("TacticalReflectionCache.BrainNextAvoidRef", TacticalReflectionCache.BrainNextAvoidRef, critical: true);
            Check("TacticalReflectionCache.BrainNextVaultRef", TacticalReflectionCache.BrainNextVaultRef, critical: false);
            Check("TacticalReflectionCache.BrainGiveWayRef", TacticalReflectionCache.BrainGiveWayRef, critical: false);
            Check("TacticalReflectionCache.BrainCasualtyRef", TacticalReflectionCache.BrainCasualtyRef, critical: true);
            Check("TacticalReflectionCache.BrainDraggingRef", TacticalReflectionCache.BrainDraggingRef, critical: true);
            Check("TacticalReflectionCache.BrainRescuerRef", TacticalReflectionCache.BrainRescuerRef, critical: true);
            Check("TacticalReflectionCache.BrainNextCasualtyLookRef", TacticalReflectionCache.BrainNextCasualtyLookRef, critical: false);
            Check("TacticalReflectionCache.BrainRescueBlockUntilRef", TacticalReflectionCache.BrainRescueBlockUntilRef, critical: false);
            Check("TacticalReflectionCache.BrainRescuedAtRef", TacticalReflectionCache.BrainRescuedAtRef, critical: false);
            Check("TacticalReflectionCache.BrainRescueTriedAtRef", TacticalReflectionCache.BrainRescueTriedAtRef, critical: false);
            Check("TacticalReflectionCache.BrainHeardAtRef", TacticalReflectionCache.BrainHeardAtRef, critical: true);
            Check("TacticalReflectionCache.BrainHeardTimeRef", TacticalReflectionCache.BrainHeardTimeRef, critical: true);
            Check("TacticalReflectionCache.BrainEnemyRef", TacticalReflectionCache.BrainEnemyRef, critical: true);
            Check("TacticalReflectionCache.BrainEnemyLastSeenRef", TacticalReflectionCache.BrainEnemyLastSeenRef, critical: true);
            Check("TacticalReflectionCache.BrainEnemySeenAtRef", TacticalReflectionCache.BrainEnemySeenAtRef, critical: true);
            Check("TacticalReflectionCache.BrainEnemyAcqAtRef", TacticalReflectionCache.BrainEnemyAcqAtRef, critical: true);
            Check("TacticalReflectionCache.BrainSeenPartRef", TacticalReflectionCache.BrainSeenPartRef, critical: true);
            Check("TacticalReflectionCache.BrainPanicUntilRef", TacticalReflectionCache.BrainPanicUntilRef, critical: true);
            Check("TacticalReflectionCache.BrainNextGrenadeLookRef", TacticalReflectionCache.BrainNextGrenadeLookRef, critical: true);
            Check("TacticalReflectionCache.BrainAidTimeRef", TacticalReflectionCache.BrainAidTimeRef, critical: true);
            Check("TacticalReflectionCache.BrainAidDurRef", TacticalReflectionCache.BrainAidDurRef, critical: true);
            Check("TacticalReflectionCache.fiBrainAid", TacticalReflectionCache.fiBrainAid, critical: true);
            Check("TacticalReflectionCache.BrainSteer", TacticalReflectionCache.BrainSteer, critical: true);
            Check("TacticalReflectionCache.BrainCanSee", TacticalReflectionCache.BrainCanSee, critical: true);
            Check("TacticalReflectionCache.BrainClear", TacticalReflectionCache.BrainClear, critical: true);
            Check("TacticalReflectionCache.BrainInCoverFrom", TacticalReflectionCache.BrainInCoverFrom, critical: true);
            Check("TacticalReflectionCache.BrainRelease", TacticalReflectionCache.BrainRelease, critical: true);
            Check("TacticalReflectionCache.BrainCallCoveringFire", TacticalReflectionCache.BrainCallCoveringFire, critical: true);
            Check("TacticalReflectionCache.BrainEndAid", TacticalReflectionCache.BrainEndAid, critical: true);
            Check("TacticalReflectionCache.BrainEnterMode", TacticalReflectionCache.BrainEnterMode, critical: true);
            Check("TacticalReflectionCache.BrainThrowGrenade", TacticalReflectionCache.BrainThrowGrenade, critical: true);
            Check("TacticalReflectionCache.BrainShoot", TacticalReflectionCache.BrainShoot, critical: true);
            Check("TacticalReflectionCache.BrainSetSuppression", TacticalReflectionCache.BrainSetSuppression, critical: true);
            Check("TacticalReflectionCache.BrainGetDanger", TacticalReflectionCache.BrainGetDanger, critical: true);

            // 9c. ArenaTarget FieldRefs & Delegates
            Check("TacticalReflectionCache.TargetTraumaRef", TacticalReflectionCache.TargetTraumaRef, critical: true);
            Check("TacticalReflectionCache.TargetPlateRef", TacticalReflectionCache.TargetPlateRef, critical: true);
            Check("TacticalReflectionCache.TargetHelmetRef", TacticalReflectionCache.TargetHelmetRef, critical: true);
            Check("TacticalReflectionCache.TargetArmouredRef", TacticalReflectionCache.TargetArmouredRef, critical: true);
            Check("TacticalReflectionCache.TargetArmourLookedRef", TacticalReflectionCache.TargetArmourLookedRef, critical: true);
            Check("TacticalReflectionCache.TargetBleedingRef", TacticalReflectionCache.TargetBleedingRef, critical: true);
            Check("TacticalReflectionCache.TargetHeartFailsAtRef", TacticalReflectionCache.TargetHeartFailsAtRef, critical: true);
            Check("TacticalReflectionCache.TargetDeathFadeRef", TacticalReflectionCache.TargetDeathFadeRef, critical: false);
            Check("TacticalReflectionCache.TargetSpasmRef", TacticalReflectionCache.TargetSpasmRef, critical: false);
            Check("TacticalReflectionCache.TargetFencingRef", TacticalReflectionCache.TargetFencingRef, critical: false);
            Check("TacticalReflectionCache.TargetTwitchesRef", TacticalReflectionCache.TargetTwitchesRef, critical: false);
            Check("TacticalReflectionCache.TargetNextTwitchRef", TacticalReflectionCache.TargetNextTwitchRef, critical: false);
            Check("TacticalReflectionCache.TargetResidualRef", TacticalReflectionCache.TargetResidualRef, critical: false);
            Check("TacticalReflectionCache.TargetLookArmour", TacticalReflectionCache.TargetLookArmour, critical: true);
            Check("TacticalReflectionCache.TargetUpdateHealth", TacticalReflectionCache.TargetUpdateHealth, critical: true);
            Check("TacticalReflectionCache.TargetEnterPhase", TacticalReflectionCache.TargetEnterPhase, critical: true);
            Check("TacticalReflectionCache.TargetDie", TacticalReflectionCache.TargetDie, critical: true);

            // 9d. VFX, Deformation, Lighting, Optics, Director & Misc Cache Refs
            Check("TacticalReflectionCache.BallisticsStreakTimeRef", TacticalReflectionCache.BallisticsStreakTimeRef, critical: false);
            Check("TacticalReflectionCache.BallisticsTracerLimitRef", TacticalReflectionCache.BallisticsTracerLimitRef, critical: false);
            Check("TacticalReflectionCache.ShotFxChipsRef", TacticalReflectionCache.ShotFxChipsRef, critical: false);
            Check("TacticalReflectionCache.ShotFxGunSmokeRef", TacticalReflectionCache.ShotFxGunSmokeRef, critical: false);
            Check("TacticalReflectionCache.ShotFxDustRef", TacticalReflectionCache.ShotFxDustRef, critical: false);
            Check("TacticalReflectionCache.ShotFxSparksRef", TacticalReflectionCache.ShotFxSparksRef, critical: false);
            Check("TacticalReflectionCache.ShotFxFlashLightRef", TacticalReflectionCache.ShotFxFlashLightRef, critical: false);
            Check("TacticalReflectionCache.FleshSkinType", TacticalReflectionCache.FleshSkinType, critical: false);
            Check("TacticalReflectionCache.fiFleshSkinZone", TacticalReflectionCache.fiFleshSkinZone, critical: false);
            Check("TacticalReflectionCache.fiFleshSkinWounds", TacticalReflectionCache.fiFleshSkinWounds, critical: false);
            Check("TacticalReflectionCache.FleshSkinZoneRef", TacticalReflectionCache.FleshSkinZoneRef, critical: false);
            Check("TacticalReflectionCache.FleshWoundType", TacticalReflectionCache.FleshWoundType, critical: false);
            Check("TacticalReflectionCache.fiFleshWoundRadius", TacticalReflectionCache.fiFleshWoundRadius, critical: false);
            Check("TacticalReflectionCache.fiFleshWoundExit", TacticalReflectionCache.fiFleshWoundExit, critical: false);
            Check("TacticalReflectionCache.FleshWoundRadiusRef", TacticalReflectionCache.FleshWoundRadiusRef, critical: false);
            Check("TacticalReflectionCache.FleshWoundExitRef", TacticalReflectionCache.FleshWoundExitRef, critical: false);
            CheckFlag("TacticalReflectionCache.FleshWoundRefsReady", TacticalReflectionCache.FleshWoundRefsReady, critical: false);
            Check("TacticalReflectionCache.UniformSetCoarse", TacticalReflectionCache.UniformSetCoarse, critical: false);
            Check("TacticalReflectionCache.UltraLookMatRef", TacticalReflectionCache.UltraLookMatRef, critical: false);
            Check("TacticalReflectionCache.UltraLookSunStaticRef", TacticalReflectionCache.UltraLookSunStaticRef, critical: false);
            Check("TacticalReflectionCache.UltraLookSunIntensityStaticRef", TacticalReflectionCache.UltraLookSunIntensityStaticRef, critical: false);
            Check("TacticalReflectionCache.UltraLookSunStrengthStaticRef", TacticalReflectionCache.UltraLookSunStrengthStaticRef, critical: false);
            Check("TacticalReflectionCache.UltraLookAmbientStaticRef", TacticalReflectionCache.UltraLookAmbientStaticRef, critical: false);
            Check("TacticalReflectionCache.UltraLookSunColourStaticRef", TacticalReflectionCache.UltraLookSunColourStaticRef, critical: false);
            Check("TacticalReflectionCache.UltraLookSunShadowsStaticRef", TacticalReflectionCache.UltraLookSunShadowsStaticRef, critical: false);
            Check("TacticalReflectionCache.UltraLookShadowDistanceStaticRef", TacticalReflectionCache.UltraLookShadowDistanceStaticRef, critical: false);
            Check("TacticalReflectionCache.UltraLookRaisedStaticRef", TacticalReflectionCache.UltraLookRaisedStaticRef, critical: false);
            Check("TacticalReflectionCache.UltraLookSun", TacticalReflectionCache.UltraLookSun, critical: false);
            Check("TacticalReflectionCache.UltraLookRestore", TacticalReflectionCache.UltraLookRestore, critical: false);
            Check("TacticalReflectionCache.AtmosphereProbeRef", TacticalReflectionCache.AtmosphereProbeRef, critical: false);
            Check("TacticalReflectionCache.AtmosphereNextProbeRef", TacticalReflectionCache.AtmosphereNextProbeRef, critical: false);
            Check("TacticalReflectionCache.AtmosphereApplySky", TacticalReflectionCache.AtmosphereApplySky, critical: false);
            Check("TacticalReflectionCache.AtmosphereBuildSky", TacticalReflectionCache.AtmosphereBuildSky, critical: false);
            Check("TacticalReflectionCache.NearLampLightRef", TacticalReflectionCache.NearLampLightRef, critical: false);
            Check("TacticalReflectionCache.ScopeSightMatRef", TacticalReflectionCache.ScopeSightMatRef, critical: false);
            Check("TacticalReflectionCache.ScopeSightEyepieceRef", TacticalReflectionCache.ScopeSightEyepieceRef, critical: false);
            Check("TacticalReflectionCache.ScopeSightImageStaticRef", TacticalReflectionCache.ScopeSightImageStaticRef, critical: false);
            Check("TacticalReflectionCache.ScopeSightViewStaticRef", TacticalReflectionCache.ScopeSightViewStaticRef, critical: false);
            Check("TacticalReflectionCache.CaptureStuckRef", TacticalReflectionCache.CaptureStuckRef, critical: true);
            Check("TacticalReflectionCache.RifleDriveRef", TacticalReflectionCache.RifleDriveRef, critical: true);
            Check("TacticalReflectionCache.DirectorPossess", TacticalReflectionCache.DirectorPossess, critical: true);
            Check("TacticalReflectionCache.DirectorShowOwnHead", TacticalReflectionCache.DirectorShowOwnHead, critical: false);
            Check("TacticalReflectionCache.DirectorPocket", TacticalReflectionCache.DirectorPocket, critical: false);
            Check("TacticalReflectionCache.DirectorCamYawRef", TacticalReflectionCache.DirectorCamYawRef, critical: true);
            Check("TacticalReflectionCache.DirectorCamPitchRef", TacticalReflectionCache.DirectorCamPitchRef, critical: true);
            Check("TacticalReflectionCache.DirectorAimBlendRef", TacticalReflectionCache.DirectorAimBlendRef, critical: true);
            Check("TacticalReflectionCache.DirectorAimOnRef", TacticalReflectionCache.DirectorAimOnRef, critical: false);
            Check("TacticalReflectionCache.DirectorLeanNowRef", TacticalReflectionCache.DirectorLeanNowRef, critical: false);
            Check("TacticalReflectionCache.DirectorAimPointRef", TacticalReflectionCache.DirectorAimPointRef, critical: false);
            Check("TacticalReflectionCache.DirectorEyesRef", TacticalReflectionCache.DirectorEyesRef, critical: false);
            Check("TacticalReflectionCache.DirectorEyesVelocityRef", TacticalReflectionCache.DirectorEyesVelocityRef, critical: false);
            Check("TacticalReflectionCache.DirectorEyesLastRef", TacticalReflectionCache.DirectorEyesLastRef, critical: false);
            Check("TacticalReflectionCache.DirectorEyesSetRef", TacticalReflectionCache.DirectorEyesSetRef, critical: false);
            Check("TacticalReflectionCache.DirectorCheekRef", TacticalReflectionCache.DirectorCheekRef, critical: false);
            Check("TacticalReflectionCache.DirectorCheekSetRef", TacticalReflectionCache.DirectorCheekSetRef, critical: false);
            Check("TacticalReflectionCache.DirectorPunchRef", TacticalReflectionCache.DirectorPunchRef, critical: false);
            Check("TacticalReflectionCache.DirectorRunOnRef", TacticalReflectionCache.DirectorRunOnRef, critical: false);
            Check("TacticalReflectionCache.DirectorProneOnRef", TacticalReflectionCache.DirectorProneOnRef, critical: false);
            Check("TacticalReflectionCache.DirectorRestPressedAtRef", TacticalReflectionCache.DirectorRestPressedAtRef, critical: false);
            Check("TacticalReflectionCache.DirectorShoulderRef", TacticalReflectionCache.DirectorShoulderRef, critical: false);
            Check("TacticalReflectionCache.DirectorShoulderSetRef", TacticalReflectionCache.DirectorShoulderSetRef, critical: false);
            Check("TacticalReflectionCache.DirectorRideCentreRef", TacticalReflectionCache.DirectorRideCentreRef, critical: false);
            Check("TacticalReflectionCache.DirectorRideZoomRef", TacticalReflectionCache.DirectorRideZoomRef, critical: false);
            Check("TacticalReflectionCache.RifleWallPushRef", TacticalReflectionCache.RifleWallPushRef, critical: false);
            Check("TacticalReflectionCache.PhysiologyHeartTargetRef", TacticalReflectionCache.PhysiologyHeartTargetRef, critical: false);
            Check("TacticalReflectionCache.TargetLeanNowRef", TacticalReflectionCache.TargetLeanNowRef, critical: false);
            Check("TacticalReflectionCache.DirectorPrisonPointRef", TacticalReflectionCache.DirectorPrisonPointRef, critical: false);
            Check("TacticalReflectionCache.DirectorFindPrison", TacticalReflectionCache.DirectorFindPrison, critical: false);
            Check("TacticalReflectionCache.DirectorPrisonSlot", TacticalReflectionCache.DirectorPrisonSlot, critical: false);
            Check("TacticalReflectionCache.DirectorArrive", TacticalReflectionCache.DirectorArrive, critical: false);
            Check("TacticalReflectionCache.DirectorCaptorFor", TacticalReflectionCache.DirectorCaptorFor, critical: false);
            Check("TacticalReflectionCache.CommandWheelDirectorRef", TacticalReflectionCache.CommandWheelDirectorRef, critical: false);
            Check("TacticalReflectionCache.CommandWheelChosenRef", TacticalReflectionCache.CommandWheelChosenRef, critical: false);
            Check("TacticalReflectionCache.CommandWheelAimAtOpenRef", TacticalReflectionCache.CommandWheelAimAtOpenRef, critical: false);
            Check("TacticalReflectionCache.CommandWheelGive", TacticalReflectionCache.CommandWheelGive, critical: false);
            Check("TacticalReflectionCache.SandboxEditorHold", TacticalReflectionCache.SandboxEditorHold, critical: false);
            CheckFlag("TacticalReflectionCache.LightingRefsReady", TacticalReflectionCache.LightingRefsReady, critical: false);
            CheckFlag("TacticalReflectionCache.AllCriticalRefsReady", TacticalReflectionCache.AllCriticalRefsReady, critical: true);

            Plugin.Log?.LogInfo($"[ReflectionCheck] Fast caches: Round={TacticalReflectionCache.RoundRefsReady}, FleshWound={TacticalReflectionCache.FleshWoundRefsReady}, Lighting={TacticalReflectionCache.LightingRefsReady}, Critical={TacticalReflectionCache.AllCriticalRefsReady}");

            ReflectionHealthy = MissingBindingsCount == 0;
            CriticalHealthy = CriticalMissingCount == 0;
            int total = VerifiedBindingsCount + MissingBindingsCount;
            if (ReflectionHealthy)
            {
                Plugin.Log?.LogInfo($"[ReflectionCheck] PASS: {VerifiedBindingsCount}/{total} game reflection bindings verified (0 missing, 0 critical, 0 optional).");
            }
            else if (CriticalHealthy)
            {
                Plugin.Log?.LogWarning($"[ReflectionCheck] DEGRADED (SAFE): {VerifiedBindingsCount}/{total} bindings verified, {NonCriticalMissingCount} optional missing (0 critical, {AmbiguousBindingsCount} ambiguous).");
            }
            else
            {
                Plugin.Log?.LogError($"[ReflectionCheck] FAIL: {MissingBindingsCount}/{total} missing ({CriticalMissingCount} critical, {NonCriticalMissingCount} optional, {AmbiguousBindingsCount} ambiguous)!");
            }
            return ReflectionHealthy;
        }
    }
}
