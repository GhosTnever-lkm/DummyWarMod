using System;

namespace DummyWarMod.Simulation
{
    public enum WeaponLoudnessTier : byte
    {
        SuppressedSubsonic = 0, // AS Val, VSS, MP5SD, suppressed pistol
        SuppressedSupersonic = 1, // URG-I, mounted suppressor on 5.45/5.56/7.62
        PistolOrSmg = 2,        // 9x19, .45 ACP, 4.6/5.7 PDW
        IntermediateRifle = 3,  // 5.45x39, 5.56x45, 7.62x39
        FullPowerRifleMg = 4,   // 7.62x51 SCAR-H, SVD, PKM, PKP, M60, Deagle .50 AE, 12ga/4ga shotguns
        MagnumSniper = 5,       // .338 Lapua (AWM)
        AntiMateriel = 6        // .50 BMG (Barrett M82)
    }

    public enum SuppressorCaliberClass : byte
    {
        Pistol = 0,
        Smg = 1,
        Rifle = 2,
        Sniper = 3
    }

    public enum AudioBusPriority : int
    {
        FarShotOrTail = 30,
        MidShot = 55,
        FootstepOrFoley = 75,
        NearBlastOrCrack = 85,
        NearShotOrPlayer = 90,
        Voice = 100
    }

    public enum FootstepSurfaceKind : byte
    {
        Concrete = 0,
        Stone = 1,
        Metal = 2,
        Wood = 3,
        Gravel = 4,
        Earth = 5,
        Grass = 6,
        Foliage = 7,
        Puddle = 8,
        Glass = 9,
        Linoleum = 10
    }

    public enum FootstepGaitKind : byte
    {
        Crouch = 0,
        Walk = 1,
        Sprint = 2,
        WoundedLimp = 3,
        Landing = 4
    }

    public enum ImpactSurfaceKind : byte
    {
        Concrete = 0,
        Brick = 1,
        Wood = 2,
        Metal = 3,
        Dirt = 4,
        Water = 5,
        Glass = 6,
        Flesh = 7,
        Helmet = 8,
        ArmorPlate = 9
    }

    public struct WeaponLoudnessProfile
    {
        public WeaponLoudnessTier Tier;
        public float TargetShotGain;       // Calibrated relative loudness (0.46 VSS .. 1.54 Barrett .50)
        public float TargetRmsLinear;      // Reference RMS before clip-compensation
        public float TailStrength;         // Relative tail energy (0.18 suppressed .. 1.45 Barrett)
        public float TailPitch;            // Optional time/pitch ratio for the environmental response
        public float DistantBoomStrength;  // Distant low-end rumble carry (> 36m)
        public float MaxAudibleRangeM;     // Physical audible horizon (65m suppressed .. 340m .50 BMG)
        public bool EjectsShellCasing;
        public bool HasSupersonicCrack;
    }

    public struct GunshotLayerPlan
    {
        public float ClosePunchGain;
        public float BoltMechGain;
        public float TailGain;
        public float TailCutoffHz;
        public float DistantBoomGain;
        public float DistantBoomDelaySec;
        public float DistantBoomCutoffHz;
        public float WallEchoGain;
        public float WallEchoDelaySec;
        public float WallEchoCutoffHz;
        public float BurstTailScale;
    }

    public struct FootstepAudioPlan
    {
        public FootstepSurfaceKind Surface;
        public FootstepGaitKind Gait;
        public float FootGain01;
        public float FootPitch;
        public float FootCutoffHz;
        public float GearRustleGain01;
        public float WetSplashGain01;
        public float IndoorReflectGain01;
        public float IndoorReflectDelaySec;
        public float AiDetectRadiusM;
    }

    public struct CasingBouncePlan
    {
        public FootstepSurfaceKind FloorSurface;
        public float FirstBounceDelaySec;
        public float SecondBounceDelaySec;
        public float Gain01;
        public float Pitch;
        public bool MetallicRing;
    }

    public struct ExplosionLayerPlan
    {
        public float ClosePunchGain;
        public float DebrisRainGain;
        public float DebrisDelaySec;
        public float DistantRumbleGain;
        public float DistantRumbleDelaySec;
        public float DistantRumbleCutoffHz;
        public bool PlayTinnitus; // ALWAYS false per IDEA-004 [NO]!
    }

    public struct BarrierAcousticResult
    {
        public float AttenuatedGain01;
        public float LowPassCutoffHz;
        public float Occlusion01;
    }

    /// <summary>
    /// Pure simulation core for DummyWarMod's Tactical Audio v3 overhaul:
    /// 1. Caliber-true loudness calibration (fixes -10dB VSS vs -19dB Barrett WAV imbalance!).
    /// 2. 4-layer gunshot mixer (close punch + bolt mechanics + 6-env tail with burst ducking + wall slapback + distant boom).
    /// 3. Priority-based master limiter / headroom compressor (replaces stripped OnAudioFilterRead cleanly!).
    /// 4. Deep multi-surface footsteps + gait + tactical gear rustle + rain wetness + CQB AI step hearing.
    /// 5. 10-material bullet impacts, delayed shell casing drops, and multi-layer explosions (0% tinnitus).
    /// Zero UnityEngine dependencies so every formula is deterministically unit-tested.
    /// </summary>
    public static class TacticalAudioModel
    {
        public const float SpeedOfSoundMps = 343.0f;

        // =========================================================================
        //  1. CALIBER-TRUE LOUDNESS & RMS COMPENSATION
        // =========================================================================

        public static WeaponLoudnessProfile GetWeaponLoudnessProfile(
            string weaponId,
            bool isPistol,
            bool isShotgun,
            bool isMarksman,
            bool isSuppressed,
            float muzzleVelocityMps,
            float bulletMassKg)
        {
            string id = (weaponId ?? "").Trim().ToLowerInvariant();
            float vel = SimMath.Sanitize(muzzleVelocityMps);
            float mass = SimMath.Sanitize(bulletMassKg);
            bool subsonic = vel > 0f && vel < 340f;

            // Integrally suppressed subsonic weapons (AS Val, VSS, MP5SD) or suppressed pistols/subsonic ammo
            if (isSuppressed && (subsonic || id == "asval" || id == "vss" || id == "mp5sd" || isPistol))
            {
                return new WeaponLoudnessProfile
                {
                    Tier = WeaponLoudnessTier.SuppressedSubsonic,
                    TargetShotGain = (id == "asval" || id == "vss") ? 0.52f : 0.46f,
                    TargetRmsLinear = 0.085f,
                    TailStrength = 0.16f,
                    DistantBoomStrength = 0.06f,
                    MaxAudibleRangeM = 72f,
                    EjectsShellCasing = true,
                    HasSupersonicCrack = false
                };
            }

            // Suppressed supersonic rifles/snipers (quiet muzzle report, but supersonic crack carries downrange!)
            if (id == "x95" || id == "m110")
            {
                bool dmr = id == "m110";
                return new WeaponLoudnessProfile
                {
                    Tier = isSuppressed ? WeaponLoudnessTier.SuppressedSupersonic
                        : (dmr ? WeaponLoudnessTier.FullPowerRifleMg : WeaponLoudnessTier.IntermediateRifle),
                    TargetShotGain = isSuppressed ? (dmr ? 0.70f : 0.61f) : (dmr ? 1.20f : 1.04f),
                    TargetRmsLinear = isSuppressed ? 0.105f : (dmr ? 0.154f : 0.129f),
                    TailPitch = dmr ? 0.88f : 1.10f,
                    TailStrength = isSuppressed ? (dmr ? 0.32f : 0.22f) : (dmr ? 1.14f : 0.76f),
                    DistantBoomStrength = isSuppressed ? (dmr ? 0.20f : 0.11f) : (dmr ? 1.08f : 0.68f),
                    MaxAudibleRangeM = isSuppressed ? (dmr ? 122f : 98f) : (dmr ? 250f : 195f),
                    EjectsShellCasing = true,
                    HasSupersonicCrack = vel >= SpeedOfSoundMps
                };
            }

            if (isSuppressed)
            {
                bool heavySup = isMarksman || mass >= 0.009f || id == "dvl10" || id == "scarh" || id == "awm";
                return new WeaponLoudnessProfile
                {
                    Tier = WeaponLoudnessTier.SuppressedSupersonic,
                    TargetShotGain = heavySup ? 0.72f : 0.64f,
                    TargetRmsLinear = 0.105f,
                    TailStrength = heavySup ? 0.34f : 0.26f,
                    DistantBoomStrength = heavySup ? 0.22f : 0.14f,
                    MaxAudibleRangeM = heavySup ? 125f : 105f,
                    EjectsShellCasing = true,
                    HasSupersonicCrack = true
                };
            }

            // Anti-materiel .50 BMG (Barrett M82) — truly thunderous!
            if (id == "m82" || mass >= 0.028f)
            {
                return new WeaponLoudnessProfile
                {
                    Tier = WeaponLoudnessTier.AntiMateriel,
                    TargetShotGain = 1.54f,
                    TargetRmsLinear = 0.190f,
                    TailStrength = 1.48f,
                    DistantBoomStrength = 1.45f,
                    MaxAudibleRangeM = 340f,
                    EjectsShellCasing = true,
                    HasSupersonicCrack = true
                };
            }

            // Magnum sniper .338 Lapua (AWM)
            if (id == "awm" || (mass >= 0.014f && vel >= 600f))
            {
                return new WeaponLoudnessProfile
                {
                    Tier = WeaponLoudnessTier.MagnumSniper,
                    TargetShotGain = 1.38f,
                    TargetRmsLinear = 0.168f,
                    TailStrength = 1.28f,
                    DistantBoomStrength = 1.24f,
                    MaxAudibleRangeM = 290f,
                    EjectsShellCasing = true,
                    HasSupersonicCrack = true
                };
            }

            // Full-power battle rifles, heavy MGs, heavy shotguns, magnum pistols (.50 AE Deagle)
            if (isShotgun || isMarksman || id == "scarh" || id == "pkm" || id == "pkp" || id == "m60"
                || id == "svd" || id == "uar10" || id == "ks23" || id == "saiga12" || id == "deagle"
                || (mass >= 0.009f && vel >= 440f))
            {
                return new WeaponLoudnessProfile
                {
                    Tier = WeaponLoudnessTier.FullPowerRifleMg,
                    TargetShotGain = (id == "ks23" || id == "deagle") ? 1.26f : 1.22f,
                    TargetRmsLinear = 0.148f,
                    TailStrength = 1.10f,
                    DistantBoomStrength = 1.05f,
                    MaxAudibleRangeM = 245f,
                    EjectsShellCasing = true,
                    HasSupersonicCrack = vel >= 340f
                };
            }

            // Pistols & compact SMGs
            if (isPistol || id == "vityaz" || id == "vector" || id == "aps" || id == "g19" || id == "mp7" || id == "p90")
            {
                return new WeaponLoudnessProfile
                {
                    Tier = WeaponLoudnessTier.PistolOrSmg,
                    TargetShotGain = (id == "mp7" || id == "p90") ? 0.90f : 0.82f,
                    TargetRmsLinear = 0.115f,
                    TailStrength = 0.58f,
                    DistantBoomStrength = 0.42f,
                    MaxAudibleRangeM = 145f,
                    EjectsShellCasing = true,
                    HasSupersonicCrack = vel >= 340f
                };
            }

            // Intermediate assault rifles (AK-74, AK-12, AKM, AKS-74U, HK416, M4A1, M249, RPK-74)
            bool is762x39 = id == "akm" || (mass >= 0.0072f && vel >= 650f);
            return new WeaponLoudnessProfile
            {
                Tier = WeaponLoudnessTier.IntermediateRifle,
                TargetShotGain = is762x39 ? 1.08f : 1.02f,
                TargetRmsLinear = 0.132f,
                TailStrength = is762x39 ? 0.92f : 0.84f,
                DistantBoomStrength = is762x39 ? 0.82f : 0.74f,
                MaxAudibleRangeM = 210f,
                EjectsShellCasing = true,
                HasSupersonicCrack = true
            };
        }

        /// <summary>
        /// Computes safe in-memory PCM makeup gain for under-level heavy caliber WAVs (e.g. -19.2 dBFS Barrett M82 /
        /// AWM / SCAR-H) so they punch past vanilla Acoustics.Play's Clamp01(AudioSource.volume) ceiling at close range!
        /// Suppressed / pistol / already-hot WAVs strictly stay at 1.0x (never boosted).
        /// </summary>
        public static float ComputePcmMakeupGain(float rawClipRmsLinear, in WeaponLoudnessProfile profile)
        {
            float rms = SimMath.Sanitize(rawClipRmsLinear);
            if (rms < 0.015f || profile.Tier <= WeaponLoudnessTier.PistolOrSmg)
                return 1.0f;

            float desiredRms = profile.Tier == WeaponLoudnessTier.AntiMateriel ? 0.295f
                : (profile.Tier == WeaponLoudnessTier.MagnumSniper ? 0.195f
                : (profile.Tier == WeaponLoudnessTier.FullPowerRifleMg ? 0.165f : 0.130f));

            if (rms >= desiredRms) return 1.0f;
            float maxBoost = profile.Tier == WeaponLoudnessTier.AntiMateriel ? 2.85f
                : (profile.Tier == WeaponLoudnessTier.MagnumSniper ? 1.95f
                : (profile.Tier == WeaponLoudnessTier.FullPowerRifleMg ? 1.60f : 1.25f));
            return SimMath.Clamp(desiredRms / rms, 1.0f, maxBoost);
        }

        /// <summary>
        /// Smooth soft-knee saturation above 0.78 linear so PCM makeup gain lifts loudness without harsh digital clipping.
        /// </summary>
        public static float ApplySoftLimitedMakeup(float sample, float makeupGain)
        {
            float s = SimMath.Sanitize(sample);
            float g = SimMath.Sanitize(makeupGain);
            float x = s * g;
            if (float.IsNaN(x)) return 0f;
            if (float.IsInfinity(x)) return x < 0f ? -0.98f : 0.98f;
            float ax = x < 0f ? -x : x;
            if (ax <= 0.78f) return x;
            float excess = ax - 0.78f;
            float shaped = 0.78f + 0.20f * (excess / (excess + 0.22f));
            return x < 0f ? -shaped : shaped;
        }

        /// <summary>
        /// Computes true played output RMS taking vanilla Acoustics.Gunshot (Suppressed x0.42, Sniper x1.10)
        /// and Acoustics.Play's Mathf.Clamp01(volume) ceiling into account!
        /// </summary>
        public static float EvaluateEffectivePlayedRmsLinear(
            float postMakeupClipRmsLinear,
            float calibratedShotLevel,
            float vanillaGunSoundMult)
        {
            float vol = SimMath.Clamp01(SimMath.Sanitize(calibratedShotLevel) * SimMath.Sanitize(vanillaGunSoundMult));
            return SimMath.Max(0f, SimMath.Sanitize(postMakeupClipRmsLinear)) * vol;
        }

        /// <summary>
        /// Computes clip-level RMS compensation so a hot -10 dBFS suppressed WAV is scaled DOWN and a quiet -19 dBFS
        /// Barrett WAV is lifted UP to match its true physical WeaponLoudnessProfile!
        /// </summary>
        public static float ComputeRmsCompensatedShotLevel(float measuredClipRmsLinear, in WeaponLoudnessProfile profile)
        {
            float rms = SimMath.Sanitize(measuredClipRmsLinear);
            if (rms < 0.015f) rms = 0.11f; // Safe nominal fallback (~-19 dBFS)
            // Normalize WAV loudness relative to -16 dBFS reference (0.140 linear), bounded [0.42..1.65]
            float normFactor = SimMath.Clamp(0.140f / rms, 0.42f, 1.65f);
            return SimMath.Clamp(profile.TargetShotGain * normFactor, 0.28f, 1.95f);
        }

        public static SuppressorCaliberClass ClassifySuppressorClass(string weaponId, bool isPistol, bool isMarksman, float muzzleVelMps, float bulletMassKg)
        {
            string id = (weaponId ?? "").Trim().ToLowerInvariant();
            if (isPistol || id == "aps" || id == "g19" || id == "deagle") return SuppressorCaliberClass.Pistol;
            if (id == "mp5sd" || id == "vityaz" || id == "vector" || id == "mp7" || id == "p90") return SuppressorCaliberClass.Smg;
            float safeMass = SimMath.Sanitize(bulletMassKg);
            if (isMarksman || id == "awm" || id == "m82" || id == "dvl10" || id == "svd" || id == "vss" || safeMass >= 0.010f)
                return SuppressorCaliberClass.Sniper;
            return SuppressorCaliberClass.Rifle;
        }

        // =========================================================================
        //  2. LAYERED GUNSHOT MIXING, BURST TAIL DUCKING & WALL SLAPBACK ECHO
        // =========================================================================

        /// <summary>
        /// First shot (or after >= 0.22s pause) gets full rich tail (1.0x); rapid full-auto consecutive shots
        /// smoothly duck overlapping tail energy down to 0.36x so automatic fire stays clean and articulate!
        /// </summary>
        public static float EvaluateBurstTailScale(float secSincePrevShotByShooter, int consecutiveShotsInBurst)
        {
            float dt = SimMath.Sanitize(secSincePrevShotByShooter);
            if (dt < 0f || dt >= 0.22f || consecutiveShotsInBurst <= 1) return 1.0f;
            float burstDecay = SimMath.Clamp(1.0f - (consecutiveShotsInBurst - 1) * 0.20f, 0.36f, 0.80f);
            return burstDecay;
        }

        public static GunshotLayerPlan EvaluateGunshotLayers(
            float distanceM,
            in WeaponLoudnessProfile loudness,
            in AcousticProfile env,
            float secSincePrevShotByShooter,
            int consecutiveShotsInBurst,
            float outdoorWallReflectDistM,
            bool isPlayerOwnShot)
        {
            float d = SimMath.Max(0f, SimMath.Sanitize(distanceM));
            float maxAudible = SimMath.Sanitize(loudness.MaxAudibleRangeM);
            if (maxAudible <= 0f || d > maxAudible)
                return default;

            float burstScale = EvaluateBurstTailScale(secSincePrevShotByShooter, consecutiveShotsInBurst);
            float dist01 = SimMath.Clamp01(d / Math.Max(40f, loudness.MaxAudibleRangeM));

            // Close punch & crisp bolt carrier mechanics (only audible close up <= 15m, strongest on player own gun!)
            float closePunch = SimMath.Clamp(1.0f - dist01 * 0.85f, 0.08f, 1.0f) * loudness.TargetShotGain;
            float boltGain = isPlayerOwnShot
                ? 0.42f
                : (d <= 14f ? SimMath.Clamp((1f - d / 14f) * 0.30f, 0f, 0.30f) : 0f);

            // Distance-aware wet mix: close shots stay punchy/dry, distant shots carry richer rolling tail!
            float wetMix = SimMath.Lerp(env.BaseWetMix01, env.FarWetMix01, SimMath.Clamp01(d / 65f));
            float distAtten = 1f / (1f + d * 0.032f * env.DistanceRolloffScale);
            float tailGain = SimMath.Clamp(wetMix * distAtten * loudness.TailStrength * burstScale * env.ResonanceGain, 0f, 0.95f);
            float tailCutoff = SimMath.Clamp(env.LowPassCutoffHz * SimMath.Lerp(0.85f, 0.24f, dist01) * (1f - env.Absorption01 * 0.28f), 900f, 16000f);

            // Distant deep low-frequency boom (> 32m, speed-of-sound delayed!)
            float farRamp = SimMath.Clamp01((d - 28f) / 48f);
            float farFade = SimMath.Clamp01(1f - (d - 60f) / Math.Max(60f, loudness.MaxAudibleRangeM - 40f));
            float distantGain = (d >= 28f && loudness.DistantBoomStrength > 0.05f)
                ? SimMath.Clamp(farRamp * farFade * loudness.DistantBoomStrength * 0.72f * (0.55f + 0.45f * burstScale), 0f, 0.95f)
                : 0f;
            float distantDelay = d / SpeedOfSoundMps;
            float distantCutoff = SimMath.Clamp(SimMath.Lerp(2600f, 720f, dist01), 650f, 3200f);

            // Outdoor wall slapback echo: raycast in shot direction hits building/rock face -> crisp delayed reflection!
            float wallGain = 0f;
            float wallDelay = 0f;
            float wallCutoff = 2800f;
            float wd = SimMath.Sanitize(outdoorWallReflectDistM);
            bool outdoorLike = env.Environment == AcousticEnvironment.Outdoor
                || env.Environment == AcousticEnvironment.SemiEnclosed
                || env.Environment == AcousticEnvironment.Forest
                || env.Environment == AcousticEnvironment.Trench;
            if (outdoorLike && wd >= 9f && wd <= 95f && d <= 85f && loudness.TailStrength >= 0.35f)
            {
                wallDelay = (2f * wd) / SpeedOfSoundMps;
                float wallAtten = SimMath.Clamp(1f - wd / 105f, 0.10f, 0.85f);
                wallGain = SimMath.Clamp(wallAtten * loudness.TailStrength * 0.38f * burstScale * (1f - env.Absorption01 * 0.45f), 0f, 0.55f);
                wallCutoff = SimMath.Clamp(SimMath.Lerp(4200f, 1400f, wd / 95f), 1200f, 4500f);
            }

            return new GunshotLayerPlan
            {
                ClosePunchGain = closePunch,
                BoltMechGain = boltGain,
                TailGain = tailGain,
                TailCutoffHz = tailCutoff,
                DistantBoomGain = distantGain,
                DistantBoomDelaySec = distantDelay,
                DistantBoomCutoffHz = distantCutoff,
                WallEchoGain = wallGain,
                WallEchoDelaySec = wallDelay,
                WallEchoCutoffHz = wallCutoff,
                BurstTailScale = burstScale
            };
        }

        // =========================================================================
        //  3. DYNAMIC MASTER LIMITER & PRIORITY MIXING (WITHOUT OnAudioFilterRead!)
        // =========================================================================

        /// <summary>
        /// Computes dynamic master gain attenuation so 50 simultaneous firing bots NEVER clip or bury close shots/voices!
        /// Voices (priority >= 95) are protected; far shots/tails (<= 55) duck aggressively under heavy load.
        /// </summary>
        public static float ComputePriorityBusGainMultiplier(
            AudioBusPriority priority,
            float activeWeightedEnergySum,
            int activeSameOrLowerCount,
            int maxVoicesForTier)
        {
            float energy = SimMath.Max(0f, SimMath.Sanitize(activeWeightedEnergySum));
            if (maxVoicesForTier > 0 && activeSameOrLowerCount >= maxVoicesForTier && (int)priority <= (int)AudioBusPriority.MidShot)
                return 0f;

            // Soft-knee bus compressor above headroom threshold 2.4
            float threshold = priority >= AudioBusPriority.Voice ? 4.5f
                : (priority >= AudioBusPriority.NearShotOrPlayer ? 3.2f : 2.1f);
            if (energy <= threshold) return 1.0f;

            float excess = energy - threshold;
            float ratio = priority >= AudioBusPriority.Voice ? 0.14f
                : (priority >= AudioBusPriority.NearShotOrPlayer ? 0.28f
                : (priority >= AudioBusPriority.FootstepOrFoley ? 0.36f : 0.62f));

            float compressed = 1.0f / (1.0f + excess * ratio);
            float floor = priority >= AudioBusPriority.Voice ? 0.72f
                : (priority >= AudioBusPriority.NearShotOrPlayer ? 0.48f : 0.20f);
            return SimMath.Clamp(compressed, floor, 1.0f);
        }

        // =========================================================================
        //  4. DEEP FOOTSTEPS, SURFACE CLASSIFICATION, GEAR RUSTLE & AI STEP HEARING
        // =========================================================================

        public static FootstepSurfaceKind ClassifyFootstepSurface(string rawSurfaceOrMaterialName)
        {
            if (string.IsNullOrEmpty(rawSurfaceOrMaterialName)) return FootstepSurfaceKind.Concrete;
            string s = rawSurfaceOrMaterialName.ToLowerInvariant();

            if (s.Contains("puddle") || s.Contains("water") || s.Contains("pool") || s.Contains("river") || s.Contains("wet"))
                return FootstepSurfaceKind.Puddle;
            if (s.Contains("metal") || s.Contains("steel") || s.Contains("iron") || s.Contains("container")
                || s.Contains("grate") || s.Contains("catwalk") || s.Contains("hull") || s.Contains("armour") || s.Contains("car"))
                return FootstepSurfaceKind.Metal;
            if (s.Contains("wood") || s.Contains("plank") || s.Contains("parquet") || s.Contains("crate")
                || s.Contains("pallet") || s.Contains("board") || s.Contains("timber") || s.Contains("log") || s.Contains("floor_w"))
                return FootstepSurfaceKind.Wood;
            if (s.Contains("glass") || s.Contains("shard") || s.Contains("window"))
                return FootstepSurfaceKind.Glass;
            if (s.Contains("gravel") || s.Contains("rubble") || s.Contains("debris") || s.Contains("ballast")
                || s.Contains("cinder") || s.Contains("crater") || s.Contains("scorch"))
                return FootstepSurfaceKind.Gravel;
            if (s.Contains("foliage") || s.Contains("bush") || s.Contains("leaf") || s.Contains("leaves") || s.Contains("hedge"))
                return FootstepSurfaceKind.Foliage;
            if (s.Contains("grass") || s.Contains("lawn") || s.Contains("moss") || s.Contains("meadow"))
                return FootstepSurfaceKind.Grass;
            if (s.Contains("earth") || s.Contains("dirt") || s.Contains("ground") || s.Contains("soil")
                || s.Contains("mud") || s.Contains("sand") || s.Contains("trench") || s.Contains("terrain") || s.Contains("field"))
                return FootstepSurfaceKind.Earth;
            if (s.Contains("linoleum") || s.Contains("carpet") || s.Contains("rug"))
                return FootstepSurfaceKind.Linoleum;
            if (s.Contains("stone") || s.Contains("brick") || s.Contains("tile") || s.Contains("cobble") || s.Contains("asphalt") || s.Contains("pavement"))
                return FootstepSurfaceKind.Stone;
            return FootstepSurfaceKind.Concrete;
        }

        public static FootstepGaitKind ClassifyGait(float speedMps, float crouch01, bool isWoundedLimping, bool isLanding)
        {
            if (isLanding) return FootstepGaitKind.Landing;
            if (isWoundedLimping) return FootstepGaitKind.WoundedLimp;
            float c = SimMath.Clamp01(SimMath.Sanitize(crouch01));
            float sp = SimMath.Max(0f, SimMath.Sanitize(speedMps));
            if (c >= 0.45f || sp < 1.85f) return FootstepGaitKind.Crouch;
            if (sp >= 4.25f) return FootstepGaitKind.Sprint;
            return FootstepGaitKind.Walk;
        }

        /// <summary>
        /// Evaluates multi-layer footstep acoustics:
        /// - Distinct heel-to-toe loudness & pitch across 11 surfaces and 5 gaits (Crouch / Walk / Sprint / Limp / Landing)
        /// - Left/right boot subtle cadence asymmetry so steps never sound robotic
        /// - Tactical gear/vest/sling rustle scaled by carried weight & sprint speed (0 for unarmed civilians)
        /// - Automatic rain wetness splash layer outdoors
        /// - Indoor Room/Corridor floor reflection slapback
        /// - Realistic AI footstep hearing radius (stealth crouch ~3m vs loud metal/gravel sprint ~19m!)
        /// </summary>
        public static FootstepAudioPlan EvaluateFootstep(
            FootstepSurfaceKind surface,
            float speedMps,
            float crouch01,
            float distanceToListenerM,
            float gearWeightKg,
            bool isWoundedLimping,
            bool isLanding,
            bool isLeftFoot,
            bool isOutdoorRaining,
            in AcousticProfile env,
            bool isPlayerSelf)
        {
            float d = SimMath.Max(0f, SimMath.Sanitize(distanceToListenerM));
            float weight = SimMath.Clamp(SimMath.Sanitize(gearWeightKg), 0f, 35f);
            FootstepGaitKind gait = ClassifyGait(speedMps, crouch01, isWoundedLimping, isLanding);

            // Surface intrinsic loudness & brightness
            float surfLoud = 1.0f;
            float surfBright = 1.0f;
            float surfDetectMult = 1.0f;
            switch (surface)
            {
                case FootstepSurfaceKind.Metal: surfLoud = 1.24f; surfBright = 1.18f; surfDetectMult = 1.32f; break;
                case FootstepSurfaceKind.Glass: surfLoud = 1.20f; surfBright = 1.25f; surfDetectMult = 1.38f; break;
                case FootstepSurfaceKind.Gravel: surfLoud = 1.15f; surfBright = 1.12f; surfDetectMult = 1.22f; break;
                case FootstepSurfaceKind.Wood: surfLoud = 1.10f; surfBright = 0.96f; surfDetectMult = 1.14f; break;
                case FootstepSurfaceKind.Puddle: surfLoud = 1.16f; surfBright = 1.14f; surfDetectMult = 1.25f; break;
                case FootstepSurfaceKind.Concrete:
                case FootstepSurfaceKind.Stone: surfLoud = 1.02f; surfBright = 1.04f; surfDetectMult = 1.04f; break;
                case FootstepSurfaceKind.Foliage: surfLoud = 0.96f; surfBright = 1.05f; surfDetectMult = 1.08f; break;
                case FootstepSurfaceKind.Earth: surfLoud = 0.88f; surfBright = 0.86f; surfDetectMult = 0.88f; break;
                case FootstepSurfaceKind.Grass: surfLoud = 0.76f; surfBright = 0.82f; surfDetectMult = 0.74f; break;
                case FootstepSurfaceKind.Linoleum: surfLoud = 0.84f; surfBright = 0.92f; surfDetectMult = 0.85f; break;
            }

            float gaitGain = 0.56f;
            float gaitPitch = 1.0f;
            float baseDetectM = 9.5f;
            float gearMult = 0.45f;
            switch (gait)
            {
                case FootstepGaitKind.Crouch:
                    gaitGain = 0.30f; gaitPitch = 0.91f; baseDetectM = 3.2f; gearMult = 0.16f; break;
                case FootstepGaitKind.Walk:
                    gaitGain = 0.62f; gaitPitch = 1.00f; baseDetectM = 9.5f; gearMult = 0.48f; break;
                case FootstepGaitKind.Sprint:
                    gaitGain = 0.96f; gaitPitch = 1.07f; baseDetectM = 17.5f; gearMult = 1.00f; break;
                case FootstepGaitKind.WoundedLimp:
                    gaitGain = isLeftFoot ? 0.78f : 0.48f; gaitPitch = isLeftFoot ? 0.88f : 0.95f; baseDetectM = 8.0f; gearMult = 0.62f; break;
                case FootstepGaitKind.Landing:
                    gaitGain = 1.12f; gaitPitch = 0.84f; baseDetectM = 19.5f; gearMult = 1.20f; break;
            }

            // Distance rolloff (footsteps audible cleanly up to ~24m on sprint, ~9m on crouch)
            float maxHearM = gait == FootstepGaitKind.Crouch ? 10.5f : (gait == FootstepGaitKind.Sprint || gait == FootstepGaitKind.Landing ? 26f : 18.5f);
            float distFactor = isPlayerSelf
                ? 0.88f
                : (d >= maxHearM ? 0f : SimMath.Clamp(1f / (1f + d * d * 0.048f), 0f, 1f) * SimMath.Clamp01(1f - d / maxHearM));

            // Heavy armor/weapon weight lowers pitch slightly and adds grounded thud + plate-carrier/sling rustle
            float weightFactor = SimMath.Clamp(weight / 18f, 0f, 1.5f);
            float footGain = SimMath.Clamp(gaitGain * surfLoud * (0.88f + weightFactor * 0.16f) * distFactor, 0f, 1.0f);
            float footPitch = SimMath.Clamp(gaitPitch * (isLeftFoot ? 0.975f : 1.025f) * (1.03f - weightFactor * 0.055f), 0.74f, 1.24f);
            float footCutoff = SimMath.Clamp(SimMath.Lerp(14500f * surfBright, 2200f, SimMath.Clamp01(d / maxHearM)), 1600f, 18000f);

            // Tactical gear / webbing / sling / mag-pouch rustle (0 if unarmed/lightweight < 3 kg)
            float gearGain = weight >= 3.0f
                ? SimMath.Clamp(gearMult * SimMath.Clamp01((weight - 2.0f) / 16f) * 0.42f * distFactor, 0f, 0.52f)
                : 0f;

            // Rain wetness adds crisp splash micro-layer outdoors on hard/dirt/grass surfaces
            bool outdoorRainWet = isOutdoorRaining
                && env.Environment != AcousticEnvironment.IndoorCQB
                && env.Environment != AcousticEnvironment.Corridor
                && surface != FootstepSurfaceKind.Puddle
                && surface != FootstepSurfaceKind.Linoleum;
            float wetSplash = outdoorRainWet ? SimMath.Clamp(footGain * 0.45f, 0f, 0.42f) : 0f;

            // Indoor room / corridor floor reflection slapback
            bool indoors = env.Environment == AcousticEnvironment.IndoorCQB || env.Environment == AcousticEnvironment.Corridor;
            float indoorRefl = indoors ? SimMath.Clamp(footGain * (env.Environment == AcousticEnvironment.Corridor ? 0.46f : 0.34f), 0f, 0.45f) : 0f;
            float indoorDelay = indoors ? SimMath.Clamp(env.EarlyReflectionMs * 0.001f, 0.014f, 0.055f) : 0f;

            // AI hearing radius (crouch stays quiet ~2.5-4m, sprint on metal/gravel alerts enemies 18-23m away!)
            float aiRadius = SimMath.Clamp(baseDetectM * surfDetectMult * (0.90f + weightFactor * 0.14f), 2.2f, 24.0f);
            if (isOutdoorRaining) aiRadius *= 0.82f; // Rain masks distant footsteps realistically

            return new FootstepAudioPlan
            {
                Surface = surface,
                Gait = gait,
                FootGain01 = footGain,
                FootPitch = footPitch,
                FootCutoffHz = footCutoff,
                GearRustleGain01 = gearGain,
                WetSplashGain01 = wetSplash,
                IndoorReflectGain01 = indoorRefl,
                IndoorReflectDelaySec = indoorDelay,
                AiDetectRadiusM = aiRadius
            };
        }

        // =========================================================================
        //  5. 10-MATERIAL IMPACTS, DELAYED SHELL CASINGS & MULTI-LAYER EXPLOSIONS
        // =========================================================================

        public static ImpactSurfaceKind ClassifyImpactSurface(string objectOrMaterialName)
        {
            if (string.IsNullOrEmpty(objectOrMaterialName)) return ImpactSurfaceKind.Concrete;
            string s = objectOrMaterialName.ToLowerInvariant();
            if (s.Contains("water") || s.Contains("puddle") || s.Contains("pool")) return ImpactSurfaceKind.Water;
            if (s.Contains("glass") || s.Contains("window")) return ImpactSurfaceKind.Glass;
            if (s.Contains("metal") || s.Contains("steel") || s.Contains("iron") || s.Contains("container")
                || s.Contains("vehicle") || s.Contains("tank") || s.Contains("btr") || s.Contains("car") || s.Contains("barrel"))
                return ImpactSurfaceKind.Metal;
            if (s.Contains("wood") || s.Contains("crate") || s.Contains("plank") || s.Contains("tree")
                || s.Contains("door") || s.Contains("pallet") || s.Contains("box") || s.Contains("fence"))
                return ImpactSurfaceKind.Wood;
            if (s.Contains("brick") || s.Contains("masonry")) return ImpactSurfaceKind.Brick;
            if (s.Contains("dirt") || s.Contains("earth") || s.Contains("sand") || s.Contains("grass")
                || s.Contains("ground") || s.Contains("terrain") || s.Contains("mud") || s.Contains("trench"))
                return ImpactSurfaceKind.Dirt;
            return ImpactSurfaceKind.Concrete;
        }

        public static CasingBouncePlan EvaluateCasingDrop(
            FootstepSurfaceKind floorSurface,
            float distanceToListenerM,
            bool isShotgunShell,
            bool isHeavyBrass,
            float rng01)
        {
            float d = SimMath.Max(0f, SimMath.Sanitize(distanceToListenerM));
            if (d > 12.5f) return default;
            float u = SimMath.Clamp01(SimMath.Sanitize(rng01));

            bool metallicRing = floorSurface == FootstepSurfaceKind.Concrete
                || floorSurface == FootstepSurfaceKind.Stone
                || floorSurface == FootstepSurfaceKind.Metal
                || floorSurface == FootstepSurfaceKind.Glass
                || floorSurface == FootstepSurfaceKind.Gravel;

            float surfGain = floorSurface == FootstepSurfaceKind.Metal ? 0.56f
                : (metallicRing ? 0.44f
                : (floorSurface == FootstepSurfaceKind.Wood || floorSurface == FootstepSurfaceKind.Linoleum ? 0.34f
                : (floorSurface == FootstepSurfaceKind.Puddle ? 0.32f : 0.16f)));

            float distAtten = SimMath.Clamp01(1f - d / 12.5f);
            float basePitch = isShotgunShell ? 0.72f : (isHeavyBrass ? 0.84f : 1.06f);
            if (floorSurface == FootstepSurfaceKind.Metal) basePitch *= 1.12f;

            return new CasingBouncePlan
            {
                FloorSurface = floorSurface,
                FirstBounceDelaySec = 0.36f + u * 0.18f,
                SecondBounceDelaySec = 0.54f + u * 0.24f,
                Gain01 = SimMath.Clamp(surfGain * distAtten * distAtten, 0f, 0.62f),
                Pitch = SimMath.Clamp(basePitch * (0.94f + u * 0.12f), 0.62f, 1.35f),
                MetallicRing = metallicRing && !isShotgunShell
            };
        }

        /// <summary>
        /// Multi-layer explosion acoustics (Grenades &amp; Mortar):
        /// Close shockwave + delayed shrapnel/debris rain + speed-of-sound distant thunder.
        /// Strictly PlayTinnitus = false per IDEA-004 [NO]!
        /// </summary>
        public static ExplosionLayerPlan EvaluateExplosionLayers(float distanceM, float blastRadiusM, bool isMortarOrHeavy)
        {
            float d = SimMath.Max(0f, SimMath.Sanitize(distanceM));
            float size = SimMath.Clamp(SimMath.Sanitize(blastRadiusM) / 20f, 0f, 1.5f);
            float scale = (isMortarOrHeavy ? 1.32f : 1f) * (0.68f + 0.32f * size);
            float maxRange = isMortarOrHeavy ? 360f : 240f;
            if (d > maxRange) return default;

            float closeAtten = d <= 48f ? SimMath.Clamp01(1f - d / 48f) : 0f;
            float closeGain = SimMath.Clamp(closeAtten * closeAtten * 0.95f * scale, 0f, 1.0f);

            float debrisGain = d <= 38f ? SimMath.Clamp((1f - d / 38f) * 0.58f * scale, 0f, 0.72f) : 0f;
            float debrisDelay = 0.18f + SimMath.Clamp(d * 0.008f, 0f, 0.35f);

            float distAtten = 1f / (1f + d * 0.018f);
            // Complement the direct transient rather than stacking two full-level attacks.
            float distantGain = SimMath.Clamp(distAtten * 0.88f * scale, 0f, 1f) * (1f - 0.70f * closeGain);
            float distantDelay = d / SpeedOfSoundMps;
            float distantCutoff = SimMath.Clamp(SimMath.Lerp(3400f, 480f, SimMath.Clamp01(d / maxRange)), 420f, 3600f);

            return new ExplosionLayerPlan
            {
                ClosePunchGain = closeGain,
                DebrisRainGain = debrisGain,
                DebrisDelaySec = debrisDelay,
                DistantRumbleGain = distantGain,
                DistantRumbleDelaySec = distantDelay,
                DistantRumbleCutoffHz = distantCutoff,
                PlayTinnitus = false
            };
        }

        /// <summary>
        /// Computes gunshot or footstep attenuation through solid barriers across the 6 acoustic
        /// environments (Room/IndoorCQB, Corridor, Trench, Forest, Urban/SemiEnclosed, Open/Outdoor).
        /// Strict NaN/Infinity guards keep gains in [0..1] and cutoffs in [450..18000] Hz.
        /// </summary>
        public static BarrierAcousticResult EvaluateBarrierAttenuation(
            float rawGain01,
            float wallCount,
            float materialAbsorption01,
            AcousticEnvironment env,
            bool isFootstep)
        {
            float safeGain = (float.IsNaN(rawGain01) || float.IsInfinity(rawGain01))
                ? 0f : SimMath.Clamp01(rawGain01);
            float safeWalls = (float.IsNaN(wallCount) || float.IsInfinity(wallCount))
                ? 0f : SimMath.Clamp(wallCount, 0f, 6f);
            float safeAbsorb = (float.IsNaN(materialAbsorption01) || float.IsInfinity(materialAbsorption01))
                ? 0.5f : SimMath.Clamp01(materialAbsorption01);

            if (safeGain <= 0.0001f)
            {
                return new BarrierAcousticResult { AttenuatedGain01 = 0f, LowPassCutoffHz = 18000f, Occlusion01 = 0f };
            }

            // Environment coupling factor: corridors/rooms carry low-mid energy along walls slightly better than open air
            float envTransmission = 1.0f;
            float envCutoffScale = 1.0f;
            switch (env)
            {
                case AcousticEnvironment.IndoorCQB: envTransmission = 0.92f; envCutoffScale = 0.88f; break;
                case AcousticEnvironment.Corridor: envTransmission = 1.06f; envCutoffScale = 0.94f; break;
                case AcousticEnvironment.Trench: envTransmission = 0.88f; envCutoffScale = 0.82f; break;
                case AcousticEnvironment.Forest: envTransmission = 0.84f; envCutoffScale = 0.78f; break;
                case AcousticEnvironment.SemiEnclosed: envTransmission = 0.96f; envCutoffScale = 0.90f; break;
                default: envTransmission = 1.0f; envCutoffScale = 1.0f; break;
            }

            float perWallDrop = isFootstep
                ? SimMath.Lerp(0.42f, 0.72f, safeAbsorb)
                : SimMath.Lerp(0.28f, 0.58f, safeAbsorb);
            float transmit = (float)Math.Pow(1.0f - perWallDrop, safeWalls);
            float attGain = SimMath.Clamp01(safeGain * transmit * envTransmission);
            float occ = SimMath.Clamp01(1.0f - transmit);

            float baseCutoff = isFootstep ? 9500f : 14500f;
            float cutoff = SimMath.Clamp(
                SimMath.Lerp(baseCutoff, 520f, SimMath.Clamp01(occ * 1.15f)) * envCutoffScale,
                450f,
                18000f);

            return new BarrierAcousticResult
            {
                AttenuatedGain01 = attGain,
                LowPassCutoffHz = cutoff,
                Occlusion01 = occ
            };
        }

        /// <summary>
        /// Computes effective AI hearing radius accounting for suppressors, subsonic ammo,
        /// intervening walls, environment acoustics, wind/rain masking, and ambient combat noise.
        /// </summary>
        public static float ComputeAiHearingRadiusM(
            float baseAudibleRangeM,
            bool isSuppressed,
            bool isSubsonic,
            float wallCount,
            AcousticEnvironment env,
            float windRain01,
            float combatNoise01)
        {
            float baseRange = (float.IsNaN(baseAudibleRangeM) || float.IsInfinity(baseAudibleRangeM))
                ? 0f : SimMath.Max(0f, baseAudibleRangeM);
            if (baseRange <= 0.1f) return 0f;

            float safeWalls = (float.IsNaN(wallCount) || float.IsInfinity(wallCount))
                ? 0f : SimMath.Clamp(wallCount, 0f, 6f);
            float weatherMask = (float.IsNaN(windRain01) || float.IsInfinity(windRain01))
                ? 0f : SimMath.Clamp01(windRain01);
            float battleMask = (float.IsNaN(combatNoise01) || float.IsInfinity(combatNoise01))
                ? 0f : SimMath.Clamp01(combatNoise01);

            float supMult = 1.0f;
            if (isSuppressed && isSubsonic) supMult = 0.24f;
            else if (isSuppressed) supMult = 0.48f;
            else if (isSubsonic) supMult = 0.62f;

            float envMult = 1.0f;
            switch (env)
            {
                case AcousticEnvironment.IndoorCQB: envMult = 0.86f; break;
                case AcousticEnvironment.Corridor: envMult = 1.12f; break;
                case AcousticEnvironment.Trench: envMult = 0.78f; break;
                case AcousticEnvironment.Forest: envMult = 0.72f; break;
                case AcousticEnvironment.SemiEnclosed: envMult = 0.94f; break;
                default: envMult = 1.0f; break;
            }

            float wallMult = (float)Math.Pow(0.66f, safeWalls);
            float maskMult = SimMath.Lerp(1.0f, 0.58f, weatherMask) * SimMath.Lerp(1.0f, 0.52f, battleMask);
            float minFloor = isSuppressed && isSubsonic ? 6.0f : 10.0f;
            float radius = baseRange * supMult * envMult * wallMult * maskMult;
            return SimMath.Clamp(radius, SimMath.Min(minFloor, baseRange), baseRange * 1.15f);
        }
    }
}
