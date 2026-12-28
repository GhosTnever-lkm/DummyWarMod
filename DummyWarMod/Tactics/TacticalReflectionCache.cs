using System;
using System.Collections;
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
    /// shared across TacticalCombatManager, TacticalPatches, BodyDeformationSystem, OptimizationPatches,
    /// WeaponCameraController, WeaponModSystem, TestLabRunner and AutopilotManager.
    /// Includes overload-safe lookup (AmbiguousMatchException guard), field-type drift verification,
    /// and fallback candidate-name probing for forward compatibility across DummyWar updates.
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
        public delegate void TargetFootSlipFn(ArenaTarget instance, int side, bool slip);
        public delegate float TargetGroundAtFn(ArenaTarget instance, Vector3 position);

        public delegate void DirectorShowHeadFn(BattleDirector instance, bool show, bool rightArm);
        public delegate Vector3 DirectorPocketFn(RagdollBody body, Vector3 flatLook, bool prone);
        public delegate void DirectorPossessFn(BattleDirector instance, CombatBrain brain);

        public delegate void AtmosphereActionFn(Atmosphere instance);
        public delegate void UltraLookSunFn(bool on);

        // Ballistics.Round (private nested class -> FieldRefAccess<object, T> + FieldInfo fallback if runtime restricts)
        public static readonly Type RoundType = SafeInnerType(typeof(Ballistics), "Round");
        public static readonly FieldInfo fiRoundPos = SafeField(RoundType, typeof(Vector3), "Position");
        public static readonly FieldInfo fiRoundVel = SafeField(RoundType, typeof(Vector3), "Velocity");
        public static readonly FieldInfo fiRoundDrag = SafeField(RoundType, typeof(float), "Drag");
        public static readonly FieldInfo fiRoundMass = SafeField(RoundType, typeof(float), "Mass");
        public static readonly FieldInfo fiRoundDone = SafeField(RoundType, typeof(bool), "Done");
        public static readonly FieldInfo fiRoundEnd = SafeField(RoundType, typeof(string), "End");
        public static readonly FieldInfo fiRoundFrag = SafeField(RoundType, typeof(bool), "Fragment");
        public static readonly FieldInfo fiRoundLast = SafeField(RoundType, typeof(HitZone), "Last");
        public static readonly FieldInfo fiRoundTravelled = SafeField(RoundType, typeof(float), "Travelled");
        public static readonly FieldInfo fiRoundAge = SafeField(RoundType, typeof(float), "Age");
        public static readonly FieldInfo fiRoundPellet = SafeField(RoundType, typeof(bool), "Pellet");
        public static readonly FieldInfo fiRoundColor = SafeField(RoundType, typeof(Color), "Color");
        public static readonly FieldInfo fiRoundLine = SafeField(RoundType, typeof(LineRenderer), "Line");
        public static readonly FieldInfo fiRoundTracer = SafeField(RoundType, typeof(bool), "Tracer");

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

        // Ballistics & ShotEffects pooled particle systems / flash light
        public static AccessTools.FieldRef<Ballistics, float> BallisticsStreakTimeRef;
        public static AccessTools.FieldRef<Ballistics, int> BallisticsTracerLimitRef;
        public static AccessTools.FieldRef<ShotEffects, ParticleSystem> ShotFxChipsRef;
        public static AccessTools.FieldRef<ShotEffects, ParticleSystem> ShotFxGunSmokeRef;
        public static AccessTools.FieldRef<ShotEffects, ParticleSystem> ShotFxDustRef;
        public static AccessTools.FieldRef<ShotEffects, ParticleSystem> ShotFxSparksRef;
        public static AccessTools.FieldRef<ShotEffects, Light> ShotFxFlashLightRef;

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
        public static AccessTools.FieldRef<CombatBrain, float> BrainNextCasualtyLookRef;
        public static AccessTools.FieldRef<CombatBrain, float> BrainRescueBlockUntilRef;
        public static AccessTools.FieldRef<CombatBrain, float> BrainRescuedAtRef;
        public static AccessTools.FieldRef<CombatBrain, float> BrainRescueTriedAtRef;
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
        public static readonly FieldInfo fiBrainAid = SafeField(typeof(CombatBrain), null, "aid"); // private enum CombatBrain.Aid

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
        public static AccessTools.FieldRef<ArenaTarget, float> TargetHeartFailsAtRef;
        public static AccessTools.FieldRef<ArenaTarget, float> TargetDeathFadeRef;
        public static AccessTools.FieldRef<ArenaTarget, float> TargetSpasmRef;
        public static AccessTools.FieldRef<ArenaTarget, bool> TargetFencingRef;
        public static AccessTools.FieldRef<ArenaTarget, int> TargetTwitchesRef;
        public static AccessTools.FieldRef<ArenaTarget, float> TargetNextTwitchRef;
        public static AccessTools.FieldRef<ArenaTarget, float> TargetResidualRef;
        public static AccessTools.FieldRef<ArenaTarget, Quaternion> TargetHeadingRef;
        public static AccessTools.FieldRef<ArenaTarget, Vector3> TargetSmoothVelRef;
        public static AccessTools.FieldRef<ArenaTarget, Vector3> TargetRequestedVelRef;
        public static AccessTools.FieldRef<ArenaTarget, bool[]> TargetFootContactRef;
        public static AccessTools.FieldRef<ArenaTarget, Vector3[]> TargetFootGoalsRef;
        public static AccessTools.FieldRef<ArenaTarget, Vector3[]> TargetPlantedRef;
        public static AccessTools.FieldRef<ArenaTarget, int> TargetSwingFootRef;
        public static AccessTools.FieldRef<ArenaTarget, int> TargetNextFootRef;
        public static AccessTools.FieldRef<ArenaTarget, float> TargetStepTimeRef;
        public static AccessTools.FieldRef<ArenaTarget, float> TargetStepDurationRef;
        public static AccessTools.FieldRef<ArenaTarget, float> TargetNextStepRef;
        public static AccessTools.FieldRef<ArenaTarget, float> TargetGroundHeightRef;
        public static AccessTools.FieldRef<ArenaTarget, ConfigurableJoint> TargetBalanceJointRef;
        public static AccessTools.FieldRef<ArenaTarget, Quaternion> TargetBalanceRestRef;
        public static AccessTools.FieldRef<ArenaTarget, float> TargetAgeRef;
        public static AccessTools.FieldRef<ArenaTarget, float> TargetLastCatchRef;
        public static TargetFootSlipFn TargetFootSlip;
        public static TargetGroundAtFn TargetGroundAt;

        // FleshDamage.Skin & FleshDamage.Wound inner reflection (zero-alloc hot-path FieldRefs)
        public static readonly Type FleshSkinType = SafeInnerType(typeof(FleshDamage), "Skin");
        public static readonly FieldInfo fiFleshSkinZone = SafeField(FleshSkinType, typeof(HitZone), "Zone");
        public static readonly FieldInfo fiFleshSkinWounds = SafeField(FleshSkinType, typeof(ICollection), "Wounds");
        public static AccessTools.FieldRef<object, HitZone> FleshSkinZoneRef;

        public static readonly Type FleshWoundType = SafeInnerType(typeof(FleshDamage), "Wound");
        public static readonly FieldInfo fiFleshWoundRadius = SafeField(FleshWoundType, typeof(float), "Radius");
        public static readonly FieldInfo fiFleshWoundExit = SafeField(FleshWoundType, typeof(bool), "Exit");
        public static AccessTools.FieldRef<object, float> FleshWoundRadiusRef;
        public static AccessTools.FieldRef<object, bool> FleshWoundExitRef;

        // UniformSkin, UltraLook, ScopeSight, NearLamp & Atmosphere lighting zero-alloc refs
        public static Action<UniformSkin, bool> UniformSetCoarse;
        public static AccessTools.FieldRef<UltraLook, Material> UltraLookMatRef;
        public static AccessTools.FieldRef<Light> UltraLookSunStaticRef;
        public static AccessTools.FieldRef<float> UltraLookSunIntensityStaticRef;
        public static AccessTools.FieldRef<float> UltraLookSunStrengthStaticRef;
        public static AccessTools.FieldRef<float> UltraLookAmbientStaticRef;
        public static AccessTools.FieldRef<Color> UltraLookSunColourStaticRef;
        public static AccessTools.FieldRef<LightShadows> UltraLookSunShadowsStaticRef;
        public static AccessTools.FieldRef<float> UltraLookShadowDistanceStaticRef;
        public static AccessTools.FieldRef<bool> UltraLookRaisedStaticRef;
        public static UltraLookSunFn UltraLookSun;
        public static Action UltraLookRestore;
        public static AccessTools.FieldRef<Atmosphere, ReflectionProbe> AtmosphereProbeRef;
        public static AccessTools.FieldRef<Atmosphere, float> AtmosphereNextProbeRef;
        public static AtmosphereActionFn AtmosphereApplySky;
        public static AtmosphereActionFn AtmosphereBuildSky;
        public static AccessTools.FieldRef<NearLamp, Light> NearLampLightRef;
        public static AccessTools.FieldRef<ScopeSight, Material> ScopeSightMatRef;
        public static AccessTools.FieldRef<ScopeSight, MeshRenderer> ScopeSightEyepieceRef;
        public static AccessTools.FieldRef<RenderTexture> ScopeSightImageStaticRef;
        public static AccessTools.FieldRef<Camera> ScopeSightViewStaticRef;

        public static TargetActionFn TargetLookArmour;
        public static TargetActionFn TargetUpdateHealth;
        public static TargetPhaseFn TargetEnterPhase;
        public static TargetDieFn TargetDie;

        // CaptureMode, BattleDirector, CommandWheel, CarriedRifle & SandboxEditor fast field refs & delegates
        public static AccessTools.FieldRef<CaptureMode, Dictionary<CapturePoint, float>[]> CaptureStuckRef;
        public static AccessTools.FieldRef<CarriedRifle, float> RifleDriveRef;
        // Explicit graphics QA only: avoid reflective SetValue boxing in per-frame heat holds.
        public static AccessTools.FieldRef<CarriedRifle, float> RifleHeatRef;
        public static DirectorPossessFn DirectorPossess;
        public static DirectorShowHeadFn DirectorShowOwnHead;
        public static DirectorPocketFn DirectorPocket;
        public static AccessTools.FieldRef<BattleDirector, float> DirectorCamYawRef;
        public static AccessTools.FieldRef<BattleDirector, float> DirectorCamPitchRef;
        public static AccessTools.FieldRef<BattleDirector, float> DirectorAimBlendRef;
        public static AccessTools.FieldRef<BattleDirector, bool> DirectorAimOnRef;
        public static AccessTools.FieldRef<BattleDirector, float> DirectorLeanNowRef;
        public static AccessTools.FieldRef<BattleDirector, Vector3> DirectorAimPointRef;
        public static AccessTools.FieldRef<BattleDirector, Vector3> DirectorEyesRef;
        public static AccessTools.FieldRef<BattleDirector, Vector3> DirectorEyesVelocityRef;
        public static AccessTools.FieldRef<BattleDirector, Vector3> DirectorEyesLastRef;
        public static AccessTools.FieldRef<BattleDirector, bool> DirectorEyesSetRef;
        public static AccessTools.FieldRef<BattleDirector, Vector3> DirectorCheekRef;
        public static AccessTools.FieldRef<BattleDirector, bool> DirectorCheekSetRef;
        public static AccessTools.FieldRef<BattleDirector, Vector3> DirectorPunchRef;
        public static AccessTools.FieldRef<BattleDirector, bool> DirectorRunOnRef;
        public static AccessTools.FieldRef<BattleDirector, bool> DirectorProneOnRef;
        public static AccessTools.FieldRef<BattleDirector, float> DirectorRestPressedAtRef;
        public static AccessTools.FieldRef<BattleDirector, Vector3> DirectorShoulderRef;
        public static AccessTools.FieldRef<BattleDirector, bool> DirectorShoulderSetRef;
        public static AccessTools.FieldRef<BattleDirector, Vector3> DirectorRideCentreRef;
        public static AccessTools.FieldRef<BattleDirector, float> DirectorRideZoomRef;
        public static AccessTools.FieldRef<CarriedRifle, float> RifleWallPushRef;
        public static AccessTools.FieldRef<Physiology, float> PhysiologyHeartTargetRef;
        public static AccessTools.FieldRef<ArenaTarget, float> TargetLeanNowRef;
        public static AccessTools.FieldRef<BattleDirector, Vector3[]> DirectorPrisonPointRef;
        public static Func<BattleDirector, int, Vector3> DirectorFindPrison;
        public static Func<BattleDirector, int, Vector3> DirectorPrisonSlot;
        public static Action<BattleDirector, CombatBrain> DirectorArrive;
        public static Func<CombatBrain, CombatBrain, bool, CombatBrain> DirectorCaptorFor;
        public static AccessTools.FieldRef<CommandWheel, BattleDirector> CommandWheelDirectorRef;
        public static AccessTools.FieldRef<CommandWheel, int> CommandWheelChosenRef;
        public static AccessTools.FieldRef<CommandWheel, Vector3> CommandWheelAimAtOpenRef;
        public static Action<CommandWheel, CombatBrain, CommandOrders.Kind> CommandWheelGive;
        public static Action<SandboxEditor, bool> SandboxEditorHold;

        public static bool Initialized { get; private set; }
        public static bool RoundRefsReady { get; private set; }
        public static bool FleshWoundRefsReady { get; private set; }
        public static bool LightingRefsReady { get; private set; }
        public static bool AllCriticalRefsReady { get; private set; }

        static TacticalReflectionCache()
        {
            Initialize();
        }

        public static void Initialize()
        {
            if (Initialized) return;
            Initialized = true;

            // 1. Ballistics.Round per-field isolated FieldRef binding (partial game updates degrade cleanly)
            RoundPosRef = SafeObjectFieldRef<Vector3>(fiRoundPos, "Ballistics.Round.Position");
            RoundVelRef = SafeObjectFieldRef<Vector3>(fiRoundVel, "Ballistics.Round.Velocity");
            RoundDragRef = SafeObjectFieldRef<float>(fiRoundDrag, "Ballistics.Round.Drag");
            RoundMassRef = SafeObjectFieldRef<float>(fiRoundMass, "Ballistics.Round.Mass");
            RoundDoneRef = SafeObjectFieldRef<bool>(fiRoundDone, "Ballistics.Round.Done");
            RoundEndRef = SafeObjectFieldRef<string>(fiRoundEnd, "Ballistics.Round.End");
            RoundFragRef = SafeObjectFieldRef<bool>(fiRoundFrag, "Ballistics.Round.Fragment");
            RoundLastRef = SafeObjectFieldRef<HitZone>(fiRoundLast, "Ballistics.Round.Last");
            RoundTravelledRef = SafeObjectFieldRef<float>(fiRoundTravelled, "Ballistics.Round.Travelled");
            RoundAgeRef = SafeObjectFieldRef<float>(fiRoundAge, "Ballistics.Round.Age");
            RoundPelletRef = SafeObjectFieldRef<bool>(fiRoundPellet, "Ballistics.Round.Pellet");
            RoundColorRef = SafeObjectFieldRef<Color>(fiRoundColor, "Ballistics.Round.Color");
            RoundLineRef = SafeObjectFieldRef<LineRenderer>(fiRoundLine, "Ballistics.Round.Line");
            RoundTracerRef = SafeObjectFieldRef<bool>(fiRoundTracer, "Ballistics.Round.Tracer");
            RoundRefsReady = RoundPosRef != null && RoundVelRef != null && RoundDragRef != null
                && RoundMassRef != null && RoundDoneRef != null && RoundEndRef != null
                && RoundFragRef != null && RoundLastRef != null;

            // 2. FleshDamage.Skin & FleshDamage.Wound zero-alloc refs
            FleshSkinZoneRef = SafeObjectFieldRef<HitZone>(fiFleshSkinZone, "FleshDamage.Skin.Zone");
            FleshWoundRadiusRef = SafeObjectFieldRef<float>(fiFleshWoundRadius, "FleshDamage.Wound.Radius");
            FleshWoundExitRef = SafeObjectFieldRef<bool>(fiFleshWoundExit, "FleshDamage.Wound.Exit");
            FleshWoundRefsReady = FleshWoundRadiusRef != null && FleshWoundExitRef != null;

            // 3. Ballistics, ShotEffects, UniformSkin, UltraLook, Atmosphere, NearLamp & ScopeSight
            BallisticsStreakTimeRef = SafeFieldRef<Ballistics, float>("StreakTime");
            BallisticsTracerLimitRef = SafeFieldRef<Ballistics, int>("TracerLimit");
            ShotFxChipsRef = SafeFieldRef<ShotEffects, ParticleSystem>("chips");
            ShotFxGunSmokeRef = SafeFieldRef<ShotEffects, ParticleSystem>("gunSmoke");
            ShotFxDustRef = SafeFieldRef<ShotEffects, ParticleSystem>("dust");
            ShotFxSparksRef = SafeFieldRef<ShotEffects, ParticleSystem>("sparks");
            ShotFxFlashLightRef = SafeFieldRef<ShotEffects, Light>("flashLight");
            UniformSetCoarse = SafeDelegate<Action<UniformSkin, bool>>(typeof(UniformSkin), "SetCoarse", new[] { typeof(bool) });
            UltraLookMatRef = SafeFieldRef<UltraLook, Material>("m");
            UltraLookSunStaticRef = SafeStaticFieldRef<Light>(typeof(UltraLook), "sun");
            UltraLookSunIntensityStaticRef = SafeStaticFieldRef<float>(typeof(UltraLook), "sunIntensity");
            UltraLookSunStrengthStaticRef = SafeStaticFieldRef<float>(typeof(UltraLook), "sunStrength");
            UltraLookAmbientStaticRef = SafeStaticFieldRef<float>(typeof(UltraLook), "ambient");
            UltraLookSunColourStaticRef = SafeStaticFieldRef<Color>(typeof(UltraLook), "sunColour");
            UltraLookSunShadowsStaticRef = SafeStaticFieldRef<LightShadows>(typeof(UltraLook), "sunShadows");
            UltraLookShadowDistanceStaticRef = SafeStaticFieldRef<float>(typeof(UltraLook), "shadowDistance");
            UltraLookRaisedStaticRef = SafeStaticFieldRef<bool>(typeof(UltraLook), "raised");
            UltraLookSun = SafeDelegate<UltraLookSunFn>(typeof(UltraLook), "Sun", new[] { typeof(bool) });
            UltraLookRestore = SafeDelegate<Action>(typeof(UltraLook), "Restore", Type.EmptyTypes);
            AtmosphereProbeRef = SafeFieldRef<Atmosphere, ReflectionProbe>("probe");
            AtmosphereNextProbeRef = SafeFieldRef<Atmosphere, float>("nextProbe");
            AtmosphereApplySky = SafeDelegate<AtmosphereActionFn>(typeof(Atmosphere), "ApplySky", Type.EmptyTypes);
            AtmosphereBuildSky = SafeDelegate<AtmosphereActionFn>(typeof(Atmosphere), "BuildSky", Type.EmptyTypes);
            NearLampLightRef = SafeFieldRef<NearLamp, Light>("lamp");
            ScopeSightMatRef = SafeFieldRef<ScopeSight, Material>("material");
            ScopeSightEyepieceRef = SafeFieldRef<ScopeSight, MeshRenderer>("eyepiece");
            ScopeSightImageStaticRef = SafeStaticFieldRef<RenderTexture>(typeof(ScopeSight), "image");
            ScopeSightViewStaticRef = SafeStaticFieldRef<Camera>(typeof(ScopeSight), "view");
            LightingRefsReady = AtmosphereApplySky != null && AtmosphereProbeRef != null
                && UltraLookSunStaticRef != null && UltraLookSunIntensityStaticRef != null
                && UltraLookAmbientStaticRef != null && UltraLookSunColourStaticRef != null
                && UltraLookSun != null && UltraLookRestore != null;

            // 4. CombatBrain fast field refs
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
            BrainNextCasualtyLookRef = SafeFieldRef<CombatBrain, float>("nextCasualtyLook");
            BrainRescueBlockUntilRef = SafeFieldRef<CombatBrain, float>("rescueBlockUntil");
            BrainRescuedAtRef = SafeFieldRef<CombatBrain, float>("rescuedAt");
            BrainRescueTriedAtRef = SafeFieldRef<CombatBrain, float>("rescueTriedAt");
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

            // 5. CombatBrain fast typed delegates (all with explicit Type[] to prevent AmbiguousMatchException)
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

            PropertyInfo piSup = SafeProperty(typeof(CombatBrain), "Suppression");
            if (piSup != null && piSup.GetSetMethod(true) != null)
            {
                BrainSetSuppression = SafeDelegateFromMethod<BrainFloatFn>(piSup.GetSetMethod(true), "CombatBrain.set_Suppression");
            }
            PropertyInfo piDanger = SafeProperty(typeof(CombatBrain), "Danger");
            if (piDanger != null && piDanger.GetGetMethod(true) != null)
            {
                BrainGetDanger = SafeDelegateFromMethod<BrainGetVecFn>(piDanger.GetGetMethod(true), "CombatBrain.get_Danger");
            }

            // 6. ArenaTarget fast field refs & delegates
            TargetTraumaRef = SafeFieldRef<ArenaTarget, float>("trauma");
            TargetPlateRef = SafeFieldRef<ArenaTarget, bool>("plate");
            TargetHelmetRef = SafeFieldRef<ArenaTarget, bool>("helmet");
            TargetArmouredRef = SafeFieldRef<ArenaTarget, bool>("armoured");
            TargetArmourLookedRef = SafeFieldRef<ArenaTarget, bool>("armourLooked");
            TargetBleedingRef = SafeFieldRef<ArenaTarget, WoundBleeding>("bleeding");
            TargetHeartFailsAtRef = SafeFieldRef<ArenaTarget, float>("heartFailsAt");
            TargetDeathFadeRef = SafeFieldRef<ArenaTarget, float>("deathFade");
            TargetSpasmRef = SafeFieldRef<ArenaTarget, float>("spasm");
            TargetFencingRef = SafeFieldRef<ArenaTarget, bool>("fencing");
            TargetTwitchesRef = SafeFieldRef<ArenaTarget, int>("twitches");
            TargetNextTwitchRef = SafeFieldRef<ArenaTarget, float>("nextTwitch");
            TargetResidualRef = SafeFieldRef<ArenaTarget, float>("ResidualReflexSeconds");
            TargetHeadingRef = SafeFieldRef<ArenaTarget, Quaternion>("heading");
            TargetSmoothVelRef = SafeFieldRef<ArenaTarget, Vector3>("smoothVelocity");
            TargetRequestedVelRef = SafeFieldRef<ArenaTarget, Vector3>("requestedVelocity");
            TargetFootContactRef = SafeFieldRef<ArenaTarget, bool[]>("footContact");
            TargetFootGoalsRef = SafeFieldRef<ArenaTarget, Vector3[]>("footGoals");
            TargetPlantedRef = SafeFieldRef<ArenaTarget, Vector3[]>("planted");
            TargetSwingFootRef = SafeFieldRef<ArenaTarget, int>("swingFoot");
            TargetNextFootRef = SafeFieldRef<ArenaTarget, int>("nextFoot");
            TargetStepTimeRef = SafeFieldRef<ArenaTarget, float>("stepTime");
            TargetStepDurationRef = SafeFieldRef<ArenaTarget, float>("stepDuration");
            TargetNextStepRef = SafeFieldRef<ArenaTarget, float>("nextStep");
            TargetGroundHeightRef = SafeFieldRef<ArenaTarget, float>("groundHeight");
            TargetBalanceJointRef = SafeFieldRef<ArenaTarget, ConfigurableJoint>("balanceJoint");
            TargetBalanceRestRef = SafeFieldRef<ArenaTarget, Quaternion>("balanceRest");
            TargetAgeRef = SafeFieldRef<ArenaTarget, float>("age");
            TargetLastCatchRef = SafeFieldRef<ArenaTarget, float>("lastCatch");
            TargetFootSlip = SafeDelegate<TargetFootSlipFn>(typeof(ArenaTarget), "FootSlip", new[] { typeof(int), typeof(bool) });
            TargetGroundAt = SafeDelegate<TargetGroundAtFn>(typeof(ArenaTarget), "GroundAt", new[] { typeof(Vector3) });

            TargetLookArmour = SafeDelegate<TargetActionFn>(typeof(ArenaTarget), "LookArmour", Type.EmptyTypes);
            TargetUpdateHealth = SafeDelegate<TargetActionFn>(typeof(ArenaTarget), "UpdateHealth", Type.EmptyTypes);
            TargetEnterPhase = SafeDelegate<TargetPhaseFn>(typeof(ArenaTarget), "Enter", new[] { typeof(ActiveRagdollPhase) });
            TargetDie = SafeDelegate<TargetDieFn>(typeof(ArenaTarget), "Die", new[] { typeof(DeathCause) });

            // 7. CaptureMode, CarriedRifle, BattleDirector & SandboxEditor
            CaptureStuckRef = SafeFieldRef<CaptureMode, Dictionary<CapturePoint, float>[]>("stuck");
            RifleDriveRef = SafeFieldRef<CarriedRifle, float>("drive");
            RifleHeatRef = SafeFieldRef<CarriedRifle, float>("<Heat>k__BackingField");
            DirectorPossess = SafeDelegate<DirectorPossessFn>(typeof(BattleDirector), "Possess", new[] { typeof(CombatBrain) });
            DirectorShowOwnHead = SafeDelegate<DirectorShowHeadFn>(typeof(BattleDirector), "ShowOwnHead", new[] { typeof(bool), typeof(bool) });
            DirectorPocket = SafeDelegate<DirectorPocketFn>(typeof(BattleDirector), "Pocket", new[] { typeof(RagdollBody), typeof(Vector3), typeof(bool) });
            DirectorCamYawRef = SafeFieldRef<BattleDirector, float>("camYaw");
            DirectorCamPitchRef = SafeFieldRef<BattleDirector, float>("camPitch");
            DirectorAimBlendRef = SafeFieldRef<BattleDirector, float>("aimBlend");
            DirectorAimOnRef = SafeFieldRef<BattleDirector, bool>("aimOn");
            DirectorLeanNowRef = SafeFieldRef<BattleDirector, float>("leanNow");
            DirectorAimPointRef = SafeFieldRef<BattleDirector, Vector3>("aimPoint");
            DirectorEyesRef = SafeFieldRef<BattleDirector, Vector3>("eyes");
            DirectorEyesVelocityRef = SafeFieldRef<BattleDirector, Vector3>("eyesVelocity");
            DirectorEyesLastRef = SafeFieldRef<BattleDirector, Vector3>("eyesLast");
            DirectorEyesSetRef = SafeFieldRef<BattleDirector, bool>("eyesSet");
            DirectorCheekRef = SafeFieldRef<BattleDirector, Vector3>("cheek");
            DirectorCheekSetRef = SafeFieldRef<BattleDirector, bool>("cheekSet");
            DirectorPunchRef = SafeFieldRef<BattleDirector, Vector3>("punch");
            DirectorRunOnRef = SafeFieldRef<BattleDirector, bool>("runOn");
            DirectorProneOnRef = SafeFieldRef<BattleDirector, bool>("proneOn");
            DirectorRestPressedAtRef = SafeFieldRef<BattleDirector, float>("restPressedAt");
            DirectorShoulderRef = SafeFieldRef<BattleDirector, Vector3>("shoulder");
            DirectorShoulderSetRef = SafeFieldRef<BattleDirector, bool>("shoulderSet");
            DirectorRideCentreRef = SafeFieldRef<BattleDirector, Vector3>("rideCentre");
            DirectorRideZoomRef = SafeFieldRef<BattleDirector, float>("rideZoom");
            RifleWallPushRef = SafeFieldRef<CarriedRifle, float>("wallPush");
            PhysiologyHeartTargetRef = SafeFieldRef<Physiology, float>("heartTarget");
            TargetLeanNowRef = SafeFieldRef<ArenaTarget, float>("leanNow");
            DirectorPrisonPointRef = SafeFieldRef<BattleDirector, Vector3[]>("prisonPoint");
            DirectorFindPrison = SafeDelegate<Func<BattleDirector, int, Vector3>>(typeof(BattleDirector), "FindPrison", new[] { typeof(int) });
            DirectorPrisonSlot = SafeDelegate<Func<BattleDirector, int, Vector3>>(typeof(BattleDirector), "PrisonSlot", new[] { typeof(int) });
            DirectorArrive = SafeDelegate<Action<BattleDirector, CombatBrain>>(typeof(BattleDirector), "Arrive", new[] { typeof(CombatBrain) });
            DirectorCaptorFor = SafeDelegate<Func<CombatBrain, CombatBrain, bool, CombatBrain>>(typeof(BattleDirector), "CaptorFor", new[] { typeof(CombatBrain), typeof(CombatBrain), typeof(bool) });
            CommandWheelDirectorRef = SafeFieldRef<CommandWheel, BattleDirector>("director");
            CommandWheelChosenRef = SafeFieldRef<CommandWheel, int>("chosen");
            CommandWheelAimAtOpenRef = SafeFieldRef<CommandWheel, Vector3>("aimAtOpen");
            CommandWheelGive = SafeDelegate<Action<CommandWheel, CombatBrain, CommandOrders.Kind>>(typeof(CommandWheel), "Give", new[] { typeof(CombatBrain), typeof(CommandOrders.Kind) });
            SandboxEditorHold = SafeDelegate<Action<SandboxEditor, bool>>(typeof(SandboxEditor), "Hold", new[] { typeof(bool) });

            AllCriticalRefsReady = RoundRefsReady
                && BrainTargetRef != null && BrainEnemyRef != null && BrainSteer != null
                && BrainCanSee != null && BrainClear != null && BrainInCoverFrom != null
                && BrainShoot != null && BrainEnterMode != null && BrainEndAid != null
                && TargetTraumaRef != null && TargetBleedingRef != null
                && TargetLookArmour != null && TargetEnterPhase != null && TargetDie != null
                && DirectorPossess != null;
        }

        /// <summary>
        /// Safe reader for CombatBrain.aid private enum as int (returns 0 on null/missing binding).
        /// </summary>
        public static int GetBrainAidInt(CombatBrain brain)
        {
            if (brain == null || fiBrainAid == null) return 0;
            try
            {
                object val = fiBrainAid.GetValue(brain);
                return val != null ? Convert.ToInt32(val) : 0;
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("ReflectionCache.GetBrainAidInt", ex);
                return 0;
            }
        }

        /// <summary>
        /// Safe reader for FleshDamage.Skin.Wounds collection count (returns 0 on null/missing binding).
        /// </summary>
        public static int GetFleshSkinWoundsCount(object skin)
        {
            if (skin == null || fiFleshSkinWounds == null) return 0;
            try
            {
                ICollection col = fiFleshSkinWounds.GetValue(skin) as ICollection;
                return col != null ? col.Count : 0;
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("ReflectionCache.GetFleshSkinWoundsCount", ex);
                return 0;
            }
        }

        public static Type SafeInnerType(Type outer, params string[] candidateNames)
        {
            if (outer == null || candidateNames == null || candidateNames.Length == 0) return null;
            for (int i = 0; i < candidateNames.Length; i++)
            {
                string name = candidateNames[i];
                if (string.IsNullOrEmpty(name)) continue;
                try
                {
                    Type inner = AccessTools.Inner(outer, name);
                    if (inner != null)
                    {
                        if (i > 0)
                        {
                            Plugin.Log?.LogWarning($"[ReflectionCache] Inner type fallback matched: {outer.Name}.{name} (primary '{candidateNames[0]}' not found)");
                        }
                        return inner;
                    }
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught($"ReflectionCache.Inner.{outer.Name}.{name}", ex);
                }
            }
            return null;
        }

        public static FieldInfo SafeField(Type type, Type expectedType, params string[] candidateNames)
        {
            if (type == null || candidateNames == null || candidateNames.Length == 0) return null;
            for (int i = 0; i < candidateNames.Length; i++)
            {
                string name = candidateNames[i];
                if (string.IsNullOrEmpty(name)) continue;
                try
                {
                    FieldInfo fi = AccessTools.Field(type, name);
                    if (fi == null) continue;
                    if (expectedType != null && !expectedType.IsAssignableFrom(fi.FieldType))
                    {
                        Plugin.Log?.LogWarning($"[ReflectionCache] Field type drift on {type.Name}.{name}: expected {expectedType.Name}, actual {fi.FieldType.Name}");
                        continue;
                    }
                    if (i > 0)
                    {
                        Plugin.Log?.LogWarning($"[ReflectionCache] Field fallback matched: {type.Name}.{name} (primary '{candidateNames[0]}' not found)");
                    }
                    return fi;
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught($"ReflectionCache.Field.{type.Name}.{name}", ex);
                }
            }
            return null;
        }

        public static PropertyInfo SafeProperty(Type type, string propertyName)
        {
            if (type == null || string.IsNullOrEmpty(propertyName)) return null;
            try
            {
                return AccessTools.Property(type, propertyName);
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught($"ReflectionCache.Prop.{type.Name}.{propertyName}", ex);
                return null;
            }
        }

        public static MethodInfo SafeMethod(Type type, string methodName, Type[] argTypes)
        {
            if (type == null || string.IsNullOrEmpty(methodName)) return null;
            try
            {
                return AccessTools.Method(type, methodName, argTypes);
            }
            catch (AmbiguousMatchException ex)
            {
                ModDiagnostics.LogCaught($"ReflectionCache.Ambiguous.{type.Name}.{methodName}", ex);
                return null;
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught($"ReflectionCache.Method.{type.Name}.{methodName}", ex);
                return null;
            }
        }

        public static AccessTools.FieldRef<T, F> SafeFieldRef<T, F>(string fieldName) where T : class
        {
            return SafeFieldRefWithFallback<T, F>(fieldName);
        }

        public static AccessTools.FieldRef<T, F> SafeFieldRefWithFallback<T, F>(params string[] candidateNames) where T : class
        {
            if (candidateNames == null || candidateNames.Length == 0) return null;
            Type ownerType = typeof(T);
            for (int i = 0; i < candidateNames.Length; i++)
            {
                string fieldName = candidateNames[i];
                if (string.IsNullOrEmpty(fieldName)) continue;
                try
                {
                    FieldInfo fi = AccessTools.Field(ownerType, fieldName);
                    if (fi == null) continue;
                    if (fi.IsStatic)
                    {
                        Plugin.Log?.LogWarning($"[ReflectionCache] Field {ownerType.Name}.{fieldName} is static; expected instance field.");
                        continue;
                    }
                    if (fi.FieldType != typeof(F))
                    {
                        Plugin.Log?.LogWarning($"[ReflectionCache] Field type drift on {ownerType.Name}.{fieldName}: expected {typeof(F).Name}, actual {fi.FieldType.Name}");
                        continue;
                    }
                    if (i > 0)
                    {
                        Plugin.Log?.LogWarning($"[ReflectionCache] FieldRef fallback matched: {ownerType.Name}.{fieldName} (primary '{candidateNames[0]}' not found)");
                    }
                    return AccessTools.FieldRefAccess<T, F>(fi);
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught($"ReflectionCache.{ownerType.Name}.{fieldName}", ex);
                }
            }
            return null;
        }

        public static AccessTools.FieldRef<F> SafeStaticFieldRef<F>(Type type, string fieldName)
        {
            return SafeStaticFieldRefWithFallback<F>(type, fieldName);
        }

        public static AccessTools.FieldRef<F> SafeStaticFieldRefWithFallback<F>(Type type, params string[] candidateNames)
        {
            if (type == null || candidateNames == null || candidateNames.Length == 0) return null;
            for (int i = 0; i < candidateNames.Length; i++)
            {
                string fieldName = candidateNames[i];
                if (string.IsNullOrEmpty(fieldName)) continue;
                try
                {
                    FieldInfo fi = AccessTools.Field(type, fieldName);
                    if (fi == null) continue;
                    if (!fi.IsStatic)
                    {
                        Plugin.Log?.LogWarning($"[ReflectionCache] Field {type.Name}.{fieldName} is instance; expected static field.");
                        continue;
                    }
                    if (fi.FieldType != typeof(F))
                    {
                        Plugin.Log?.LogWarning($"[ReflectionCache] Static field type drift on {type.Name}.{fieldName}: expected {typeof(F).Name}, actual {fi.FieldType.Name}");
                        continue;
                    }
                    if (i > 0)
                    {
                        Plugin.Log?.LogWarning($"[ReflectionCache] StaticFieldRef fallback matched: {type.Name}.{fieldName} (primary '{candidateNames[0]}' not found)");
                    }
                    return AccessTools.StaticFieldRefAccess<F>(fi);
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught($"ReflectionCache.{type.Name}.{fieldName}", ex);
                }
            }
            return null;
        }

        public static AccessTools.FieldRef<object, F> SafeObjectFieldRef<F>(FieldInfo fi, string label)
        {
            if (fi == null) return null;
            if (fi.IsStatic || fi.FieldType != typeof(F))
            {
                Plugin.Log?.LogWarning($"[ReflectionCache] ObjectFieldRef mismatch on {label}: static={fi.IsStatic}, expected={typeof(F).Name}, actual={fi.FieldType.Name}");
                return null;
            }
            try
            {
                return AccessTools.FieldRefAccess<object, F>(fi);
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught($"ReflectionCache.ObjRef.{label}", ex);
                return null;
            }
        }

        public static TDel SafeDelegate<TDel>(Type type, string methodName, Type[] argTypes) where TDel : Delegate
        {
            MethodInfo mi = SafeMethod(type, methodName, argTypes);
            return SafeDelegateFromMethod<TDel>(mi, $"{type?.Name}.{methodName}");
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
