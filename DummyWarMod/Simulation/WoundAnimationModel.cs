using System;

namespace DummyWarMod.Simulation
{
    public enum WoundAnimKind
    {
        None = 0,
        NeckArtery = 1,       // Both hands clutch throat, kneels, pulsing bright-crimson carotid jet
        FemoralLegArtery = 2, // Drops down, BOTH hands grab wounded thigh/groin, pulsing bright femoral jet!
        LegLimpStumble = 3,   // Heavy limp, reduced speed, hand occasionally steadies thigh
        AbdomenGut = 4,       // Doubles over sharply (Hunch ~0.95), hands press stomach, slow stagger
        ChestLung = 5,        // Staggers back, gasping hunched posture, clutches chest/ribs, coughs blood
        ArmShoulder = 6,      // Drops 2-handed rifle, holds injured arm/shoulder against chest
        HelmetConcussion = 7, // Head snaps back, hands cover head/ears in dazed stagger for 1.8-3.0s
        SpinalParalysis = 8,  // Thoracic/Lumbar/Cervical spine hit: IMMEDIATE leg collapse, stays conscious, props up/drags on arms!
        EyesFaceBlind = 9,    // Eyes/Jaw hit: drops weapon, clutches face with both hands, staggers blindly
        HeartStaggerCollapse = 10, // Heart hit: 1.5-2.5s adrenaline stagger clutching left chest, then collapses
        KidneyBackSpasm = 11, // Kidney/flank hit: sharp back arch spasm, drops to knee clutching lower back
        PelvisCollapse = 12   // Pelvis fracture: immediate collapse into seated/prone sprawl clutching hip
    }

    public struct WoundAnimSnapshot
    {
        public WoundAnimKind Kind;
        public int Variant;               // 0..2 distinct procedural posture/gesture variation!
        public bool Active;
        public bool ClutchWithBothHands;
        public bool ClutchWithOffHand;
        public bool DropTwoHandWeapon;
        public bool ForceKneelOrSit;
        public bool ForceProne;
        public bool ParalyzedLegsSprawl;  // Spine hit: legs go totally limp, torso tries to prop on arms while ALIVE!
        public bool DisorientedStagger;
        public float TargetHunch;          // 0..1
        public float SpeedMultiplier;      // 0..1
        public float PulseIntensity01;     // Systolic arterial spurt wave (0..1)
        public float Pressure01;           // Effective blood pressure (0..1)
        public float ExtraBleedMlPerSec;   // Additional arterial/organ blood loss
        public int TargetSide;             // 0 = Left limb, 1 = Right limb, -1 = Center
        public float AgeSec;
    }

    /// <summary>
    /// Pure simulation state machine for rich, anatomically accurate procedural hit & wound animations:
    /// Neck carotid clutch, Femoral thigh artery clutch + spurt, Leg limp/stumble,
    /// Abdomen gut hunch/clutch, Chest/Lung gasp & clutch, Arm/Shoulder drop & guard, and Helmet/Blast concussion.
    /// </summary>
    public sealed class WoundAnimationModel
    {
        public WoundAnimKind ActiveKind { get; private set; }
        public float AgeSec { get; private set; }
        public float DurationSec { get; private set; }
        public float Severity { get; private set; }
        public int LimbSide { get; private set; } = -1; // 0 = left, 1 = right
        public int Variant { get; private set; }
        public bool Stabilized { get; private set; }
        private float deadAgeSec;

        public bool Active => ActiveKind != WoundAnimKind.None && !Stabilized;

        private static int PriorityOf(WoundAnimKind k)
        {
            switch (k)
            {
                case WoundAnimKind.SpinalParalysis: return 105;
                case WoundAnimKind.NeckArtery: return 100;
                case WoundAnimKind.HeartStaggerCollapse: return 96;
                case WoundAnimKind.FemoralLegArtery: return 92;
                case WoundAnimKind.EyesFaceBlind: return 88;
                case WoundAnimKind.PelvisCollapse: return 84;
                case WoundAnimKind.ChestLung: return 75;
                case WoundAnimKind.AbdomenGut: return 70;
                case WoundAnimKind.KidneyBackSpasm: return 68;
                case WoundAnimKind.HelmetConcussion: return 65;
                case WoundAnimKind.ArmShoulder: return 55;
                case WoundAnimKind.LegLimpStumble: return 45;
                default: return 0;
            }
        }

        public static WoundAnimKind ClassifyFromOrgans(AnatomicalOrgan organs, bool helmetStopped)
        {
            if (helmetStopped) return WoundAnimKind.HelmetConcussion;
            if ((organs & (AnatomicalOrgan.CervicalSpine | AnatomicalOrgan.ThoracicSpine | AnatomicalOrgan.LumbarSpine)) != 0)
                return WoundAnimKind.SpinalParalysis;
            if ((organs & (AnatomicalOrgan.CarotidArtery | AnatomicalOrgan.Trachea)) != 0)
                return WoundAnimKind.NeckArtery;
            if ((organs & AnatomicalOrgan.Heart) != 0)
                return WoundAnimKind.HeartStaggerCollapse;
            if ((organs & (AnatomicalOrgan.Eyes | AnatomicalOrgan.Jaw)) != 0)
                return WoundAnimKind.EyesFaceBlind;
            if ((organs & AnatomicalOrgan.FemoralArtery) != 0)
                return WoundAnimKind.FemoralLegArtery;
            if ((organs & AnatomicalOrgan.PelvisBone) != 0)
                return WoundAnimKind.PelvisCollapse;
            if ((organs & (AnatomicalOrgan.LeftLung | AnatomicalOrgan.RightLung | AnatomicalOrgan.Diaphragm)) != 0)
                return WoundAnimKind.ChestLung;
            if ((organs & AnatomicalOrgan.Kidneys) != 0)
                return WoundAnimKind.KidneyBackSpasm;
            if ((organs & (AnatomicalOrgan.Liver | AnatomicalOrgan.Spleen | AnatomicalOrgan.StomachGut | AnatomicalOrgan.Aorta)) != 0)
                return WoundAnimKind.AbdomenGut;
            if ((organs & (AnatomicalOrgan.BrachialArtery | AnatomicalOrgan.ArmShoulderBone)) != 0)
                return WoundAnimKind.ArmShoulder;
            if ((organs & AnatomicalOrgan.FemurOrKnee) != 0)
                return WoundAnimKind.LegLimpStumble;
            return WoundAnimKind.None;
        }

        public static WoundAnimKind ClassifyHit(
            bool isHead,
            float headLocalY,
            bool isChest,
            float chestLocalY,
            bool isPelvis,
            bool isThigh,
            bool isShinOrFoot,
            bool isArm,
            bool hitArtery,
            bool hitLungOrHeart,
            bool hitGut,
            bool helmetStopped,
            float energy)
        {
            if (float.IsNaN(headLocalY) || float.IsInfinity(headLocalY)) headLocalY = 0f;
            if (float.IsNaN(chestLocalY) || float.IsInfinity(chestLocalY)) chestLocalY = 0f;
            if (float.IsNaN(energy) || float.IsInfinity(energy)) energy = 0f;
            headLocalY = SimMath.Sanitize(headLocalY); chestLocalY = SimMath.Sanitize(chestLocalY); energy = SimMath.Sanitize(energy);
            if (helmetStopped)
                return WoundAnimKind.HelmetConcussion;

            if (NeckWoundModel.IsNeckHit(isHead, headLocalY, isChest, chestLocalY))
                return WoundAnimKind.NeckArtery;

            if (isThigh && (hitArtery || energy >= 2.2f))
                return WoundAnimKind.FemoralLegArtery;

            if (isThigh || isShinOrFoot)
                return WoundAnimKind.LegLimpStumble;

            if (isPelvis && (hitGut || hitArtery || energy >= 1.3f))
                return WoundAnimKind.AbdomenGut;

            if (isChest && (hitLungOrHeart || energy >= 1.6f))
                return WoundAnimKind.ChestLung;

            if (isArm && energy >= 1.0f)
                return WoundAnimKind.ArmShoulder;

            return WoundAnimKind.None;
        }

        public void Trigger(WoundAnimKind kind, float energy, int limbSide = -1, int variant = 0)
        {
            energy = SimMath.Sanitize(energy);
            if (kind == WoundAnimKind.None) return;
            // Higher priority wounds (like Spine, Neck, Heart or Femoral artery) override milder ones
            if (Active && PriorityOf(kind) < PriorityOf(ActiveKind))
                return;

            ActiveKind = kind;
            Stabilized = false;
            LimbSide = limbSide;
            Variant = (int)((uint)variant % 3u);
            AgeSec = 0f;
            deadAgeSec = 0f;
            Severity = SimMath.Clamp(0.65f + energy * 0.35f, 0.60f, 2.0f);

            switch (kind)
            {
                case WoundAnimKind.SpinalParalysis:
                case WoundAnimKind.NeckArtery:
                case WoundAnimKind.FemoralLegArtery:
                case WoundAnimKind.PelvisCollapse:
                case WoundAnimKind.HeartStaggerCollapse:
                    DurationSec = 999f; // Persists until treated or unconscious/dead
                    break;
                case WoundAnimKind.EyesFaceBlind:
                    DurationSec = 24f;
                    break;
                case WoundAnimKind.AbdomenGut:
                case WoundAnimKind.KidneyBackSpasm:
                    DurationSec = 14f;
                    break;
                case WoundAnimKind.ChestLung:
                    DurationSec = 11f;
                    break;
                case WoundAnimKind.ArmShoulder:
                    DurationSec = 7.5f;
                    break;
                case WoundAnimKind.LegLimpStumble:
                    DurationSec = 18f;
                    break;
                case WoundAnimKind.HelmetConcussion:
                    DurationSec = SimMath.Clamp(1.8f + energy * 0.55f, 1.8f, 3.4f);
                    break;
                default:
                    DurationSec = 3f;
                    break;
            }
        }

        public void TriggerBlastConcussion(float intensity01)
        {
            intensity01 = SimMath.Sanitize(intensity01);
            if (intensity01 < 0.25f) return;
            if (Active && PriorityOf(WoundAnimKind.HelmetConcussion) < PriorityOf(ActiveKind))
                return;
            ActiveKind = WoundAnimKind.HelmetConcussion;
            Stabilized = false;
            LimbSide = -1;
            Variant = 0;
            AgeSec = 0f;
            deadAgeSec = 0f;
            Severity = SimMath.Clamp(intensity01 * 1.4f, 0.5f, 1.8f);
            DurationSec = SimMath.Clamp(1.6f + intensity01 * 2.2f, 1.6f, 3.8f);
        }

        public void Stabilize()
        {
            Stabilized = true;
            ActiveKind = WoundAnimKind.None;
            AgeSec = 0f;
            deadAgeSec = 0f;
            Severity = 0f;
        }

        public void Reset()
        {
            ActiveKind = WoundAnimKind.None;
            AgeSec = 0f;
            deadAgeSec = 0f;
            DurationSec = 0f;
            Severity = 0f;
            LimbSide = -1;
            Stabilized = false;
        }

        public WoundAnimSnapshot Step(float dt, float heartPhase, float bloodPressure01, float consciousness01, bool isDead)
        {
            dt = SimMath.SafeDt(dt); heartPhase = SimMath.Sanitize(heartPhase); bloodPressure01 = SimMath.Sanitize(bloodPressure01); consciousness01 = SimMath.Sanitize(consciousness01);
            if (!Active) return default;
            if (float.IsNaN(dt) || float.IsInfinity(dt) || dt < 0f) dt = 0f;
            if (dt > 0f)
            {
                AgeSec += dt;
                if (isDead) deadAgeSec += dt;
            }

            // Non-persistent transient animations expire gracefully once duration passes
            bool persistent = ActiveKind == WoundAnimKind.NeckArtery
                || ActiveKind == WoundAnimKind.FemoralLegArtery
                || ActiveKind == WoundAnimKind.SpinalParalysis
                || ActiveKind == WoundAnimKind.PelvisCollapse
                || ActiveKind == WoundAnimKind.HeartStaggerCollapse;
            if (!persistent)
            {
                if (isDead || AgeSec >= DurationSec)
                {
                    Reset();
                    return default;
                }
            }
            else if (isDead && deadAgeSec > 10f)
            {
                Reset();
                return default;
            }

            float pressure = SimMath.Clamp01(bloodPressure01);
            if (isDead) pressure *= (float)Math.Exp(-Math.Max(0f, deadAgeSec - 1f) * 0.25f);

            double s = Math.Sin(heartPhase * Math.PI * 2.0);
            float pulse = (!isDead && s > 0.0) ? (float)(s * s * s * s) : 0f;
            bool conscious = !isDead && consciousness01 >= 0.20f;

            var snap = new WoundAnimSnapshot
            {
                Kind = ActiveKind,
                Variant = Variant,
                Active = true,
                Pressure01 = pressure,
                PulseIntensity01 = pulse * pressure,
                TargetSide = LimbSide,
                AgeSec = AgeSec,
                SpeedMultiplier = 1f
            };

            switch (ActiveKind)
            {
                case WoundAnimKind.NeckArtery:
                    snap.ClutchWithBothHands = conscious;
                    snap.DropTwoHandWeapon = conscious;
                    snap.ForceKneelOrSit = conscious && (AgeSec >= 1.25f || pressure < 0.72f || consciousness01 < 0.65f);
                    snap.TargetHunch = 0.85f;
                    snap.SpeedMultiplier = 0.0f;
                    snap.ExtraBleedMlPerSec = (isDead ? 6f : (52f * Severity * (0.35f + 1.45f * pulse))) * pressure * (conscious ? 0.72f : 1.0f);
                    break;

                case WoundAnimKind.FemoralLegArtery:
                    // Immediately drops down on knee/ground grabbing the severed femoral artery in the thigh!
                    snap.ClutchWithBothHands = conscious;
                    snap.DropTwoHandWeapon = conscious;
                    snap.ForceKneelOrSit = conscious;
                    snap.ForceProne = conscious && (AgeSec > 3.5f || pressure < 0.52f);
                    snap.TargetHunch = 0.95f;
                    snap.SpeedMultiplier = 0.08f; // Barely able to drag/crawl
                    // Femoral artery pumps fiercely with heartbeat; direct hand pressure slows it ~30%
                    snap.ExtraBleedMlPerSec = (isDead ? 5f : (44f * Severity * (0.35f + 1.40f * pulse))) * pressure * (conscious ? 0.70f : 1.0f);
                    break;

                case WoundAnimKind.LegLimpStumble:
                    snap.ClutchWithOffHand = conscious && AgeSec < 2.2f;
                    snap.TargetHunch = 0.35f;
                    snap.SpeedMultiplier = AgeSec < 1.2f ? 0.42f : 0.64f;
                    break;

                case WoundAnimKind.AbdomenGut:
                    snap.ClutchWithBothHands = conscious && AgeSec < 4.0f;
                    snap.ClutchWithOffHand = conscious && AgeSec >= 4.0f;
                    snap.DropTwoHandWeapon = conscious && Severity >= 1.15f && AgeSec < 4.0f;
                    snap.ForceKneelOrSit = conscious && AgeSec >= 2.2f && Severity >= 1.2f;
                    snap.TargetHunch = 0.92f;
                    snap.SpeedMultiplier = 0.38f;
                    snap.ExtraBleedMlPerSec = !isDead ? (10f * Severity * pressure) : 0f;
                    break;

                case WoundAnimKind.ChestLung:
                    snap.ClutchWithOffHand = conscious && AgeSec < 4.5f;
                    snap.ForceKneelOrSit = conscious && Severity >= 1.35f && AgeSec >= 1.0f && AgeSec < 5.0f;
                    snap.TargetHunch = 0.68f;
                    snap.SpeedMultiplier = 0.55f;
                    snap.ExtraBleedMlPerSec = !isDead ? (14f * Severity * pressure) : 0f;
                    break;

                case WoundAnimKind.ArmShoulder:
                    snap.DropTwoHandWeapon = conscious && AgeSec < 0.8f;
                    snap.ClutchWithOffHand = conscious && AgeSec < 3.6f;
                    snap.TargetHunch = 0.30f;
                    snap.SpeedMultiplier = 0.88f;
                    break;

                case WoundAnimKind.HelmetConcussion:
                    snap.ClutchWithBothHands = conscious && AgeSec < 1.6f;
                    snap.DisorientedStagger = conscious;
                    snap.TargetHunch = 0.60f;
                    snap.SpeedMultiplier = 0.35f;
                    break;

                case WoundAnimKind.SpinalParalysis:
                    // Immediately drops paralyzed below injury, stays ALIVE & conscious!
                    // Variant 0: tries to prop up on elbows looking down; Variant 1: grips waist/lower back; Variant 2: sprawls crawling slowly with arms
                    snap.ParalyzedLegsSprawl = conscious;
                    snap.ForceProne = conscious;
                    snap.DropTwoHandWeapon = conscious && (Variant != 2 || AgeSec < 1.5f);
                    snap.ClutchWithOffHand = conscious && Variant == 1;
                    snap.TargetHunch = 0.55f;
                    snap.SpeedMultiplier = 0.0f;
                    snap.ExtraBleedMlPerSec = !isDead ? (6f * Severity * pressure) : 0f;
                    break;

                case WoundAnimKind.EyesFaceBlind:
                    // Covers eyes/face with both hands, drops weapon, staggers blindly backward
                    snap.ClutchWithBothHands = conscious;
                    snap.DropTwoHandWeapon = conscious;
                    snap.DisorientedStagger = conscious;
                    snap.ForceKneelOrSit = conscious && AgeSec > 3.5f && Variant != 2;
                    snap.TargetHunch = 0.50f;
                    snap.SpeedMultiplier = 0.28f;
                    snap.ExtraBleedMlPerSec = !isDead ? (8f * Severity * pressure) : 0f;
                    break;

                case WoundAnimKind.HeartStaggerCollapse:
                    // Adrenaline stagger for 1.6..2.4s clutching left chest, then catastrophic collapse!
                    snap.ClutchWithBothHands = conscious && (Variant == 0 || AgeSec > 1.2f);
                    snap.ClutchWithOffHand = conscious && Variant != 0 && AgeSec <= 1.2f;
                    snap.DropTwoHandWeapon = conscious && AgeSec >= 0.9f;
                    snap.ForceKneelOrSit = conscious && AgeSec >= 1.5f;
                    snap.ForceProne = conscious && AgeSec >= 2.6f;
                    snap.TargetHunch = 0.88f;
                    snap.SpeedMultiplier = AgeSec < 1.5f ? 0.32f : 0.0f;
                    snap.ExtraBleedMlPerSec = !isDead ? (75f * Severity * pressure) : 0f;
                    break;

                case WoundAnimKind.KidneyBackSpasm:
                    // Sharp lower-back spasm, clutches flank/kidney, drops to knee
                    snap.ClutchWithOffHand = conscious;
                    snap.ForceKneelOrSit = conscious && AgeSec >= 0.6f && AgeSec < 6.0f;
                    snap.TargetHunch = Variant == 0 ? 0.80f : 0.45f;
                    snap.SpeedMultiplier = 0.36f;
                    snap.ExtraBleedMlPerSec = !isDead ? (15f * Severity * pressure) : 0f;
                    break;

                case WoundAnimKind.PelvisCollapse:
                    // Cannot bear weight on hip girdle -> immediately sits/sprawls grabbing hip
                    snap.ClutchWithBothHands = conscious && AgeSec < 4.0f;
                    snap.ClutchWithOffHand = conscious && AgeSec >= 4.0f;
                    snap.DropTwoHandWeapon = conscious && Variant == 0;
                    snap.ForceKneelOrSit = conscious;
                    snap.ForceProne = conscious && AgeSec >= 2.4f;
                    snap.TargetHunch = 0.78f;
                    snap.SpeedMultiplier = 0.10f;
                    snap.ExtraBleedMlPerSec = !isDead ? (20f * Severity * pressure) : 0f;
                    break;
            }

            return snap;
        }
    }
}
