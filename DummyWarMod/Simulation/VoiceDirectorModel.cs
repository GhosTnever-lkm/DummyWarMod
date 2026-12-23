using System;
using System.Collections.Generic;

namespace DummyWarMod.Simulation
{
    public enum VoiceCategory
    {
        ThroatChoke = 0,         // Wet choking/wheezing/gurgling when shot in throat/trachea/carotid
        LungWheezeCough = 1,     // Raspy wheezing & coughing blood (lung/diaphragm hit)
        SpinalShock = 2,         // Spinal cord paralysis shock cry
        PainHit = 3,             // Sharp impact yell/grunt/curse on hit
        WoundAgonyGroan = 4,     // Strained agony groans (abdomen/kidney/femoral/pelvis)
        MedicHelpCall = 5,       // Wounded calling allies/medic for help
        PleadMercy = 6,          // Surrendering / begging not to shoot
        CommanderNoSurrender = 7,// Commander fierce rally shout
        CommanderFlankAttack = 8,// Squad flanking / assault push shout
        SuppressionPinned = 9,   // Pinned under heavy fire
        GrenadeThrow = 10,       // Throwing grenade shout
        GrenadeWarning = 11,     // Incoming enemy grenade panic warning
        WitnessExecutionRage = 12,// Witnessed POW execution / comrade killed rage
        PerfidyAmbush = 13,      // Fake-surrender ambush shout
        CivilianPanic = 14,      // Civilian flee / panic scream
        CivilianPlead = 15,      // Civilian begging mercy
        BoneShatterScream = 16,  // Shattered knee / femur / pelvis / bone fracture scream!
        MouthMuffledGroan = 17,  // Shattered jaw / mouth wound -> muffled closed-mouth bloody groan (NO clear words!)
        DefensiveCowerPlead = 18,// Wounded soldier shielding face with hands when enemy approaches/aims!
        SquadContactCallout = 19,// Tactical directional enemy spotting callout ("Контакт! Противник в том секторе!")
        PowDemandSurrender = 20, // Player surrender demand shout ('Y')
        PowCmdFollow = 21,       // Player POW command [1]: Follow Me!
        PowCmdKneel = 22,        // Player POW command [2]: Kneel Down!
        PowCmdProne = 23,        // Player POW command [3]: Lie Prone!
        PowCmdDisarm = 24,       // Player POW command [4]: Drop ALL weapons!
        PowCmdRear = 25,         // Player POW command [5]: Send to Rear!
        PowCmdRelease = 26,      // Player POW command [6]: Release!
        ReloadingCoverMe = 27,   // Friendly/enemy tactical reload callout ("Перезаряжаюсь, прикрой!")
        MagEmpty = 28,           // Magazine dry / out of ammo ("Пустой!")
        WeaponJammed = 29,       // Weapon malfunction / jam ("Клин!")
        MedicEvacDrag = 30,      // Medic/ally dragging wounded to cover ("Держись, тащу!")
        MedicTreating = 31,      // Medic applying tourniquet/bandage ("Жгут пошёл!")
        PowDemandSurrenderSoft = 32,  // 1st Y surrender demand: calm/firm ("Бросай оружие! Руки вверх!")
        PowDemandSurrenderFirm = 33,  // 2nd Y surrender demand: firmer ("Я сказал, бросай оружие!")
        PowDemandSurrenderHarsh = 34, // 3rd+ Y / warning shot: fierce shout ("На землю! Живо!")
        KillConfirm = 35,             // Enemy eliminated ("Попал! / Готов! / Цель уничтожена!")
        AllyDownCall = 36,            // Teammate killed ("Потеряли бойца! / Санитар!")
        CqbRoomClear = 37,            // CQB room/sector cleared ("Чисто! / Комната чиста!")
        SquadOrderAck = 38,           // Ally acknowledging player squad order ("Принял! / Выполняю!") [IDEA-001D]
        FlashbangOut = 39,            // Throwing flashbang warning ("Флэш!")
        ThreatSniper = 40,            // Spotting sniper threat ("Снайпер!")
        ThreatDrone = 41,             // Spotting FPV drone threat ("Дрон!")
        ThreatMortar = 42,            // Incoming mortar/artillery warning ("Миномёт!")
        LowAmmo = 43,                 // Running low on magazines ("Мало патронов!")
        CoveringRetreat = 44,         // Falling back under fire ("Прикрой, отхожу!")
        MedicThanks = 45,             // Thanking medic after treatment ("Спасибо!")
        PowInterrogated = 46,         // Prisoner giving up intel during interrogation
        PowBoundReaction = 47         // Prisoner reacting while wrists are being bound
    }

    public enum WoundSeverityTier
    {
        Normal = 0,
        Graze = 1,
        Heavy = 2
    }

    public enum VoiceTeamRelation
    {
        Unknown = 0,
        Friendly = 1,
        Enemy = 2
    }

    public struct VoiceTeamAcousticProfile
    {
        public bool UseRadioComms;
        public bool PlayRadioSquelch;
        public float RadioLowPassHz;
        public float RadioMinGain;
        public float SpatialBlend;
        public float TeamPitchMultiplier;
    }

    public enum SpeakerGenderAge
    {
        AdultMale = 0,
        AdultFemale = 1,
        Child = 2,
        Elderly = 3
    }

    public struct VoiceAcoustics3D
    {
        public float DirectGain;          // 0..1 physically attenuated 3D amplitude
        public float LowPassCutoffHz;     // Air high-frequency absorption + wall occlusion cutoff
        public float PropagationDelaySec; // Speed of sound (dist / 343 m/s)
        public float NearReferenceMeters; // Realistic human vocal near-field (0.85 .. 1.65m, NOT 6m!)
        public float MaxAudibleMeters;
    }

    public struct VoiceRequest
    {
        public int SpeakerId;
        public VoiceCategory Category;
        public SpeakerGenderAge SpeakerKind;
        public float DistanceToListener;
        public float NowSec;
        public bool IsDead;
        public bool IsUnconscious;
        public bool ThroatDamaged;       // Trachea / Carotid -> blocks ALL speech/screams; only ThroatChoke!
        public bool MouthDamaged;        // Jaw / Mouth -> blocks ALL articulate words; transmutes pain/pleas to MouthMuffledGroan!
        public bool LungDamaged;         // Punctured lung -> blocks loud shouting, halves volume/range, transmutes screams to LungWheezeCough!
        public bool WindKnockedOut;      // Ribs / Diaphragm -> blocks loud shouting for ~4.8s!
        public bool BypassGlobalCooldown;// Explicit player self-actions (e.g. actual grenade throw) never get muted by an unrelated NPC's recent shout
        public VoiceTeamRelation TeamRelation;
        public int VariantCount;
        public int Seed;
    }

    public struct GrenadePerceptionInput
    {
        public bool ObserverAlive;
        public bool ObserverConscious;
        public bool ObserverCaptive;
        public bool ObserverBlinded;
        public bool ObserverIsPlayer;
        public bool IsSameTeamGrenade;
        public bool IsOwnThrownGrenade;
        public float GrenadeAgeSec;
        public float DistanceMeters;
        public float GrenadeSpeedMps;
        public float ViewAngleDeg;
        public bool HasClearLineOfSight;
    }

    /// <summary>
    /// Pure simulation perception & timing gates for battlefield voice triggers.
    /// Prevents telepathic 360-degree / through-wall warnings, involuntary player shouts,
    /// and simultaneous 0ms call-and-response voice collisions.
    /// </summary>
    public static class VoicePerceptionModel
    {
        public const float MinGrenadeReactionSec = 0.32f;
        public const float PlayerGrenadeReactionSec = 0.45f;
        public const float NpcGrenadeVisualRangeM = 13.5f;
        public const float NpcGrenadeVisualFovHalfDeg = 72f;
        public const float NpcGrenadeClinkRangeM = 4.2f;
        public const float NpcGrenadeClinkMinAgeSec = 0.65f;
        public const float NpcGrenadeClinkMaxSpeedMps = 6.5f;
        public const float PlayerGrenadeVisualRangeM = 9.5f;
        public const float PlayerGrenadeVisualFovHalfDeg = 48f;

        public static bool CanPerceiveGrenadeWarning(in GrenadePerceptionInput inp)
        {
            if (!inp.ObserverAlive || !inp.ObserverConscious || inp.ObserverCaptive || inp.ObserverBlinded)
                return false;
            if (inp.IsOwnThrownGrenade)
                return false;
            if (float.IsNaN(inp.GrenadeAgeSec) || float.IsInfinity(inp.GrenadeAgeSec)
                || float.IsNaN(inp.DistanceMeters) || float.IsInfinity(inp.DistanceMeters)
                || float.IsNaN(inp.ViewAngleDeg) || float.IsInfinity(inp.ViewAngleDeg)
                || float.IsNaN(inp.GrenadeSpeedMps) || float.IsInfinity(inp.GrenadeSpeedMps))
                return false;
            if (inp.DistanceMeters < 0f || inp.GrenadeAgeSec < MinGrenadeReactionSec)
                return false;
            if (!inp.HasClearLineOfSight)
                return false;

            float absAngle = Math.Abs(inp.ViewAngleDeg);

            if (inp.ObserverIsPlayer)
            {
                // Player avatar NEVER yells at grenades behind their back, behind walls, or thrown by own team.
                if (inp.IsSameTeamGrenade) return false;
                if (inp.GrenadeAgeSec < PlayerGrenadeReactionSec) return false;
                return inp.DistanceMeters <= PlayerGrenadeVisualRangeM
                    && absAngle <= PlayerGrenadeVisualFovHalfDeg;
            }

            if (inp.IsSameTeamGrenade)
            {
                // Friendly grenade: only panic if a live friendly grenade literally lands right in front of an ally!
                return inp.GrenadeAgeSec >= NpcGrenadeClinkMinAgeSec
                    && inp.DistanceMeters <= NpcGrenadeClinkRangeM
                    && absAngle <= 62f;
            }

            // Enemy grenade seen inside NPC's forward visual cone with clear LOS
            if (inp.DistanceMeters <= NpcGrenadeVisualRangeM && absAngle <= NpcGrenadeVisualFovHalfDeg)
                return true;

            // Audible metallic bounce/clink right at NPC's boots (same room / clear LOS, already slowed/landed)
            if (inp.DistanceMeters <= NpcGrenadeClinkRangeM
                && inp.GrenadeAgeSec >= NpcGrenadeClinkMinAgeSec
                && inp.GrenadeSpeedMps <= NpcGrenadeClinkMaxSpeedMps)
                return true;

            return false;
        }

        public static bool CanVisuallySpotTarget(
            bool observerAlive,
            bool observerConscious,
            bool observerBlinded,
            float viewAngleDeg,
            float distanceMeters,
            float maxFovHalfAngleDeg,
            float maxRangeMeters,
            bool hasClearLos,
            float closeProximityOverrideM = 0f)
        {
            if (!observerAlive || !observerConscious || observerBlinded || !hasClearLos)
                return false;
            if (float.IsNaN(viewAngleDeg) || float.IsInfinity(viewAngleDeg)
                || float.IsNaN(distanceMeters) || float.IsInfinity(distanceMeters))
                return false;
            if (distanceMeters < 0f || distanceMeters > maxRangeMeters)
                return false;

            if (Math.Abs(viewAngleDeg) <= maxFovHalfAngleDeg)
                return true;

            // Very close footsteps / peripheral awareness within the same unobstructed space
            return closeProximityOverrideM > 0f && distanceMeters <= closeProximityOverrideM;
        }

        public static float ComputeResponseDelaySec(float baseDelaySec, float jitter01)
        {
            float b = SimMath.Sanitize(baseDelaySec);
            float j = SimMath.Clamp01(SimMath.Sanitize(jitter01));
            return SimMath.Clamp(b + (j - 0.5f) * 0.24f, 0.15f, 1.50f);
        }
    }

    public struct VoicePlayDecision
    {
        public bool Approved;
        public VoiceCategory EffectiveCategory;
        public bool CategoryTransmuted;
        public int VariantIndex;
        public int Priority;
        public int PreemptChannelIndex;
        public int AssignedChannelIndex;
        public float EstimatedDurationSec;
        public float VolumeMultiplier;   // Reduced for lung/wind/mouth injuries
        public float RangeMultiplier;
        public string RejectReason;
    }

    /// <summary>
    /// Pure simulation Voice & 3D Acoustic Director:
    /// - Enforces anatomical vocal-tract rules (Throat -> ThroatChoke, Mouth/Jaw -> MouthMuffledGroan, Lung -> breathless/no shouting)
    /// - Computes realistic 3D inverse-distance + air-absorption + wall-occlusion attenuation so a soldier at 40m
    ///   sounds genuinely distant and muffled (~2-3% gain, ~1750 Hz low-pass), NEVER point-blank or behind the listener!
    /// - Prevents spam & identical clip repetition via per-speaker cooldowns, global cooldowns, and LRU ring buffers.
    /// </summary>
    public sealed class VoiceDirectorModel
    {
        public const int MaxChannels = 8;

        private struct ActiveChannel
        {
            public int SpeakerId;
            public VoiceCategory Category;
            public int Priority;
            public float Distance;
            public float EndsAt;
        }

        private sealed class SpeakerMemory
        {
            public float NextAllowedAt;
            public float LastPlayedAt;
            public VoiceCategory LastCategory;
            public int LastVariant = -1;
            public readonly Dictionary<VoiceCategory, float> CategoryCooldowns = new Dictionary<VoiceCategory, float>();
        }

        private readonly ActiveChannel[] channels = new ActiveChannel[MaxChannels];
        private readonly Dictionary<int, SpeakerMemory> speakers = new Dictionary<int, SpeakerMemory>(128);
        private readonly Dictionary<VoiceCategory, float> globalCategoryNextAt = new Dictionary<VoiceCategory, float>();
        private readonly Dictionary<VoiceCategory, Queue<int>> recentVariants = new Dictionary<VoiceCategory, Queue<int>>();
        private readonly List<int> pruneKeysScratch = new List<int>(64);

        public int ApprovedCount { get; private set; }
        public int ThrottledCount { get; private set; }

        public void Reset()
        {
            Array.Clear(channels, 0, channels.Length);
            speakers.Clear();
            globalCategoryNextAt.Clear();
            recentVariants.Clear();
            ApprovedCount = 0;
            ThrottledCount = 0;
        }

        public static int GetPriority(VoiceCategory c)
        {
            switch (c)
            {
                case VoiceCategory.ThroatChoke: return 98;
                case VoiceCategory.BoneShatterScream: return 96;
                case VoiceCategory.GrenadeWarning: return 95;
                case VoiceCategory.MouthMuffledGroan: return 93;
                case VoiceCategory.CommanderNoSurrender: return 91;
                case VoiceCategory.WitnessExecutionRage: return 90;
                case VoiceCategory.PerfidyAmbush: return 88;
                case VoiceCategory.PowDemandSurrender:
                case VoiceCategory.PowDemandSurrenderSoft:
                case VoiceCategory.PowDemandSurrenderFirm:
                case VoiceCategory.PowDemandSurrenderHarsh:
                case VoiceCategory.PowCmdFollow:
                case VoiceCategory.PowCmdKneel:
                case VoiceCategory.PowCmdProne:
                case VoiceCategory.PowCmdDisarm:
                case VoiceCategory.PowCmdRear:
                case VoiceCategory.PowCmdRelease:
                    return 88;
                case VoiceCategory.ThreatMortar: return 92;
                case VoiceCategory.ThreatDrone: return 89;
                case VoiceCategory.ThreatSniper: return 86;
                case VoiceCategory.FlashbangOut: return 84;
                case VoiceCategory.AllyDownCall: return 81;
                case VoiceCategory.SquadOrderAck: return 77;
                case VoiceCategory.CoveringRetreat: return 75;
                case VoiceCategory.PowInterrogated:
                case VoiceCategory.PowBoundReaction:
                    return 76;
                case VoiceCategory.KillConfirm: return 70;
                case VoiceCategory.LowAmmo: return 68;
                case VoiceCategory.CqbRoomClear: return 67;
                case VoiceCategory.MedicThanks: return 64;
                case VoiceCategory.SpinalShock: return 87;
                case VoiceCategory.DefensiveCowerPlead: return 85;
                case VoiceCategory.PleadMercy: return 84;
                case VoiceCategory.CivilianPlead: return 82;
                case VoiceCategory.GrenadeThrow: return 78;
                case VoiceCategory.MedicHelpCall: return 74;
                case VoiceCategory.WeaponJammed: return 73;
                case VoiceCategory.LungWheezeCough: return 72;
                case VoiceCategory.MedicEvacDrag: return 71;
                case VoiceCategory.MedicTreating: return 70;
                case VoiceCategory.MagEmpty: return 69;
                case VoiceCategory.SquadContactCallout: return 68;
                case VoiceCategory.CommanderFlankAttack: return 67;
                case VoiceCategory.ReloadingCoverMe: return 66;
                case VoiceCategory.PainHit: return 65;
                case VoiceCategory.CivilianPanic: return 62;
                case VoiceCategory.WoundAgonyGroan: return 52;
                case VoiceCategory.SuppressionPinned: return 45;
                default: return 30;
            }
        }

        public static float GetNearReferenceDistance(VoiceCategory c)
        {
            switch (c)
            {
                case VoiceCategory.ThroatChoke:
                case VoiceCategory.MouthMuffledGroan:
                case VoiceCategory.LungWheezeCough:
                    return 0.90f; // Intimate physiological airway sounds: loud up close (<1.5m), fade rapidly by 18-24m!
                case VoiceCategory.WoundAgonyGroan:
                case VoiceCategory.DefensiveCowerPlead:
                case VoiceCategory.PleadMercy:
                    return 1.15f;
                case VoiceCategory.BoneShatterScream:
                case VoiceCategory.CommanderNoSurrender:
                case VoiceCategory.GrenadeWarning:
                case VoiceCategory.WitnessExecutionRage:
                    return 1.65f; // Full-lung battle shout/scream
                case VoiceCategory.PowDemandSurrender:
                case VoiceCategory.PowDemandSurrenderSoft:
                case VoiceCategory.PowDemandSurrenderFirm:
                case VoiceCategory.PowDemandSurrenderHarsh:
                case VoiceCategory.PowCmdFollow:
                case VoiceCategory.PowCmdKneel:
                case VoiceCategory.PowCmdProne:
                case VoiceCategory.PowCmdDisarm:
                case VoiceCategory.PowCmdRear:
                case VoiceCategory.PowCmdRelease:
                    return 1.55f;
                default:
                    return 1.35f; // Normal human combat shout
            }
        }

        public static float GetMaxDistance(VoiceCategory c)
        {
            switch (c)
            {
                case VoiceCategory.BoneShatterScream:
                case VoiceCategory.CommanderNoSurrender:
                case VoiceCategory.GrenadeWarning:
                case VoiceCategory.WitnessExecutionRage:
                case VoiceCategory.ThreatMortar:
                case VoiceCategory.ThreatSniper:
                case VoiceCategory.ThreatDrone:
                    return 58f;
                case VoiceCategory.CommanderFlankAttack:
                case VoiceCategory.SquadContactCallout:
                case VoiceCategory.GrenadeThrow:
                case VoiceCategory.FlashbangOut:
                case VoiceCategory.PerfidyAmbush:
                case VoiceCategory.MedicHelpCall:
                case VoiceCategory.AllyDownCall:
                case VoiceCategory.CivilianPanic:
                case VoiceCategory.ReloadingCoverMe:
                case VoiceCategory.MagEmpty:
                case VoiceCategory.LowAmmo:
                case VoiceCategory.CoveringRetreat:
                case VoiceCategory.WeaponJammed:
                case VoiceCategory.MedicEvacDrag:
                case VoiceCategory.SquadOrderAck:
                case VoiceCategory.KillConfirm:
                case VoiceCategory.CqbRoomClear:
                    return 46f;
                case VoiceCategory.MedicTreating:
                case VoiceCategory.MedicThanks:
                case VoiceCategory.PowInterrogated:
                case VoiceCategory.PowBoundReaction:
                    return 34f;
                case VoiceCategory.ThroatChoke:
                case VoiceCategory.MouthMuffledGroan:
                case VoiceCategory.LungWheezeCough:
                    return 22f; // Never audible from 40m away!
                case VoiceCategory.WoundAgonyGroan:
                case VoiceCategory.DefensiveCowerPlead:
                    return 30f;
                case VoiceCategory.PowDemandSurrender:
                case VoiceCategory.PowDemandSurrenderSoft:
                case VoiceCategory.PowDemandSurrenderFirm:
                case VoiceCategory.PowDemandSurrenderHarsh:
                case VoiceCategory.PowCmdFollow:
                case VoiceCategory.PowCmdKneel:
                case VoiceCategory.PowCmdProne:
                case VoiceCategory.PowCmdDisarm:
                case VoiceCategory.PowCmdRear:
                case VoiceCategory.PowCmdRelease:
                    return 55f;
                default:
                    return 38f;
            }
        }

        public static float GetEffectiveMaxDistance(VoiceCategory category, float rangeMult)
        {
            if (float.IsNaN(rangeMult) || float.IsInfinity(rangeMult)) rangeMult = 1f;
            float nearR = GetNearReferenceDistance(category);
            return SimMath.Max(nearR + 4f, GetMaxDistance(category) * SimMath.Clamp(rangeMult, 0.35f, 1.25f));
        }

        /// <summary>
        /// Computes physically realistic 3D voice attenuation, air HF absorption, wall occlusion, and speed-of-sound delay.
        /// Guarantees that a voice at 40m is faint (~2-4% amplitude) and warm/muffled (~1700 Hz), NEVER sounding point-blank!
        /// </summary>
        public static VoiceAcoustics3D Compute3dVoiceAcoustics(
            VoiceCategory category,
            float distanceMeters,
            bool wallOccluded,
            float volumeMult = 1f,
            float rangeMult = 1f)
        {
            if (float.IsNaN(volumeMult) || float.IsInfinity(volumeMult)) volumeMult = 1f;
            if (float.IsNaN(rangeMult) || float.IsInfinity(rangeMult)) rangeMult = 1f;

            float nearR = GetNearReferenceDistance(category);
            float maxR = GetEffectiveMaxDistance(category, rangeMult);

            if (float.IsNaN(distanceMeters) || float.IsInfinity(distanceMeters))
            {
                return new VoiceAcoustics3D
                {
                    DirectGain = 0f,
                    LowPassCutoffHz = 700f,
                    PropagationDelaySec = 0.25f,
                    NearReferenceMeters = nearR,
                    MaxAudibleMeters = maxR
                };
            }

            float d = SimMath.Max(0f, distanceMeters);

            if (d >= maxR)
            {
                return new VoiceAcoustics3D
                {
                    DirectGain = 0f,
                    LowPassCutoffHz = 700f,
                    PropagationDelaySec = SimMath.Clamp(d / 343f, 0f, 0.25f),
                    NearReferenceMeters = nearR,
                    MaxAudibleMeters = maxR
                };
            }

            // Inverse-distance spreading (1/r^1.18 over ground) + excess atmospheric attenuation + smooth zero-fade near maxR
            float effD = SimMath.Max(d, nearR);
            float spreadAtten = (float)Math.Pow(nearR / effD, 1.18);
            float airExcess = (float)Math.Pow(10.0, -3.5 * Math.Max(0.0, effD - nearR) / 2000.0);
            float edgeFade = SimMath.Clamp01((maxR - d) / (maxR * 0.24f));
            float gain = spreadAtten * airExcess * edgeFade * SimMath.Clamp(volumeMult, 0.1f, 1.2f);

            // High-frequency air absorption + obstacle/wall occlusion
            float airCutoff = SimMath.Clamp(19000f * (float)Math.Pow(1.0 / (1.0 + d / 7.5), 0.92), 1150f, 19000f);
            if (wallOccluded && d > 1.8f)
            {
                gain *= 0.36f;
                airCutoff = SimMath.Min(airCutoff, 920f);
            }

            return new VoiceAcoustics3D
            {
                DirectGain = SimMath.Clamp01(gain),
                LowPassCutoffHz = airCutoff,
                PropagationDelaySec = SimMath.Clamp(d / 343f, 0f, 0.25f),
                NearReferenceMeters = nearR,
                MaxAudibleMeters = maxR
            };
        }

        public static float GetGlobalCooldown(VoiceCategory c)
        {
            switch (c)
            {
                case VoiceCategory.CommanderNoSurrender: return 9.5f;
                case VoiceCategory.CommanderFlankAttack: return 8.5f;
                case VoiceCategory.SquadContactCallout: return 4.2f;
                case VoiceCategory.WitnessExecutionRage: return 7.0f;
                case VoiceCategory.SuppressionPinned: return 5.5f;
                case VoiceCategory.MedicHelpCall: return 4.2f;
                case VoiceCategory.PleadMercy: return 3.6f;
                case VoiceCategory.DefensiveCowerPlead: return 2.8f;
                case VoiceCategory.SpinalShock: return 3.8f;
                case VoiceCategory.BoneShatterScream: return 1.4f;
                case VoiceCategory.MouthMuffledGroan: return 1.8f;
                case VoiceCategory.CivilianPanic: return 3.0f;
                case VoiceCategory.CivilianPlead: return 3.5f;
                case VoiceCategory.GrenadeThrow: return 2.4f;
                case VoiceCategory.GrenadeWarning: return 2.4f;
                case VoiceCategory.WoundAgonyGroan: return 2.8f;
                case VoiceCategory.LungWheezeCough: return 2.2f;
                case VoiceCategory.ThroatChoke: return 1.5f;
                case VoiceCategory.PainHit: return 1.15f;
                case VoiceCategory.PerfidyAmbush: return 2.5f;
                case VoiceCategory.ReloadingCoverMe: return 3.6f;
                case VoiceCategory.MagEmpty: return 3.4f;
                case VoiceCategory.WeaponJammed: return 3.2f;
                case VoiceCategory.MedicEvacDrag: return 4.0f;
                case VoiceCategory.MedicTreating: return 4.2f;
                case VoiceCategory.KillConfirm: return 3.2f;
                case VoiceCategory.AllyDownCall: return 4.8f;
                case VoiceCategory.CqbRoomClear: return 5.5f;
                case VoiceCategory.SquadOrderAck: return 0.9f;
                case VoiceCategory.FlashbangOut: return 1.8f;
                case VoiceCategory.ThreatSniper: return 5.0f;
                case VoiceCategory.ThreatDrone: return 4.5f;
                case VoiceCategory.ThreatMortar: return 5.5f;
                case VoiceCategory.LowAmmo: return 4.5f;
                case VoiceCategory.CoveringRetreat: return 4.2f;
                case VoiceCategory.MedicThanks: return 3.0f;
                case VoiceCategory.PowInterrogated: return 1.2f;
                case VoiceCategory.PowBoundReaction: return 1.2f;
                case VoiceCategory.PowDemandSurrender:
                case VoiceCategory.PowDemandSurrenderSoft:
                case VoiceCategory.PowDemandSurrenderFirm:
                case VoiceCategory.PowDemandSurrenderHarsh:
                case VoiceCategory.PowCmdFollow:
                case VoiceCategory.PowCmdKneel:
                case VoiceCategory.PowCmdProne:
                case VoiceCategory.PowCmdDisarm:
                case VoiceCategory.PowCmdRear:
                case VoiceCategory.PowCmdRelease:
                    return 0.35f;
                default: return 3.0f;
            }
        }

        public static float GetSpeakerCooldown(VoiceCategory c)
        {
            switch (c)
            {
                case VoiceCategory.ThroatChoke: return 3.4f;
                case VoiceCategory.MouthMuffledGroan: return 3.6f;
                case VoiceCategory.LungWheezeCough: return 4.2f;
                case VoiceCategory.BoneShatterScream: return 4.5f;
                case VoiceCategory.PainHit: return 2.2f;
                case VoiceCategory.WoundAgonyGroan: return 5.8f;
                case VoiceCategory.DefensiveCowerPlead: return 5.2f;
                case VoiceCategory.MedicHelpCall: return 8.5f;
                case VoiceCategory.SpinalShock: return 8.0f;
                case VoiceCategory.PleadMercy: return 6.0f;
                case VoiceCategory.SquadContactCallout: return 8.0f;
                case VoiceCategory.CommanderNoSurrender: return 14.0f;
                case VoiceCategory.CommanderFlankAttack: return 12.0f;
                case VoiceCategory.SuppressionPinned: return 11.5f;
                case VoiceCategory.GrenadeThrow: return 4.8f;
                case VoiceCategory.GrenadeWarning: return 4.8f;
                case VoiceCategory.WitnessExecutionRage: return 14.0f;
                case VoiceCategory.CivilianPanic: return 6.0f;
                case VoiceCategory.CivilianPlead: return 6.5f;
                case VoiceCategory.ReloadingCoverMe: return 7.5f;
                case VoiceCategory.MagEmpty: return 7.0f;
                case VoiceCategory.WeaponJammed: return 6.5f;
                case VoiceCategory.MedicEvacDrag: return 8.0f;
                case VoiceCategory.MedicTreating: return 8.0f;
                case VoiceCategory.KillConfirm: return 6.5f;
                case VoiceCategory.AllyDownCall: return 8.0f;
                case VoiceCategory.CqbRoomClear: return 9.0f;
                case VoiceCategory.SquadOrderAck: return 1.8f;
                case VoiceCategory.FlashbangOut: return 3.2f;
                case VoiceCategory.ThreatSniper: return 8.5f;
                case VoiceCategory.ThreatDrone: return 7.5f;
                case VoiceCategory.ThreatMortar: return 8.0f;
                case VoiceCategory.LowAmmo: return 9.0f;
                case VoiceCategory.CoveringRetreat: return 7.5f;
                case VoiceCategory.MedicThanks: return 6.0f;
                case VoiceCategory.PowInterrogated: return 3.5f;
                case VoiceCategory.PowBoundReaction: return 3.5f;
                case VoiceCategory.PowDemandSurrender:
                case VoiceCategory.PowDemandSurrenderSoft:
                case VoiceCategory.PowDemandSurrenderFirm:
                case VoiceCategory.PowDemandSurrenderHarsh:
                case VoiceCategory.PowCmdFollow:
                case VoiceCategory.PowCmdKneel:
                case VoiceCategory.PowCmdProne:
                case VoiceCategory.PowCmdDisarm:
                case VoiceCategory.PowCmdRear:
                case VoiceCategory.PowCmdRelease:
                    return 0.35f;
                default: return 5.0f;
            }
        }

        public static float GetEstimatedDuration(VoiceCategory c)
        {
            switch (c)
            {
                case VoiceCategory.PainHit: return 1.1f;
                case VoiceCategory.BoneShatterScream: return 1.9f;
                case VoiceCategory.MouthMuffledGroan: return 1.8f;
                case VoiceCategory.DefensiveCowerPlead: return 1.6f;
                case VoiceCategory.SquadContactCallout: return 1.7f;
                case VoiceCategory.GrenadeThrow:
                case VoiceCategory.GrenadeWarning: return 1.5f;
                case VoiceCategory.ReloadingCoverMe:
                case VoiceCategory.MagEmpty:
                case VoiceCategory.WeaponJammed:
                    return 1.3f;
                case VoiceCategory.MedicEvacDrag:
                case VoiceCategory.MedicTreating:
                    return 1.5f;
                case VoiceCategory.ThroatChoke:
                case VoiceCategory.LungWheezeCough: return 2.2f;
                case VoiceCategory.WoundAgonyGroan: return 2.1f;
                case VoiceCategory.PowDemandSurrender:
                case VoiceCategory.PowDemandSurrenderSoft:
                case VoiceCategory.PowDemandSurrenderFirm:
                case VoiceCategory.PowDemandSurrenderHarsh:
                case VoiceCategory.PowCmdFollow:
                case VoiceCategory.PowCmdKneel:
                case VoiceCategory.PowCmdProne:
                case VoiceCategory.PowCmdDisarm:
                case VoiceCategory.PowCmdRear:
                case VoiceCategory.PowCmdRelease:
                    return 1.5f;
                case VoiceCategory.SquadOrderAck:
                case VoiceCategory.FlashbangOut:
                case VoiceCategory.KillConfirm:
                case VoiceCategory.MedicThanks:
                    return 1.2f;
                default: return 2.0f;
            }
        }

        public static bool IsPlayerCommandCategory(VoiceCategory c)
        {
            return (c >= VoiceCategory.PowDemandSurrender && c <= VoiceCategory.PowCmdRelease)
                || (c >= VoiceCategory.PowDemandSurrenderSoft && c <= VoiceCategory.PowDemandSurrenderHarsh);
        }

        public static VoiceCategory ResolveSurrenderDemandCategory(int escalationLevel)
        {
            if (escalationLevel >= 3) return VoiceCategory.PowDemandSurrenderHarsh;
            if (escalationLevel == 2) return VoiceCategory.PowDemandSurrenderFirm;
            return VoiceCategory.PowDemandSurrenderSoft;
        }

        public static bool IsFriendlyRadioEligible(VoiceCategory c)
        {
            switch (c)
            {
                case VoiceCategory.SquadContactCallout:
                case VoiceCategory.CommanderNoSurrender:
                case VoiceCategory.CommanderFlankAttack:
                case VoiceCategory.SuppressionPinned:
                case VoiceCategory.GrenadeThrow:
                case VoiceCategory.GrenadeWarning:
                case VoiceCategory.MedicHelpCall:
                case VoiceCategory.ReloadingCoverMe:
                case VoiceCategory.MagEmpty:
                case VoiceCategory.WeaponJammed:
                case VoiceCategory.MedicEvacDrag:
                case VoiceCategory.MedicTreating:
                case VoiceCategory.KillConfirm:
                case VoiceCategory.AllyDownCall:
                case VoiceCategory.CqbRoomClear:
                case VoiceCategory.SquadOrderAck:
                case VoiceCategory.FlashbangOut:
                case VoiceCategory.ThreatSniper:
                case VoiceCategory.ThreatDrone:
                case VoiceCategory.ThreatMortar:
                case VoiceCategory.LowAmmo:
                case VoiceCategory.CoveringRetreat:
                case VoiceCategory.MedicThanks:
                    return true;
                default:
                    return false;
            }
        }

        public static bool IsCombatActionCalloutCategory(VoiceCategory c)
        {
            return (c >= VoiceCategory.ReloadingCoverMe && c <= VoiceCategory.MedicTreating)
                || (c >= VoiceCategory.KillConfirm && c <= VoiceCategory.PowBoundReaction);
        }

        public static bool IsPowEscortVoiceCategory(VoiceCategory c)
        {
            return (c >= VoiceCategory.PowDemandSurrender && c <= VoiceCategory.PowCmdRelease)
                || (c >= VoiceCategory.PowDemandSurrenderSoft && c <= VoiceCategory.PowDemandSurrenderHarsh)
                || c == VoiceCategory.PowInterrogated || c == VoiceCategory.PowBoundReaction
                || c == VoiceCategory.PerfidyAmbush || c == VoiceCategory.PleadMercy;
        }

        public static int GetContextualPriority(VoiceCategory c, bool underSuppression, bool escortingPrisoner)
        {
            int p = GetPriority(c);
            if (underSuppression)
            {
                switch (c)
                {
                    case VoiceCategory.SuppressionPinned: p += 17; break;
                    case VoiceCategory.CoveringRetreat: p += 8; break;
                    case VoiceCategory.ReloadingCoverMe:
                    case VoiceCategory.MagEmpty:
                    case VoiceCategory.WeaponJammed:
                    case VoiceCategory.MedicHelpCall: p += 6; break;
                    case VoiceCategory.SquadContactCallout:
                    case VoiceCategory.LowAmmo: p += 4; break;
                    case VoiceCategory.GrenadeWarning:
                    case VoiceCategory.ThreatMortar:
                    case VoiceCategory.ThreatDrone:
                    case VoiceCategory.ThreatSniper: p += 3; break;
                    case VoiceCategory.WoundAgonyGroan:
                    case VoiceCategory.PainHit:
                    case VoiceCategory.KillConfirm:
                    case VoiceCategory.MedicThanks: p -= 8; break;
                }
            }
            if (escortingPrisoner)
            {
                if (IsPowEscortVoiceCategory(c)) p += (c == VoiceCategory.PerfidyAmbush || c == VoiceCategory.PowBoundReaction) ? 8 : 6;
                else if (c == VoiceCategory.WoundAgonyGroan || c == VoiceCategory.KillConfirm || c == VoiceCategory.CqbRoomClear) p -= 6;
            }
            return SimMath.Clamp(p, 10, 99);
        }

        public static float GetContextualGlobalCooldown(VoiceCategory c, bool underSuppression, bool escortingPrisoner)
        {
            float baseCd = GetGlobalCooldown(c);
            if (float.IsNaN(baseCd) || float.IsInfinity(baseCd) || baseCd < 0f) baseCd = 3.0f;
            if (underSuppression)
            {
                if (c == VoiceCategory.SuppressionPinned) return baseCd * 1.45f;
                if (c == VoiceCategory.WoundAgonyGroan || c == VoiceCategory.PainHit || c == VoiceCategory.KillConfirm || c == VoiceCategory.MedicThanks) return baseCd * 1.35f;
                if (c == VoiceCategory.GrenadeWarning || c == VoiceCategory.ThreatMortar || c == VoiceCategory.CoveringRetreat) return SimMath.Max(0.8f, baseCd * 0.85f);
            }
            if (escortingPrisoner)
            {
                if (c == VoiceCategory.PowInterrogated || c == VoiceCategory.PowBoundReaction) return SimMath.Max(1.0f, baseCd);
                if (c == VoiceCategory.PleadMercy) return baseCd * 1.40f;
            }
            return baseCd;
        }

        public static bool ShouldPreemptForTacticalRadio(VoiceCategory incoming, int incomingContextualPriority, float incomingDist, VoiceCategory active, int activeContextualPriority, float activeDist)
        {
            if (float.IsNaN(incomingDist) || float.IsInfinity(incomingDist) || incomingDist < 0f) return false;
            if (float.IsNaN(activeDist) || float.IsInfinity(activeDist) || activeDist < 0f) activeDist = 0f;
            if (!IsFriendlyRadioEligible(incoming) && !IsPowEscortVoiceCategory(incoming)) return false;
            float reqScore = incomingContextualPriority * 1.5f - incomingDist * 0.65f;
            float actScore = activeContextualPriority * 1.5f - activeDist * 0.65f;
            float margin = IsFriendlyRadioEligible(active) ? 14f : 8f;
            return reqScore > actScore + margin;
        }

        /// <summary>
        /// Computes an individual recognizable voice pitch/speed factor per speakerId (±7% spread + subtle archetype &amp; team timbre)
        /// so 12 base clips sound like 30+ distinct soldiers without extra RAM!
        /// </summary>
        public static float ComputeSpeakerVoicePitch(
            int speakerId,
            SpeakerGenderAge kind,
            BotArchetype archetype,
            VoiceTeamRelation relation)
        {
            uint h = (uint)(speakerId * 2654435761u);
            h ^= h >> 15;
            float u = (h & 0xFFFFu) / 65535f;

            float basePitch;
            if (kind == SpeakerGenderAge.Child) basePitch = SimMath.Lerp(0.95f, 1.07f, u);
            else if (kind == SpeakerGenderAge.Elderly) basePitch = SimMath.Lerp(0.91f, 1.01f, u);
            else basePitch = SimMath.Lerp(0.93f, 1.07f, u); // full ±7% natural pitch & cadence spread!

            // Archetype cadence nuance
            float archMod = 1.0f;
            if (kind == SpeakerGenderAge.AdultMale)
            {
                switch (archetype)
                {
                    case BotArchetype.Rookie: archMod = 1.025f; break;
                    case BotArchetype.Coward: archMod = 1.035f; break;
                    case BotArchetype.Stoic: archMod = 0.965f; break;
                    case BotArchetype.Fanatic: archMod = 1.015f; break;
                }
            }

            float teamMod = relation == VoiceTeamRelation.Friendly ? 1.02f
                : (relation == VoiceTeamRelation.Enemy ? 0.93f : 1.0f);

            return SimMath.Clamp(basePitch * archMod * teamMod, 0.83f, 1.15f);
        }

        /// <summary>
        /// Builds prioritized WAV bank lookup keys from most specific to generic fallback:
        /// e.g. PainHit_bravo_rookie_heavy -> PainHit_rookie_heavy -> PainHit_heavy -> PainHit_bravo -> PainHit.
        /// Drop-in WAV files with _alpha/_bravo, _rookie/_stoic/_fanatic/_coward, _graze/_heavy, or _L1/_L2/_L3
        /// are automatically selected without code changes!
        /// </summary>
        public static void BuildVariantLookupChain(
            VoiceCategory category,
            SpeakerGenderAge kind,
            BotArchetype archetype,
            int teamId,
            WoundSeverityTier woundTier,
            List<string> outKeys)
        {
            if (outKeys == null) return;
            outKeys.Clear();

            if (category == VoiceCategory.CivilianPanic || category == VoiceCategory.CivilianPlead)
            {
                string suffix = kind == SpeakerGenderAge.AdultFemale ? "_f"
                    : (kind == SpeakerGenderAge.Child ? "_c"
                    : (kind == SpeakerGenderAge.Elderly ? "_e" : "_m"));
                outKeys.Add(category.ToString() + suffix);
                outKeys.Add(category.ToString() + "_m");
                return;
            }

            // 3-tier Y surrender escalation maps cleanly to dedicated banks first, falling back to PowDemandSurrender!
            if (category == VoiceCategory.PowDemandSurrenderSoft
                || category == VoiceCategory.PowDemandSurrenderFirm
                || category == VoiceCategory.PowDemandSurrenderHarsh)
            {
                string lvl = category == VoiceCategory.PowDemandSurrenderHarsh ? "_L3"
                    : (category == VoiceCategory.PowDemandSurrenderFirm ? "_L2" : "_L1");
                outKeys.Add(category.ToString());
                outKeys.Add("PowDemandSurrender" + lvl);
                outKeys.Add("PowDemandSurrender");
                return;
            }

            string baseKey = category.ToString();
            string teamTag = teamId == 0 ? "_alpha" : (teamId == 1 ? "_bravo" : "");
            string archTag = "";
            switch (archetype)
            {
                case BotArchetype.Rookie: archTag = "_rookie"; break;
                case BotArchetype.Stoic: archTag = "_stoic"; break;
                case BotArchetype.Fanatic:
                case BotArchetype.Vengeful: archTag = "_fanatic"; break;
                case BotArchetype.Coward: archTag = "_coward"; break;
            }
            string woundTag = (category == VoiceCategory.PainHit && woundTier != WoundSeverityTier.Normal)
                ? (woundTier == WoundSeverityTier.Heavy ? "_heavy" : "_graze")
                : "";

            if (teamTag.Length > 0 && archTag.Length > 0 && woundTag.Length > 0)
                outKeys.Add(baseKey + teamTag + archTag + woundTag);
            if (archTag.Length > 0 && woundTag.Length > 0)
                outKeys.Add(baseKey + archTag + woundTag);
            if (teamTag.Length > 0 && woundTag.Length > 0)
                outKeys.Add(baseKey + teamTag + woundTag);
            if (woundTag.Length > 0)
                outKeys.Add(baseKey + woundTag);
            if (teamTag.Length > 0 && archTag.Length > 0)
                outKeys.Add(baseKey + teamTag + archTag);
            if (archTag.Length > 0)
                outKeys.Add(baseKey + archTag);
            if (teamTag.Length > 0)
                outKeys.Add(baseKey + teamTag);
            outKeys.Add(baseKey);
        }

        /// <summary>
        /// Computes Friend-vs-Foe acoustic & radio comms profile so players can immediately distinguish
        /// allied callouts (crisp tactical radio PTT squelch + narrowband filter + clearer range floor + slightly brighter timbre)
        /// from enemy shouts (strictly raw 3D acoustics + wall occlusion + deeper natural timbre).
        /// </summary>
        public static VoiceTeamAcousticProfile ComputeTeamAcousticProfile(
            VoiceCategory category,
            VoiceTeamRelation relation,
            float distanceMeters,
            bool isPlayerSelfVoice)
        {
            float d = SimMath.Max(0f, SimMath.Sanitize(distanceMeters));
            if (isPlayerSelfVoice)
            {
                return new VoiceTeamAcousticProfile
                {
                    UseRadioComms = false,
                    PlayRadioSquelch = false,
                    RadioLowPassHz = 0f,
                    RadioMinGain = 0f,
                    SpatialBlend = 1.0f,
                    TeamPitchMultiplier = 1.0f
                };
            }

            if (relation == VoiceTeamRelation.Friendly)
            {
                bool radioEligible = IsFriendlyRadioEligible(category);
                bool onRadio = radioEligible && d >= 5.5f && d <= 85f;
                bool playSquelch = radioEligible && d >= 3.5f && d <= 85f;
                float radioFloor = onRadio
                    ? SimMath.Lerp(0.32f, 0.16f, SimMath.Clamp01((d - 5.5f) / 70f))
                    : 0f;
                return new VoiceTeamAcousticProfile
                {
                    UseRadioComms = onRadio,
                    PlayRadioSquelch = playSquelch,
                    RadioLowPassHz = onRadio ? 2950f : 0f,
                    RadioMinGain = radioFloor,
                    SpatialBlend = onRadio ? 0.36f : 1.0f,
                    TeamPitchMultiplier = 1.03f
                };
            }

            if (relation == VoiceTeamRelation.Enemy)
            {
                return new VoiceTeamAcousticProfile
                {
                    UseRadioComms = false,
                    PlayRadioSquelch = false,
                    RadioLowPassHz = 0f,
                    RadioMinGain = 0f,
                    SpatialBlend = 1.0f,
                    TeamPitchMultiplier = 0.92f
                };
            }

            return new VoiceTeamAcousticProfile
            {
                UseRadioComms = false,
                PlayRadioSquelch = false,
                RadioLowPassHz = 0f,
                RadioMinGain = 0f,
                SpatialBlend = 1.0f,
                TeamPitchMultiplier = 1.0f
            };
        }

        /// <summary>
        /// Returns true if an actively playing vocalization MUST be cut off mid-sentence
        /// because the speaker died, lost consciousness, or sustained vocal-tract/lung trauma
        /// incompatible with the active vocalization category.
        /// </summary>
        public static bool ShouldInterruptForPhysiology(
            VoiceCategory activeCategory,
            bool isDead,
            bool isUnconscious,
            bool throatDamaged,
            bool mouthDamaged,
            bool lungDamaged,
            bool windKnockedOut)
        {
            if (isDead || isUnconscious) return true;
            if (throatDamaged)
                return activeCategory != VoiceCategory.ThroatChoke;
            if (mouthDamaged)
                return activeCategory != VoiceCategory.MouthMuffledGroan
                    && activeCategory != VoiceCategory.ThroatChoke
                    && activeCategory != VoiceCategory.LungWheezeCough;
            if (lungDamaged || windKnockedOut)
                return IsLoudShoutOrScreamCategory(activeCategory);
            return false;
        }

        public static bool IsArticulateSpeechCategory(VoiceCategory c)
        {
            return c != VoiceCategory.ThroatChoke
                && c != VoiceCategory.MouthMuffledGroan
                && c != VoiceCategory.LungWheezeCough
                && c != VoiceCategory.WoundAgonyGroan
                && c != VoiceCategory.BoneShatterScream;
        }

        public static bool IsLoudShoutOrScreamCategory(VoiceCategory c)
        {
            return c == VoiceCategory.CommanderNoSurrender
                || c == VoiceCategory.CommanderFlankAttack
                || c == VoiceCategory.SquadContactCallout
                || c == VoiceCategory.WitnessExecutionRage
                || c == VoiceCategory.GrenadeThrow
                || c == VoiceCategory.GrenadeWarning
                || c == VoiceCategory.BoneShatterScream
                || c == VoiceCategory.PerfidyAmbush;
        }

        private static bool IsDistressOrPainCategory(VoiceCategory c)
        {
            return c == VoiceCategory.PainHit
                || c == VoiceCategory.BoneShatterScream
                || c == VoiceCategory.WoundAgonyGroan
                || c == VoiceCategory.SpinalShock
                || c == VoiceCategory.MedicHelpCall
                || c == VoiceCategory.PleadMercy
                || c == VoiceCategory.DefensiveCowerPlead
                || c == VoiceCategory.CivilianPanic
                || c == VoiceCategory.CivilianPlead;
        }

        /// <summary>
        /// Enforces realistic anatomical vocal-tract impairment:
        /// - Throat wound -> blocks tactical speech; pain/pleas become ThroatChoke!
        /// - Mouth/Jaw wound -> blocks all clear words; pain/pleas become MouthMuffledGroan!
        /// - Lung wound / Wind knocked out -> blocks loud tactical shouts; screams become breathless LungWheezeCough!
        /// </summary>
        public static bool ResolvePhysiology(
            in VoiceRequest req,
            out VoiceCategory effectiveCat,
            out float volMult,
            out float rangeMult,
            out string blockReason)
        {
            effectiveCat = req.Category;
            volMult = 1.0f;
            rangeMult = 1.0f;
            blockReason = "";

            // 1. Trachea / Carotid / Larynx destroyed
            if (req.ThroatDamaged)
            {
                if (req.Category == VoiceCategory.ThroatChoke)
                {
                    volMult = 0.85f;
                    if (req.LungDamaged || req.WindKnockedOut)
                    {
                        volMult *= 0.65f;
                        rangeMult *= 0.72f;
                    }
                    return true;
                }
                if (IsDistressOrPainCategory(req.Category))
                {
                    effectiveCat = VoiceCategory.ThroatChoke;
                    volMult = 0.85f;
                    rangeMult = 0.65f;
                    if (req.LungDamaged || req.WindKnockedOut)
                    {
                        volMult *= 0.65f;
                        rangeMult *= 0.72f;
                    }
                    return true;
                }
                blockReason = "throat_damaged_cannot_speak";
                return false;
            }

            // 2. Mouth / Mandible / Jaw shattered -> CANNOT form words!
            if (req.MouthDamaged)
            {
                if (req.Category == VoiceCategory.MouthMuffledGroan || req.Category == VoiceCategory.LungWheezeCough)
                {
                    volMult = 0.78f;
                    rangeMult = 0.70f;
                    if (req.LungDamaged || req.WindKnockedOut)
                    {
                        volMult *= 0.62f;
                        rangeMult *= 0.68f;
                    }
                    return true;
                }
                if (IsDistressOrPainCategory(req.Category))
                {
                    effectiveCat = VoiceCategory.MouthMuffledGroan;
                    volMult = 0.78f;
                    rangeMult = 0.68f;
                    if (req.LungDamaged || req.WindKnockedOut)
                    {
                        volMult *= 0.62f;
                        rangeMult *= 0.68f;
                    }
                    return true;
                }
                blockReason = "mouth_damaged_cannot_articulate";
                return false;
            }

            // 3. Punctured Lung (Pneumothorax) or Wind Knocked Out (Ribs/Diaphragm)
            if (req.LungDamaged || req.WindKnockedOut)
            {
                volMult = req.LungDamaged ? 0.48f : 0.52f;
                rangeMult = req.LungDamaged ? 0.46f : 0.50f;

                if (req.Category == VoiceCategory.LungWheezeCough)
                {
                    volMult = 0.78f;
                    return true;
                }

                if (IsLoudShoutOrScreamCategory(req.Category))
                {
                    // Trying to scream with a collapsed lung triggers a bloody wheezing cough instead of a full-lung scream!
                    if (req.Category == VoiceCategory.BoneShatterScream)
                    {
                        effectiveCat = VoiceCategory.LungWheezeCough;
                        return true;
                    }
                    blockReason = "lung_damaged_cannot_shout_loudly";
                    return false;
                }
            }

            return true;
        }

        public void InterruptSpeaker(int speakerId)
        {
            for (int i = 0; i < MaxChannels; i++)
            {
                if (channels[i].SpeakerId == speakerId)
                {
                    channels[i].SpeakerId = 0;
                    channels[i].EndsAt = 0f;
                }
            }
        }

        public void UpdateChannelEndTime(int channelIndex, int speakerId, float actualEndsAt)
        {
            actualEndsAt = SimMath.Sanitize(actualEndsAt);
            if (channelIndex < 0 || channelIndex >= MaxChannels) return;
            if (channels[channelIndex].SpeakerId == speakerId && !float.IsNaN(actualEndsAt) && !float.IsInfinity(actualEndsAt))
            {
                channels[channelIndex].EndsAt = actualEndsAt;
            }
        }

        public void ReleaseChannel(int channelIndex, int speakerId)
        {
            if (channelIndex < 0 || channelIndex >= MaxChannels) return;
            if (channels[channelIndex].SpeakerId == speakerId)
            {
                channels[channelIndex].SpeakerId = 0;
                channels[channelIndex].EndsAt = 0f;
            }
        }

        private void PruneExpiredSpeakers(float nowSec)
        {
            if (speakers.Count <= 256) return;
            pruneKeysScratch.Clear();
            foreach (var kv in speakers)
            {
                int id = kv.Key;
                SpeakerMemory m = kv.Value;
                if (nowSec < m.NextAllowedAt || nowSec - m.LastPlayedAt < 20f) continue;

                bool inActiveChannel = false;
                for (int i = 0; i < MaxChannels; i++)
                {
                    if (channels[i].SpeakerId == id && channels[i].EndsAt > nowSec)
                    {
                        inActiveChannel = true;
                        break;
                    }
                }
                if (!inActiveChannel) pruneKeysScratch.Add(id);
            }
            for (int i = 0; i < pruneKeysScratch.Count; i++)
            {
                speakers.Remove(pruneKeysScratch[i]);
            }
        }

        public VoicePlayDecision TryRequest(in VoiceRequest req)
        {
            if (req.VariantCount <= 0)
                return Reject("no_variants");

            if (float.IsNaN(req.NowSec) || float.IsInfinity(req.NowSec))
                return Reject("invalid_time");

            if (float.IsNaN(req.DistanceToListener) || float.IsInfinity(req.DistanceToListener))
                return Reject("invalid_distance");

            float dist = SimMath.Max(0f, req.DistanceToListener);

            if (req.IsDead || req.IsUnconscious)
                return Reject("dead_or_unconscious");

            if (!ResolvePhysiology(in req, out VoiceCategory effCat, out float volMult, out float rangeMult, out string blockReason))
                return Reject(blockReason);

            bool transmuted = effCat != req.Category;

            float maxDist = GetEffectiveMaxDistance(effCat, rangeMult);
            if (req.TeamRelation == VoiceTeamRelation.Friendly && IsFriendlyRadioEligible(effCat))
            {
                maxDist = SimMath.Max(maxDist, 82f);
            }
            if (dist > maxDist)
                return Reject("too_far");

            if (!req.BypassGlobalCooldown && globalCategoryNextAt.TryGetValue(effCat, out float globNext) && req.NowSec < globNext)
                return Reject("global_category_cooldown");

            PruneExpiredSpeakers(req.NowSec);

            if (!speakers.TryGetValue(req.SpeakerId, out SpeakerMemory mem))
            {
                mem = new SpeakerMemory();
                speakers[req.SpeakerId] = mem;
            }

            int priority = GetPriority(effCat);
            bool emergencyOverride = priority >= 85;
            bool isPlayerCmd = IsPlayerCommandCategory(effCat);

            if (req.NowSec < mem.NextAllowedAt && !emergencyOverride)
                return Reject("speaker_general_cooldown");

            if (mem.CategoryCooldowns.TryGetValue(effCat, out float spCatNext) && req.NowSec < spCatNext)
                return Reject("speaker_category_cooldown");

            int existingOwnSlot = -1;
            for (int i = 0; i < MaxChannels; i++)
            {
                if (channels[i].SpeakerId == req.SpeakerId && channels[i].EndsAt > req.NowSec)
                {
                    bool activeInvalidated = ShouldInterruptForPhysiology(
                        channels[i].Category, false, false,
                        req.ThroatDamaged, req.MouthDamaged, req.LungDamaged, req.WindKnockedOut);
                    bool allowSwitchPlayerCmd = isPlayerCmd
                        && IsPlayerCommandCategory(channels[i].Category)
                        && channels[i].Category != effCat;
                    if (!activeInvalidated && !allowSwitchPlayerCmd && (!emergencyOverride || channels[i].Priority >= priority))
                        return Reject("speaker_already_talking");
                    existingOwnSlot = i;
                    break;
                }
            }

            int slot = existingOwnSlot;
            int preemptSlot = -1;
            if (slot < 0)
            {
                for (int i = 0; i < MaxChannels; i++)
                {
                    if (channels[i].EndsAt <= req.NowSec || channels[i].SpeakerId == 0)
                    {
                        slot = i;
                        break;
                    }
                }
            }
            if (slot < 0)
            {
                int worstIdx = -1;
                float worstScore = float.MaxValue;
                float reqScore = priority * 1.5f - dist * 0.8f;
                for (int i = 0; i < MaxChannels; i++)
                {
                    float chScore = channels[i].Priority * 1.5f - channels[i].Distance * 0.8f;
                    if (chScore < worstScore)
                    {
                        worstScore = chScore;
                        worstIdx = i;
                    }
                }
                if (worstIdx >= 0 && reqScore > worstScore + 10f)
                {
                    slot = worstIdx;
                    preemptSlot = worstIdx;
                }
                else
                {
                    return Reject("channels_full");
                }
            }

            int variant = PickNonRepeatingVariant(effCat, req.VariantCount, mem.LastCategory == effCat ? mem.LastVariant : -1, req.Seed);
            float dur = GetEstimatedDuration(effCat);

            channels[slot] = new ActiveChannel
            {
                SpeakerId = req.SpeakerId,
                Category = effCat,
                Priority = priority,
                Distance = dist,
                EndsAt = req.NowSec + dur
            };

            globalCategoryNextAt[effCat] = req.NowSec + GetGlobalCooldown(effCat);
            mem.LastPlayedAt = req.NowSec;
            mem.LastCategory = effCat;
            mem.LastVariant = variant;
            mem.NextAllowedAt = req.NowSec + SimMath.Max(dur + 0.7f, 2.0f);
            mem.CategoryCooldowns[effCat] = req.NowSec + GetSpeakerCooldown(effCat);

            ApprovedCount++;
            return new VoicePlayDecision
            {
                Approved = true,
                EffectiveCategory = effCat,
                CategoryTransmuted = transmuted,
                VariantIndex = variant,
                Priority = priority,
                PreemptChannelIndex = preemptSlot,
                AssignedChannelIndex = slot,
                EstimatedDurationSec = dur,
                VolumeMultiplier = volMult,
                RangeMultiplier = rangeMult,
                RejectReason = ""
            };
        }

        private int PickNonRepeatingVariant(VoiceCategory cat, int count, int speakerLastVar, int seed)
        {
            if (count <= 1) return 0;

            if (!recentVariants.TryGetValue(cat, out Queue<int> history))
            {
                history = new Queue<int>();
                recentVariants[cat] = history;
            }

            int lastGlobalVar = -1;
            foreach (int r in history) lastGlobalVar = r;

            uint h = (uint)(seed * 747796405 + (int)cat * 2654435761u + ApprovedCount * 1013904223u);
            h = ((h >> 16) ^ h) * 0x45d9f3bu;
            h = (h >> 16) ^ h;
            int start = (int)(h % (uint)count);

            int chosen = -1;
            int fallbackNoRepeat = -1;
            int fallbackNotLastGlobal = -1;
            for (int step = 0; step < count; step++)
            {
                int cand = (start + step) % count;
                if (fallbackNotLastGlobal < 0 && cand != lastGlobalVar)
                    fallbackNotLastGlobal = cand;
                if (fallbackNoRepeat < 0 && cand != lastGlobalVar && cand != speakerLastVar)
                    fallbackNoRepeat = cand;

                if (cand == speakerLastVar && count > 2) continue;
                bool inRecent = false;
                foreach (int r in history)
                {
                    if (r == cand) { inRecent = true; break; }
                }
                if (!inRecent)
                {
                    chosen = cand;
                    break;
                }
            }

            if (chosen < 0)
            {
                chosen = fallbackNoRepeat >= 0 ? fallbackNoRepeat
                    : (fallbackNotLastGlobal >= 0 ? fallbackNotLastGlobal : start);
            }

            int maxKeep = Math.Min(3, count - 1);
            history.Enqueue(chosen);
            while (history.Count > maxKeep) history.Dequeue();

            return chosen;
        }

        private VoicePlayDecision Reject(string reason)
        {
            ThrottledCount++;
            return new VoicePlayDecision
            {
                Approved = false,
                VariantIndex = -1,
                PreemptChannelIndex = -1,
                AssignedChannelIndex = -1,
                VolumeMultiplier = 0f,
                RangeMultiplier = 0f,
                RejectReason = reason
            };
        }
    }

    /// <summary>
    /// Pure-logic LRU memory budget tracker for on-demand decoded WAV voice banks (VoiceLazyLoad).
    /// Guarantees bounded RAM on 8 GB machines even when 21+ new banks (400-650+ WAV clips) are installed:
    /// - Tracks exact decoded float32 byte footprint and monotonic last-access order per bank.
    /// - Evicts strictly coldest (oldest-used) non-pinned, non-playing banks in a loop until the incoming bank fits budget.
    /// </summary>
    public sealed class VoiceBankLruCacheModel
    {
        public const long DefaultBudgetBytes = 96L * 1024L * 1024L; // 96 MB (~1,140 mono 22.05 kHz 1.6s clips)

        private struct BankEntry
        {
            public string Key;
            public long Bytes;
            public long LastAccessTick;
            public bool PinnedHot;
        }

        private readonly Dictionary<string, BankEntry> entries = new Dictionary<string, BankEntry>(StringComparer.OrdinalIgnoreCase);
        private long clockTick;

        public long BudgetBytes { get; set; }
        public long TotalDecodedBytes { get; private set; }
        public int BankCount => entries.Count;
        public int EvictionCount { get; private set; }

        public VoiceBankLruCacheModel(long budgetBytes = DefaultBudgetBytes)
        {
            BudgetBytes = Math.Max(4L * 1024L * 1024L, budgetBytes);
        }

        public void Clear()
        {
            entries.Clear();
            TotalDecodedBytes = 0L;
            clockTick = 0L;
            EvictionCount = 0;
        }

        public static long EstimateDecodedFloatBytes(int samplesPerChannel, int channels)
        {
            if (samplesPerChannel <= 0 || channels <= 0) return 0L;
            return (long)samplesPerChannel * channels * 4L;
        }

        public void RegisterLoaded(string bankKey, long decodedBytes, bool pinnedHot)
        {
            if (string.IsNullOrEmpty(bankKey)) return;
            long clampedBytes = Math.Max(0L, decodedBytes);
            if (entries.TryGetValue(bankKey, out BankEntry prev))
            {
                TotalDecodedBytes = Math.Max(0L, TotalDecodedBytes - prev.Bytes);
            }
            clockTick++;
            entries[bankKey] = new BankEntry
            {
                Key = bankKey,
                Bytes = clampedBytes,
                LastAccessTick = clockTick,
                PinnedHot = pinnedHot
            };
            TotalDecodedBytes += clampedBytes;
        }

        public void Touch(string bankKey)
        {
            if (string.IsNullOrEmpty(bankKey)) return;
            if (entries.TryGetValue(bankKey, out BankEntry e))
            {
                clockTick++;
                e.LastAccessTick = clockTick;
                entries[bankKey] = e;
            }
        }

        public long Remove(string bankKey)
        {
            if (string.IsNullOrEmpty(bankKey)) return 0L;
            if (entries.TryGetValue(bankKey, out BankEntry e))
            {
                entries.Remove(bankKey);
                TotalDecodedBytes = Math.Max(0L, TotalDecodedBytes - e.Bytes);
                EvictionCount++;
                return e.Bytes;
            }
            return 0L;
        }

        /// <summary>
        /// Selects coldest non-pinned, non-playing banks to evict so that TotalDecodedBytes + incomingEstimateBytes &lt;= BudgetBytes.
        /// Does not mutate state itself — caller destroys Unity AudioClips and calls Remove(key) for each evicted bank.
        /// </summary>
        public void SelectEvictionVictims(
            string incomingBankKey,
            long incomingEstimateBytes,
            Func<string, bool> isCurrentlyPlaying,
            List<string> outVictims)
        {
            if (outVictims == null) return;
            outVictims.Clear();
            long needed = Math.Max(0L, incomingEstimateBytes);
            if (TotalDecodedBytes + needed <= BudgetBytes) return;

            var candidates = new List<BankEntry>(entries.Count);
            foreach (var kv in entries)
            {
                BankEntry e = kv.Value;
                if (e.PinnedHot) continue;
                if (!string.IsNullOrEmpty(incomingBankKey) && string.Equals(e.Key, incomingBankKey, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (isCurrentlyPlaying != null && isCurrentlyPlaying(e.Key))
                    continue;
                candidates.Add(e);
            }

            candidates.Sort((a, b) => a.LastAccessTick.CompareTo(b.LastAccessTick));

            long projected = TotalDecodedBytes;
            for (int i = 0; i < candidates.Count && projected + needed > BudgetBytes; i++)
            {
                outVictims.Add(candidates[i].Key);
                projected = Math.Max(0L, projected - candidates[i].Bytes);
            }
        }
    }
}
