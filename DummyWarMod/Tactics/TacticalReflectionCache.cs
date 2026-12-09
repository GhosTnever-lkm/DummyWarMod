using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Zero-boxing, zero-object[]-allocation cache of private vanilla field references and typed method delegates
    /// shared across TacticalCombatManager, TacticalPatches, TestLabRunner and AutopilotManager.
    /// </summary>
    public static class TacticalReflectionCache
    {
        // Strongly typed open-instance / static delegates (0 heap allocations on call!)
        public delegate void SteerFn(CombatBrain instance, Vector3 goal, ref CombatOrders orders);
        public delegate bool CanSeeFn(CombatBrain instance, Vector3 eye, CombatBrain other);
        public delegate bool ClearFn(CombatBrain instance, Vector3 eye, Vector3 point, RagdollBody other);
        public delegate bool InCoverFromFn(CombatBrain instance, Vector3 threat);
        public delegate void BrainActionFn(CombatBrain instance);
        public delegate void BrainFloatFn(CombatBrain instance, float value);
        public delegate void BrainModeFn(CombatBrain instance, CombatBrain.Mode mode);
        public delegate void BrainVecFn(CombatBrain instance, Vector3 value);
        public delegate void BrainShootFn(CombatBrain instance, Vector3 aimPoint, float snap);
        public delegate Vector3 BrainGetVecFn(CombatBrain instance);

        public delegate void TargetActionFn(ArenaTarget instance);
        public delegate void TargetPhaseFn(ArenaTarget instance, ActiveRagdollPhase phase);
        public delegate void TargetDieFn(ArenaTarget instance, DeathCause cause);

        public delegate void DirectorShowHeadFn(BattleDirector instance, bool show, bool rightArm);
        public delegate Vector3 DirectorPocketFn(RagdollBody body, Vector3 flatLook, bool prone);
        public delegate void DirectorPossessFn(BattleDirector instance, CombatBrain brain);

        // Ballistics.Round (private nested class -> FieldRefAccess<object, T> + FieldInfo fallback if runtime restricts)
        public static readonly Type RoundType = AccessTools.Inner(typeof(Ballistics), "Round");
        public static readonly FieldInfo fiRoundPos = AccessTools.Field(RoundType, "Position");
        public static readonly FieldInfo fiRoundVel = AccessTools.Field(RoundType, "Velocity");
        public static readonly FieldInfo fiRoundDrag = AccessTools.Field(RoundType, "Drag");
        public static readonly FieldInfo fiRoundMass = AccessTools.Field(RoundType, "Mass");
        public static readonly FieldInfo fiRoundDone = AccessTools.Field(RoundType, "Done");
        public static readonly FieldInfo fiRoundEnd = AccessTools.Field(RoundType, "End");
        public static readonly FieldInfo fiRoundFrag = AccessTools.Field(RoundType, "Fragment");
        public static readonly FieldInfo fiRoundLast = AccessTools.Field(RoundType, "Last");
        public static readonly FieldInfo fiRoundTravelled = AccessTools.Field(RoundType, "Travelled");
        public static readonly FieldInfo fiRoundAge = AccessTools.Field(RoundType, "Age");
        public static readonly FieldInfo fiRoundPellet = AccessTools.Field(RoundType, "Pellet");
        public static readonly FieldInfo fiRoundColor = AccessTools.Field(RoundType, "Color");
        public static readonly FieldInfo fiRoundLine = AccessTools.Field(RoundType, "Line");
        public static readonly FieldInfo fiRoundTracer = AccessTools.Field(RoundType, "Tracer");

        public static AccessTools.FieldRef<object, Vector3> RoundPosRef;
        public static AccessTools.FieldRef<object, Vector3> RoundVelRef;
        public static AccessTools.FieldRef<object, float> RoundDragRef;
        public static AccessTools.FieldRef<object, float> RoundMassRef;
        public static AccessTools.FieldRef<object, bool> RoundDoneRef;
        public static AccessTools.FieldRef<object, string> RoundEndRef;
        public static AccessTools.FieldRef<object, bool> RoundFragRef;
        public static AccessTools.FieldRef<object, HitZone> RoundLastRef;
        public static AccessTools.FieldRef<object, float> RoundTravelledRef;
        public static AccessTools.FieldRef<object, float> RoundAgeRef;
        public static AccessTools.FieldRef<object, bool> RoundPelletRef;
        public static AccessTools.FieldRef<object, Color> RoundColorRef;
        public static AccessTools.FieldRef<object, LineRenderer> RoundLineRef;
        public static AccessTools.FieldRef<object, bool> RoundTracerRef;

        // Ballistics & ShotEffects pooled particle systems
        public static AccessTools.FieldRef<Ballistics, float> BallisticsStreakTimeRef;
        public static AccessTools.FieldRef<Ballistics, int> BallisticsTracerLimitRef;
        public static AccessTools.FieldRef<ShotEffects, ParticleSystem> ShotFxChipsRef;
        public static AccessTools.FieldRef<ShotEffects, ParticleSystem> ShotFxGunSmokeRef;
        public static AccessTools.FieldRef<ShotEffects, ParticleSystem> ShotFxDustRef;
        public static AccessTools.FieldRef<ShotEffects, ParticleSystem> ShotFxSparksRef;

        // CombatBrain fast field refs
        public static AccessTools.FieldRef<CombatBrain, ArenaTarget> BrainTargetRef;
        public static AccessTools.FieldRef<CombatBrain, CoverPoint> BrainCoverRef;
        public static AccessTools.FieldRef<CombatBrain, NavMeshPath> BrainPathRef;
        public static AccessTools.FieldRef<CombatBrain, Vector3[]> BrainCornersRef;
        public static AccessTools.FieldRef<CombatBrain, int> BrainCornerCountRef;
        public static AccessTools.FieldRef<CombatBrain, int> BrainCornerRef;
        public static AccessTools.FieldRef<CombatBrain, Vector3> BrainDestRef;
        public static AccessTools.FieldRef<CombatBrain, bool> BrainHasDestRef;
        public static AccessTools.FieldRef<CombatBrain, float> BrainNextPathRef;
        public static AccessTools.FieldRef<CombatBrain, float> BrainLastPathAtRef;
        public static AccessTools.FieldRef<int> BrainPathsThisStepStaticRef;
        public static AccessTools.FieldRef<int> BrainPathStepFrameStaticRef;
        public static AccessTools.FieldRef<CombatBrain, Vector3> BrainAvoidPushRef;
        public static AccessTools.FieldRef<CombatBrain, float> BrainNextAvoidRef;
        public static AccessTools.FieldRef<CombatBrain, float> BrainNextVaultRef;
        public static AccessTools.FieldRef<CombatBrain, float> BrainGiveWayRef;
        public static AccessTools.FieldRef<CombatBrain, CombatBrain> BrainCasualtyRef;
        public static AccessTools.FieldRef<CombatBrain, CombatBrain> BrainDraggingRef;
        public static AccessTools.FieldRef<CombatBrain, CombatBrain> BrainRescuerRef;
        public static AccessTools.FieldRef<CombatBrain, Vector3> BrainHeardAtRef;
        public static AccessTools.FieldRef<CombatBrain, float> BrainHeardTimeRef;
        public static AccessTools.FieldRef<CombatBrain, CombatBrain> BrainEnemyRef;
        public static AccessTools.FieldRef<CombatBrain, Vector3> BrainEnemyLastSeenRef;
        public static AccessTools.FieldRef<CombatBrain, float> BrainEnemySeenAtRef;
        public static AccessTools.FieldRef<CombatBrain, float> BrainEnemyAcqAtRef;
        public static AccessTools.FieldRef<CombatBrain, int> BrainSeenPartRef;
        public static AccessTools.FieldRef<CombatBrain, float> BrainPanicUntilRef;
        public static AccessTools.FieldRef<CombatBrain, float> BrainNextGrenadeLookRef;
        public static AccessTools.FieldRef<CombatBrain, float> BrainAidTimeRef;
        public static AccessTools.FieldRef<CombatBrain, float> BrainAidDurRef;
        public static readonly FieldInfo fiBrainAid = AccessTools.Field(typeof(CombatBrain), "aid"); // private enum

        // CombatBrain fast typed delegates
        public static SteerFn BrainSteer;
        public static CanSeeFn BrainCanSee;
        public static ClearFn BrainClear;
        public static InCoverFromFn BrainInCoverFrom;
        public static BrainActionFn BrainRelease;
        public static BrainFloatFn BrainCallCoveringFire;
        public static BrainActionFn BrainEndAid;
        public static BrainModeFn BrainEnterMode;
        public static BrainVecFn BrainThrowGrenade;
        public static BrainShootFn BrainShoot;
        public static BrainFloatFn BrainSetSuppression;
        public static BrainGetVecFn BrainGetDanger;

        // ArenaTarget fast field refs & delegates
        public static AccessTools.FieldRef<ArenaTarget, float> TargetTraumaRef;
        public static AccessTools.FieldRef<ArenaTarget, bool> TargetPlateRef;
        public static AccessTools.FieldRef<ArenaTarget, bool> TargetHelmetRef;
        public static AccessTools.FieldRef<ArenaTarget, bool> TargetArmouredRef;
        public static AccessTools.FieldRef<ArenaTarget, bool> TargetArmourLookedRef;
        public static AccessTools.FieldRef<ArenaTarget, WoundBleeding> TargetBleedingRef;
        public static AccessTools.FieldRef<ArenaTarget, float> TargetDeathFadeRef;
        public static AccessTools.FieldRef<ArenaTarget, float> TargetSpasmRef;
        public static AccessTools.FieldRef<ArenaTarget, bool> TargetFencingRef;
        public static AccessTools.FieldRef<ArenaTarget, int> TargetTwitchesRef;
        public static AccessTools.FieldRef<ArenaTarget, float> TargetNextTwitchRef;
        public static AccessTools.FieldRef<ArenaTarget, float> TargetResidualRef;

        // FleshDamage.Skin inner reflection
        public static readonly Type FleshSkinType = AccessTools.Inner(typeof(FleshDamage), "Skin");
        public static readonly FieldInfo fiFleshSkinZone = FleshSkinType != null ? AccessTools.Field(FleshSkinType, "Zone") : null;
        public static readonly FieldInfo fiFleshSkinWounds = FleshSkinType != null ? AccessTools.Field(FleshSkinType, "Wounds") : null;
        public static AccessTools.FieldRef<object, HitZone> FleshSkinZoneRef;

        public static TargetActionFn TargetLookArmour;
        public static TargetPhaseFn TargetEnterPhase;
        public static TargetDieFn TargetDie;

        // CaptureMode & TestLab fast field refs & delegates
        public static AccessTools.FieldRef<CaptureMode, Dictionary<CapturePoint, float>[]> CaptureStuckRef;
        public static AccessTools.FieldRef<CarriedRifle, float> RifleDriveRef;
        public static DirectorPossessFn DirectorPossess;
        public static AccessTools.FieldRef<BattleDirector, float> DirectorCamYawRef;
        public static AccessTools.FieldRef<BattleDirector, float> DirectorCamPitchRef;
        public static AccessTools.FieldRef<BattleDirector, float> DirectorAimBlendRef;
        public static Action<SandboxEditor, bool> SandboxEditorHold;

        public static bool Initialized { get; private set; }
        public static bool RoundRefsReady { get; private set; }

        static TacticalReflectionCache()
        {
            Initialize();
        }

        public static void Initialize()
        {
            if (Initialized) return;
            Initialized = true;

            try
            {
                if (fiRoundPos != null && fiRoundVel != null && fiRoundDrag != null && fiRoundMass != null
                    && fiRoundDone != null && fiRoundEnd != null && fiRoundFrag != null && fiRoundLast != null)
                {
                    RoundPosRef = AccessTools.FieldRefAccess<object, Vector3>(fiRoundPos);
                    RoundVelRef = AccessTools.FieldRefAccess<object, Vector3>(fiRoundVel);
                    RoundDragRef = AccessTools.FieldRefAccess<object, float>(fiRoundDrag);
                    RoundMassRef = AccessTools.FieldRefAccess<object, float>(fiRoundMass);
                    RoundDoneRef = AccessTools.FieldRefAccess<object, bool>(fiRoundDone);
                    RoundEndRef = AccessTools.FieldRefAccess<object, string>(fiRoundEnd);
                    RoundFragRef = AccessTools.FieldRefAccess<object, bool>(fiRoundFrag);
                    RoundLastRef = AccessTools.FieldRefAccess<object, HitZone>(fiRoundLast);
                    if (fiRoundTravelled != null) RoundTravelledRef = AccessTools.FieldRefAccess<object, float>(fiRoundTravelled);
                    if (fiRoundAge != null) RoundAgeRef = AccessTools.FieldRefAccess<object, float>(fiRoundAge);
                    if (fiRoundPellet != null) RoundPelletRef = AccessTools.FieldRefAccess<object, bool>(fiRoundPellet);
                    if (fiRoundColor != null) RoundColorRef = AccessTools.FieldRefAccess<object, Color>(fiRoundColor);
                    if (fiRoundLine != null) RoundLineRef = AccessTools.FieldRefAccess<object, LineRenderer>(fiRoundLine);
                    if (fiRoundTracer != null) RoundTracerRef = AccessTools.FieldRefAccess<object, bool>(fiRoundTracer);
                    RoundRefsReady = RoundPosRef != null && RoundVelRef != null && RoundDragRef != null
                        && RoundMassRef != null && RoundDoneRef != null && RoundEndRef != null
                        && RoundFragRef != null && RoundLastRef != null;
                }
            }
            catch (Exception ex)
            {
                RoundRefsReady = false;
                ModDiagnostics.LogCaught("ReflectionCache.RoundRefs", ex);
            }

            try
            {
                if (fiFleshSkinZone != null)
                    FleshSkinZoneRef = AccessTools.FieldRefAccess<object, HitZone>(fiFleshSkinZone);
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("ReflectionCache.FleshSkinZone", ex);
            }

            BallisticsStreakTimeRef = SafeFieldRef<Ballistics, float>("StreakTime");
            BallisticsTracerLimitRef = SafeFieldRef<Ballistics, int>("TracerLimit");
            ShotFxChipsRef = SafeFieldRef<ShotEffects, ParticleSystem>("chips");
            ShotFxGunSmokeRef = SafeFieldRef<ShotEffects, ParticleSystem>("gunSmoke");
            ShotFxDustRef = SafeFieldRef<ShotEffects, ParticleSystem>("dust");
            ShotFxSparksRef = SafeFieldRef<ShotEffects, ParticleSystem>("sparks");

            BrainTargetRef = SafeFieldRef<CombatBrain, ArenaTarget>("target");
            BrainCoverRef = SafeFieldRef<CombatBrain, CoverPoint>("cover");
            BrainPathRef = SafeFieldRef<CombatBrain, NavMeshPath>("path");
            BrainCornersRef = SafeFieldRef<CombatBrain, Vector3[]>("corners");
            BrainCornerCountRef = SafeFieldRef<CombatBrain, int>("cornerCount");
            BrainCornerRef = SafeFieldRef<CombatBrain, int>("corner");
            BrainDestRef = SafeFieldRef<CombatBrain, Vector3>("destination");
            BrainHasDestRef = SafeFieldRef<CombatBrain, bool>("hasDestination");
            BrainNextPathRef = SafeFieldRef<CombatBrain, float>("nextPath");
            BrainLastPathAtRef = SafeFieldRef<CombatBrain, float>("lastPathAt");
            BrainPathsThisStepStaticRef = SafeStaticFieldRef<int>(typeof(CombatBrain), "pathsThisStep");
            BrainPathStepFrameStaticRef = SafeStaticFieldRef<int>(typeof(CombatBrain), "pathStep");
            BrainAvoidPushRef = SafeFieldRef<CombatBrain, Vector3>("avoidPush");
            BrainNextAvoidRef = SafeFieldRef<CombatBrain, float>("nextAvoid");
            BrainNextVaultRef = SafeFieldRef<CombatBrain, float>("nextVaultLook");
            BrainGiveWayRef = SafeFieldRef<CombatBrain, float>("giveWay");
            BrainCasualtyRef = SafeFieldRef<CombatBrain, CombatBrain>("casualty");
            BrainDraggingRef = SafeFieldRef<CombatBrain, CombatBrain>("dragging");
            BrainRescuerRef = SafeFieldRef<CombatBrain, CombatBrain>("rescuer");
            BrainHeardAtRef = SafeFieldRef<CombatBrain, Vector3>("heardAt");
            BrainHeardTimeRef = SafeFieldRef<CombatBrain, float>("heardTime");
            BrainEnemyRef = SafeFieldRef<CombatBrain, CombatBrain>("enemy");
            BrainEnemyLastSeenRef = SafeFieldRef<CombatBrain, Vector3>("enemyLastSeen");
            BrainEnemySeenAtRef = SafeFieldRef<CombatBrain, float>("enemySeenAt");
            BrainEnemyAcqAtRef = SafeFieldRef<CombatBrain, float>("enemyAcquiredAt");
            BrainSeenPartRef = SafeFieldRef<CombatBrain, int>("seenPart");
            BrainPanicUntilRef = SafeFieldRef<CombatBrain, float>("panicUntil");
            BrainNextGrenadeLookRef = SafeFieldRef<CombatBrain, float>("nextGrenadeLook");
            BrainAidTimeRef = SafeFieldRef<CombatBrain, float>("aidTime");
            BrainAidDurRef = SafeFieldRef<CombatBrain, float>("aidDuration");

            BrainSteer = SafeDelegate<SteerFn>(typeof(CombatBrain), "Steer", new[] { typeof(Vector3), typeof(CombatOrders).MakeByRefType() });
            BrainCanSee = SafeDelegate<CanSeeFn>(typeof(CombatBrain), "CanSee", new[] { typeof(Vector3), typeof(CombatBrain) });
            BrainClear = SafeDelegate<ClearFn>(typeof(CombatBrain), "Clear", new[] { typeof(Vector3), typeof(Vector3), typeof(RagdollBody) });
            BrainInCoverFrom = SafeDelegate<InCoverFromFn>(typeof(CombatBrain), "InCoverFrom", new[] { typeof(Vector3) });
            BrainRelease = SafeDelegate<BrainActionFn>(typeof(CombatBrain), "Release", Type.EmptyTypes);
            BrainCallCoveringFire = SafeDelegate<BrainFloatFn>(typeof(CombatBrain), "CallCoveringFire", new[] { typeof(float) });
            BrainEndAid = SafeDelegate<BrainActionFn>(typeof(CombatBrain), "EndAid", Type.EmptyTypes);
            BrainEnterMode = SafeDelegate<BrainModeFn>(typeof(CombatBrain), "Enter", new[] { typeof(CombatBrain.Mode) });
            BrainThrowGrenade = SafeDelegate<BrainVecFn>(typeof(CombatBrain), "ThrowGrenade", new[] { typeof(Vector3) });
            BrainShoot = SafeDelegate<BrainShootFn>(typeof(CombatBrain), "Shoot", new[] { typeof(Vector3), typeof(float) });

            PropertyInfo piSup = AccessTools.Property(typeof(CombatBrain), "Suppression");
            if (piSup != null && piSup.GetSetMethod(true) != null)
            {
                BrainSetSuppression = SafeDelegateFromMethod<BrainFloatFn>(piSup.GetSetMethod(true), "CombatBrain.set_Suppression");
            }
            PropertyInfo piDanger = AccessTools.Property(typeof(CombatBrain), "Danger");
            if (piDanger != null && piDanger.GetGetMethod(true) != null)
            {
                BrainGetDanger = SafeDelegateFromMethod<BrainGetVecFn>(piDanger.GetGetMethod(true), "CombatBrain.get_Danger");
            }

            TargetTraumaRef = SafeFieldRef<ArenaTarget, float>("trauma");
            TargetPlateRef = SafeFieldRef<ArenaTarget, bool>("plate");
            TargetHelmetRef = SafeFieldRef<ArenaTarget, bool>("helmet");
            TargetArmouredRef = SafeFieldRef<ArenaTarget, bool>("armoured");
            TargetArmourLookedRef = SafeFieldRef<ArenaTarget, bool>("armourLooked");
            TargetBleedingRef = SafeFieldRef<ArenaTarget, WoundBleeding>("bleeding");
            TargetDeathFadeRef = SafeFieldRef<ArenaTarget, float>("deathFade");
            TargetSpasmRef = SafeFieldRef<ArenaTarget, float>("spasm");
            TargetFencingRef = SafeFieldRef<ArenaTarget, bool>("fencing");
            TargetTwitchesRef = SafeFieldRef<ArenaTarget, int>("twitches");
            TargetNextTwitchRef = SafeFieldRef<ArenaTarget, float>("nextTwitch");
            TargetResidualRef = SafeFieldRef<ArenaTarget, float>("ResidualReflexSeconds");

            TargetLookArmour = SafeDelegate<TargetActionFn>(typeof(ArenaTarget), "LookArmour", Type.EmptyTypes);
            TargetEnterPhase = SafeDelegate<TargetPhaseFn>(typeof(ArenaTarget), "Enter", new[] { typeof(ActiveRagdollPhase) });
            TargetDie = SafeDelegate<TargetDieFn>(typeof(ArenaTarget), "Die", new[] { typeof(DeathCause) });

            CaptureStuckRef = SafeFieldRef<CaptureMode, Dictionary<CapturePoint, float>[]>("stuck");
            RifleDriveRef = SafeFieldRef<CarriedRifle, float>("drive");
            DirectorPossess = SafeDelegate<DirectorPossessFn>(typeof(BattleDirector), "Possess", new[] { typeof(CombatBrain) });
            DirectorCamYawRef = SafeFieldRef<BattleDirector, float>("camYaw");
            DirectorCamPitchRef = SafeFieldRef<BattleDirector, float>("camPitch");
            DirectorAimBlendRef = SafeFieldRef<BattleDirector, float>("aimBlend");
            SandboxEditorHold = SafeDelegate<Action<SandboxEditor, bool>>(typeof(SandboxEditor), "Hold", new[] { typeof(bool) });
        }

        public static AccessTools.FieldRef<T, F> SafeFieldRef<T, F>(string fieldName) where T : class
        {
            try
            {
                FieldInfo fi = AccessTools.Field(typeof(T), fieldName);
                return fi != null ? AccessTools.FieldRefAccess<T, F>(fi) : null;
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught($"ReflectionCache.{typeof(T).Name}.{fieldName}", ex);
                return null;
            }
        }

        public static AccessTools.FieldRef<F> SafeStaticFieldRef<F>(Type type, string fieldName)
        {
            try
            {
                FieldInfo fi = AccessTools.Field(type, fieldName);
                return fi != null ? AccessTools.StaticFieldRefAccess<F>(fi) : null;
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught($"ReflectionCache.{type.Name}.{fieldName}", ex);
                return null;
            }
        }

        public static TDel SafeDelegate<TDel>(Type type, string methodName, Type[] argTypes) where TDel : Delegate
        {
            MethodInfo mi = AccessTools.Method(type, methodName, argTypes);
            return SafeDelegateFromMethod<TDel>(mi, $"{type.Name}.{methodName}");
        }

        public static TDel SafeDelegateFromMethod<TDel>(MethodInfo mi, string label) where TDel : Delegate
        {
            if (mi == null) return null;
            try
            {
                return Delegate.CreateDelegate(typeof(TDel), null, mi, throwOnBindFailure: false) as TDel;
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught($"ReflectionCache.Del.{label}", ex);
                return null;
            }
        }
    }
}
