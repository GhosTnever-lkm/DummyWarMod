using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Tactics;
using HarmonyLib;
using UnityEngine;

namespace DummyWarMod.Diagnostics
{
    /// <summary>
    /// Centralized diagnostic & reflection verification layer:
    /// 1. Replaces silent empty catch blocks with rate-limited, context-tagged exception logging
    ///    (unwraps TargetInvocationException, logs first hit immediately, and throttles repeats per site
    ///    so 60Hz FixedUpdate/Update loops never spam LogOutput.log while NEVER hiding real bugs).
    /// 2. Validates every private/internal game Type, FieldInfo, MethodInfo, and PropertyInfo binding
    ///    at plugin startup (Plugin.Awake) before Harmony patches or gameplay ticks run.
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
        private static readonly Dictionary<string, SiteEntry> sites = new Dictionary<string, SiteEntry>(64);
        private static readonly long ThrottleIntervalTicks = TimeSpan.FromSeconds(15).Ticks;

        public static int TotalCaughtExceptions { get; private set; }
        public static int UniqueCaughtSites { get; private set; }

        public static bool ReflectionHealthy { get; private set; }
        public static int VerifiedBindingsCount { get; private set; }
        public static int MissingBindingsCount { get; private set; }
        public static readonly List<string> MissingBindings = new List<string>();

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
                    entry = new SiteEntry { TotalCount = 1, SuppressedSinceLastLog = 0, NextLogTicks = nowTicks + ThrottleIntervalTicks };
                    sites[key] = entry;
                    UniqueCaughtSites = sites.Count;
                    shouldLog = true;
                    totalForSite = 1;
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
        /// Validates all reflection targets used across DummyWarMod at startup.
        /// Logs an explicit error for any missing member so game updates or overload ambiguities are caught immediately.
        /// </summary>
        public static bool ValidateStartupReflection()
        {
            VerifiedBindingsCount = 0;
            MissingBindingsCount = 0;
            MissingBindings.Clear();

            void Check(string label, object member)
            {
                if (member != null)
                {
                    VerifiedBindingsCount++;
                }
                else
                {
                    MissingBindingsCount++;
                    MissingBindings.Add(label);
                    Plugin.Log?.LogError($"[ReflectionCheck] MISSING REQUIRED BINDING: {label}");
                }
            }

            void Field(Type t, string name) => Check($"{t?.Name}.{name} (Field)", t != null ? AccessTools.Field(t, name) : null);
            void Prop(Type t, string name) => Check($"{t?.Name}.{name} (Property)", t != null ? AccessTools.Property(t, name) : null);
            void Method(Type t, string name, Type[] args = null)
                => Check($"{t?.Name}.{name} (Method)", t != null ? (args != null ? AccessTools.Method(t, name, args) : AccessTools.Method(t, name)) : null);

            // 1. BattleDirector (Autopilot, GunCam, PlayerPossession, TestLab)
            Type tBd = typeof(BattleDirector);
            string[] bdFields =
            {
                "view", "camYaw", "camPitch", "aimBlend", "aimOn", "crouchOn", "runOn", "proneOn",
                "leanNow", "aimPoint", "lastOwnShot", "shake", "punch", "punchVelocity",
                "climbPending", "yawPending", "cheek", "cheekSet", "lastHealth",
                "bandagePressedAt", "injectPressedAt", "medicPressedAt"
            };
            for (int i = 0; i < bdFields.Length; i++) Field(tBd, bdFields[i]);
            Method(tBd, "ShowOwnHead", new[] { typeof(bool), typeof(bool) });
            Method(tBd, "Pocket", new[] { typeof(RagdollBody), typeof(Vector3), typeof(bool) });
            Method(tBd, "Possess", new[] { typeof(CombatBrain) });
            Method(tBd, "Control", Type.EmptyTypes);
            Method(tBd, "DecideSurrender");

            // 2. ArenaTarget (Anatomy, Medical, Lethality, Civilians, Sandbox Cheats, Death Physics, Dismemberment)
            Type tAt = typeof(ArenaTarget);
            string[] atFields =
            {
                "armourLooked", "armoured", "plate", "helmet", "trauma", "bleeding", "heartFailsAt",
                "deathFade", "spasm", "fencing", "twitches", "nextTwitch", "ResidualReflexSeconds"
            };
            for (int i = 0; i < atFields.Length; i++) Field(tAt, atFields[i]);
            Method(tAt, "LookArmour", Type.EmptyTypes);
            Method(tAt, "UpdateHealth", Type.EmptyTypes);
            Method(tAt, "Enter", new[] { typeof(ActiveRagdollPhase) });
            Method(tAt, "Die", new[] { typeof(DeathCause) });
            Method(tAt, "FixedUpdate", Type.EmptyTypes);
            Method(tAt, "LoseLimb", new[] { typeof(HitZone) });
            Method(tAt, "Hit");
            Method(tAt, "Blast");

            // 3. CombatBrain (Tactical AI, Pathfinding, Cover, Suppression, CASEVAC, Prisoners, Self-Aid)
            Type tCb = typeof(CombatBrain);
            string[] cbFields =
            {
                "target", "cover", "path", "corners", "cornerCount", "corner", "destination",
                "hasDestination", "nextPath", "lastPathAt", "pathsThisStep", "pathStep",
                "avoidPush", "nextAvoid", "nextVaultLook", "giveWay", "casualty", "dragging",
                "rescuer", "rescuedAt", "rescueTriedAt", "heardAt", "heardTime", "enemy",
                "enemyLastSeen", "enemySeenAt", "enemyAcquiredAt", "seenPart", "panicUntil",
                "nextGrenadeLook", "aid", "aidTime", "aidDuration"
            };
            for (int i = 0; i < cbFields.Length; i++) Field(tCb, cbFields[i]);
            Prop(tCb, "Suppression");
            Prop(tCb, "Danger");
            Method(tCb, "ThrowGrenade", new[] { typeof(Vector3) });
            Method(tCb, "Release", Type.EmptyTypes);
            Method(tCb, "CallCoveringFire", new[] { typeof(float) });
            Method(tCb, "EndAid", Type.EmptyTypes);
            Method(tCb, "Enter", new[] { typeof(CombatBrain.Mode) });
            Method(tCb, "Clear", new[] { typeof(Vector3), typeof(Vector3), typeof(RagdollBody) });
            Method(tCb, "Steer", new[] { typeof(Vector3), typeof(CombatOrders).MakeByRefType() });
            Method(tCb, "InCoverFrom", new[] { typeof(Vector3) });
            Method(tCb, "CanSee", new[] { typeof(Vector3), typeof(CombatBrain) });
            Method(tCb, "SelfAid", new[] { typeof(CombatOrders).MakeByRefType() });
            Method(tCb, "AidStep", new[] { typeof(float) });
            Method(tCb, "Fight", new[] { typeof(CombatOrders).MakeByRefType() });
            string[] cbPatchMethods =
            {
                "GoProneWhenPinned", "AimWithError", "Panic", "FindCasualty", "StartDrag",
                "TryGrenade", "ConsiderSurrender", "Captured", "NextCorner", "Avoid",
                "Crowded", "Advance", "WantsSelfAid", "Tick", "Shoot", "ClearOfFriends"
            };
            for (int i = 0; i < cbPatchMethods.Length; i++) Method(tCb, cbPatchMethods[i]);

            // 4. Ballistics & Ballistics.Round
            Type tBal = typeof(Ballistics);
            Method(tBal, "Awake", Type.EmptyTypes);
            Method(tBal, "Fire");
            Method(tBal, "Draw");
            Method(tBal, "Step");
            Method(tBal, "Segment");
            Field(tBal, "StreakTime");
            Field(tBal, "TracerLimit");
            Type tRound = AccessTools.Inner(tBal, "Round");
            Check("Ballistics.Round (InnerType)", tRound);
            string[] roundFields =
            {
                "Position", "Velocity", "Drag", "Mass", "Done", "End", "Fragment", "Last",
                "Travelled", "Age", "Pellet", "Color", "Line", "Tracer"
            };
            for (int i = 0; i < roundFields.Length; i++) Field(tRound, roundFields[i]);

            // 5. Weapons, Optics, Uniforms, FleshDamage, Optimization & UI Harmony targets
            Field(typeof(CaptureMode), "stuck");
            Method(typeof(CaptureMode), "Send");
            Method(typeof(CaptureMode), "Think");
            Field(typeof(SceneFlow), "Maps");
            Method(typeof(SandboxEditor), "Hold", new[] { typeof(bool) });
            Field(typeof(ReconstructionDemo), "Dismemberment");
            Method(typeof(ReconstructionDemo), "Awake", Type.EmptyTypes);
            Method(typeof(ReconstructionDemo), "Detonate");
            Field(typeof(ShotEffects), "flashLight");
            Field(typeof(ShotEffects), "chips");
            Field(typeof(ShotEffects), "gunSmoke");
            Field(typeof(ShotEffects), "dust");
            Field(typeof(ShotEffects), "sparks");
            Method(typeof(ShotEffects), "Impact");
            Field(typeof(ScopeSight), "image");
            Field(typeof(ScopeSight), "view");
            Field(typeof(ScopeSight), "material");
            Method(typeof(ScopeSight), "LateUpdate");
            Field(typeof(UltraLook), "m");
            Field(typeof(UltraLook), "sun");
            Field(typeof(UltraLook), "sunIntensity");
            Field(typeof(UltraLook), "sunStrength");
            Field(typeof(UltraLook), "ambient");
            Field(typeof(UltraLook), "sunColour");
            Field(typeof(UltraLook), "raised");
            Method(typeof(UltraLook), "OnRenderImage", new[] { typeof(RenderTexture), typeof(RenderTexture) });
            Method(typeof(UltraLook), "Sun", new[] { typeof(bool) });
            Method(typeof(UltraLook), "Restore", Type.EmptyTypes);
            Field(typeof(GameMenu), "settingsPanel");
            Field(typeof(GameMenu), "settingsPages");
            Field(typeof(GameMenu), "settingsTabButtons");
            Method(typeof(GameMenu), "ShowSettingsTab", new[] { typeof(int), typeof(bool) });
            Method(typeof(GameMenu), "RebuildSettings", Type.EmptyTypes);
            Method(typeof(GameMenu), "Update");
            Method(typeof(GameMenu), "ApplySettings");
            Method(typeof(GameMenu), "BuildSettings");
            Method(typeof(CommandWheel), "Update");
            Method(typeof(UniformSkin), "SetCoarse", new[] { typeof(bool) });
            Method(typeof(FleshDamage), "FixedUpdate");
            Method(typeof(FleshDamage), "Crater");
            Method(typeof(FleshDamage), "Stamp");
            Method(typeof(FleshDamage), "Stump");
            Method(typeof(RagdollBody), "Part");
            Field(typeof(Atmosphere), nameof(Atmosphere.SkyMaterial));
            Field(typeof(Atmosphere), nameof(Atmosphere.Zenith));
            Field(typeof(Atmosphere), nameof(Atmosphere.Horizon));
            Field(typeof(Atmosphere), nameof(Atmosphere.Dust));
            Field(typeof(Atmosphere), nameof(Atmosphere.Exposure));
            Field(typeof(Atmosphere), "probe");
            Field(typeof(Atmosphere), "nextProbe");
            Method(typeof(Atmosphere), "Start", Type.EmptyTypes);
            Method(typeof(Atmosphere), "Update", Type.EmptyTypes);
            Method(typeof(Atmosphere), "ApplySky", Type.EmptyTypes);
            Method(typeof(Atmosphere), "BuildSky", Type.EmptyTypes);
            Method(typeof(DistantWar), "Start", Type.EmptyTypes);
            Field(typeof(NearLamp), "lamp");
            Method(typeof(NearLamp), "LateUpdate", Type.EmptyTypes);
            Method(typeof(Acoustics), "Awake");
            Method(typeof(BattleUI), "Start");
            Method(typeof(BootSequence), "Start");
            Method(typeof(CasingSystem), "Update");

            Type tWound = AccessTools.Inner(typeof(FleshDamage), "Wound");
            Check("FleshDamage.Wound (InnerType)", tWound);
            Field(tWound, "Radius");
            Field(tWound, "Exit");

            Type tSkin = AccessTools.Inner(typeof(FleshDamage), "Skin");
            Check("FleshDamage.Skin (InnerType)", tSkin);
            Field(tSkin, "Zone");
            Field(tSkin, "Wounds");

            Field(typeof(WeaponCatalog), nameof(WeaponCatalog.All));
            Field(typeof(WeaponDef), "kit");
            Field(typeof(WeaponDef), "looked");
            Field(typeof(CarriedRifle), "shape");
            Field(typeof(CarriedRifle), "magazineShape");
            Field(typeof(CarriedRifle), "def");
            Field(typeof(CarriedRifle), "kit");
            Field(typeof(CarriedRifle), "shapeKnown");
            Field(typeof(CarriedRifle), "drive");

            // 6. Initialize & verify compiled fast reflection cache delegates
            TacticalReflectionCache.Initialize();
            Check("TacticalReflectionCache.BrainSteer", TacticalReflectionCache.BrainSteer);
            Check("TacticalReflectionCache.BrainCanSee", TacticalReflectionCache.BrainCanSee);
            Check("TacticalReflectionCache.BrainClear", TacticalReflectionCache.BrainClear);
            Check("TacticalReflectionCache.BrainInCoverFrom", TacticalReflectionCache.BrainInCoverFrom);
            Check("TacticalReflectionCache.BrainGetDanger", TacticalReflectionCache.BrainGetDanger);
            Check("TacticalReflectionCache.BrainShoot", TacticalReflectionCache.BrainShoot);
            Check("TacticalReflectionCache.TargetLookArmour", TacticalReflectionCache.TargetLookArmour);
            Check("TacticalReflectionCache.TargetEnterPhase", TacticalReflectionCache.TargetEnterPhase);
            Check("TacticalReflectionCache.TargetDie", TacticalReflectionCache.TargetDie);
            Check("TacticalReflectionCache.TargetDeathFadeRef", TacticalReflectionCache.TargetDeathFadeRef);
            Check("TacticalReflectionCache.TargetSpasmRef", TacticalReflectionCache.TargetSpasmRef);
            Check("TacticalReflectionCache.TargetFencingRef", TacticalReflectionCache.TargetFencingRef);
            Check("TacticalReflectionCache.TargetTwitchesRef", TacticalReflectionCache.TargetTwitchesRef);
            Check("TacticalReflectionCache.TargetNextTwitchRef", TacticalReflectionCache.TargetNextTwitchRef);
            Check("TacticalReflectionCache.TargetResidualRef", TacticalReflectionCache.TargetResidualRef);
            Check("TacticalReflectionCache.BallisticsStreakTimeRef", TacticalReflectionCache.BallisticsStreakTimeRef);
            Check("TacticalReflectionCache.BallisticsTracerLimitRef", TacticalReflectionCache.BallisticsTracerLimitRef);
            Check("TacticalReflectionCache.ShotFxChipsRef", TacticalReflectionCache.ShotFxChipsRef);
            Check("TacticalReflectionCache.ShotFxGunSmokeRef", TacticalReflectionCache.ShotFxGunSmokeRef);
            Check("TacticalReflectionCache.ShotFxDustRef", TacticalReflectionCache.ShotFxDustRef);
            Check("TacticalReflectionCache.ShotFxSparksRef", TacticalReflectionCache.ShotFxSparksRef);
            Check("TacticalReflectionCache.RoundTravelledRef", TacticalReflectionCache.RoundTravelledRef);
            Check("TacticalReflectionCache.RoundAgeRef", TacticalReflectionCache.RoundAgeRef);
            Check("TacticalReflectionCache.RoundPelletRef", TacticalReflectionCache.RoundPelletRef);
            Check("TacticalReflectionCache.RoundColorRef", TacticalReflectionCache.RoundColorRef);
            Check("TacticalReflectionCache.RoundLineRef", TacticalReflectionCache.RoundLineRef);
            Check("TacticalReflectionCache.RoundTracerRef", TacticalReflectionCache.RoundTracerRef);
            Check("TacticalReflectionCache.FleshSkinZoneRef", TacticalReflectionCache.FleshSkinZoneRef);
            Check("TacticalReflectionCache.fiFleshSkinWounds", TacticalReflectionCache.fiFleshSkinWounds);
            Check("TacticalReflectionCache.DirectorPossess", TacticalReflectionCache.DirectorPossess);
            Check("TacticalReflectionCache.SandboxEditorHold", TacticalReflectionCache.SandboxEditorHold);
            Check("TacticalReflectionCache.AtmosphereProbeRef", TacticalReflectionCache.AtmosphereProbeRef);
            Check("TacticalReflectionCache.AtmosphereNextProbeRef", TacticalReflectionCache.AtmosphereNextProbeRef);
            Check("TacticalReflectionCache.AtmosphereApplySky", TacticalReflectionCache.AtmosphereApplySky);
            Check("TacticalReflectionCache.AtmosphereBuildSky", TacticalReflectionCache.AtmosphereBuildSky);
            Check("TacticalReflectionCache.UltraLookSunStaticRef", TacticalReflectionCache.UltraLookSunStaticRef);
            Check("TacticalReflectionCache.UltraLookSunIntensityStaticRef", TacticalReflectionCache.UltraLookSunIntensityStaticRef);
            Check("TacticalReflectionCache.UltraLookSunStrengthStaticRef", TacticalReflectionCache.UltraLookSunStrengthStaticRef);
            Check("TacticalReflectionCache.UltraLookAmbientStaticRef", TacticalReflectionCache.UltraLookAmbientStaticRef);
            Check("TacticalReflectionCache.UltraLookSunColourStaticRef", TacticalReflectionCache.UltraLookSunColourStaticRef);
            Check("TacticalReflectionCache.UltraLookRaisedStaticRef", TacticalReflectionCache.UltraLookRaisedStaticRef);
            Check("TacticalReflectionCache.UltraLookSun", TacticalReflectionCache.UltraLookSun);
            Check("TacticalReflectionCache.UltraLookRestore", TacticalReflectionCache.UltraLookRestore);
            Check("TacticalReflectionCache.NearLampLightRef", TacticalReflectionCache.NearLampLightRef);
            Plugin.Log?.LogInfo($"[ReflectionCheck] Round fast FieldRefs ready={TacticalReflectionCache.RoundRefsReady}, LightingRefs ready={TacticalReflectionCache.LightingRefsReady}");

            ReflectionHealthy = MissingBindingsCount == 0;
            if (ReflectionHealthy)
            {
                Plugin.Log?.LogInfo($"[ReflectionCheck] PASS: {VerifiedBindingsCount}/{VerifiedBindingsCount} game reflection bindings verified (0 missing).");
            }
            else
            {
                Plugin.Log?.LogError($"[ReflectionCheck] FAIL: {MissingBindingsCount} missing binding(s) out of {VerifiedBindingsCount + MissingBindingsCount}!");
            }
            return ReflectionHealthy;
        }
    }
}
