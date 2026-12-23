using System;

namespace DummyWarMod.Simulation
{
    public enum CivilianKind
    {
        Man = 0,
        Woman = 1,
        Child = 2,
        Elderly = 3
    }

    public enum CivilianPersonality
    {
        Panicked = 0,        // Drops everything and flees wildly from gunfire
        ProtectiveParent = 1,// Prioritizes shielding and guiding nearby children to safety
        BraveHelper = 2,     // Stays calmer, helps elderly or injured civilians get to shelter
        FrozenInShock = 3,   // Freezes, crouches/kneels covering ears & head when shooting erupts
        CautiousEvacuee = 4, // Moves briskly and methodically from cover to cover away from danger
        CuriousBystander = 5 // Hesitates briefly looking at noise before fleeing to shelter
    }

    public enum CivilianAiState
    {
        CalmWander = 0,
        AlertLook = 1,
        FleeToCover = 2,
        ShelterCower = 3,
        ProtectChild = 4,
        FollowParent = 5,
        HelpElderlyOrWounded = 6,
        FrozenShock = 7,
        HandsUpYield = 8,
        WoundedCrawl = 9
    }

    public struct CivilianProfile
    {
        public CivilianKind Kind;
        public CivilianPersonality Personality;
        public string DisplayNameRu;
        public float BodyScale;      // 1.0 Man, 0.95 Woman, 0.68 Child, 0.93 Elderly
        public float WalkSpeed;
        public float RunSpeed;
        public float MaxStamina;     // Elderly tire faster; children nimble
        public float PanicSensitivity;
        public float Empathy;
        public float HunchBase;      // Elderly slight natural hunch
        public int OutfitVariant;    // 0..5 deterministic palette/style
    }

    public struct CivilianStepInput
    {
        public float Dt;
        public float NearestGunshotDist;    // 999 if none recently
        public float TimeSinceGunshot;
        public float NearestSoldierDist;
        public bool SoldierAimingClose;
        public bool HasCoverNearby;
        public bool InCover;
        public bool HasChildNearby;
        public bool ChildExposedNearby;     // Nearby child is still outside cover and needs rescue
        public bool HasParentNearby;
        public bool HasNeedyCivilianNearby; // Elderly or wounded civilian exposed
        public float InjurySeverity;        // 0..1
    }

    public struct CivilianStepOutput
    {
        public CivilianAiState State;
        public float MoveSpeed;
        public float Crouch01;
        public float Hunch01;
        public bool CoverHeadOrEars;
        public bool HandsUp;
        public float Fear01;
        public float Stamina01;
    }

    public struct CivilianCoverCandidate
    {
        public float DistanceMeters;
        public float ThreatDistanceMeters;
        public float CoverQuality01;
        public bool BlocksLineOfFire;
        public bool IsCrowded;
        public bool IsInteriorShelter;
    }

    /// <summary>
    /// Pure simulation model for realistic civilians (Men, Women, Children, Elderly) with distinct
    /// physical proportions, personalities, stamina, parent-child protection, elderly sheltering, and panic.
    /// </summary>
    public sealed class CivilianModel
    {
        public CivilianProfile Profile { get; private set; }
        public CivilianAiState State { get; private set; } = CivilianAiState.CalmWander;
        public float Fear { get; private set; }
        public float Stamina { get; private set; } = 1f;
        public float ShockTimer { get; private set; }
        public float ShockCooldown { get; private set; }
        public float HesitateTimer { get; private set; }

        private static readonly string[] ManNames = { "Алексей", "Дмитрий", "Сергей", "Иван", "Андрей", "Михаил" };
        private static readonly string[] WomanNames = { "Елена", "Ольга", "Анна", "Мария", "Наталья", "Ирина" };
        private static readonly string[] ChildNames = { "Максим (реб.)", "София (реб.)", "Артём (реб.)", "Даша (реб.)", "Кирилл (реб.)", "Алиса (реб.)" };
        private static readonly string[] ElderlyNames = { "Николай Петрович", "Галина Ивановна", "Виктор Семёнович", "Тамара Васильевна", "Борис Фёдорович", "Нина Павловна" };

        public CivilianModel(CivilianProfile profile)
        {
            Profile = profile;
            Stamina = 1f;
        }

        public static CivilianProfile GenerateProfile(int seed, CivilianKind kind)
        {
            uint h = (uint)(seed * 1664525 + 1013904223);
            h ^= h >> 13;
            h *= 0x5bd1e995u;
            h ^= h >> 15;

            int bucket = (int)(h % 100u);
            int nameIdx = (int)((h >> 8) % 6u);
            int outfit = (int)((h >> 16) % 6u);

            CivilianPersonality pers;
            if (kind == CivilianKind.Child)
            {
                pers = bucket < 50 ? CivilianPersonality.Panicked
                    : (bucket < 78 ? CivilianPersonality.FrozenInShock : CivilianPersonality.CuriousBystander);
            }
            else if (kind == CivilianKind.Elderly)
            {
                pers = bucket < 40 ? CivilianPersonality.FrozenInShock
                    : (bucket < 78 ? CivilianPersonality.CautiousEvacuee : CivilianPersonality.Panicked);
            }
            else if (kind == CivilianKind.Woman)
            {
                pers = bucket < 36 ? CivilianPersonality.ProtectiveParent
                    : (bucket < 62 ? CivilianPersonality.CautiousEvacuee
                    : (bucket < 80 ? CivilianPersonality.Panicked
                    : (bucket < 92 ? CivilianPersonality.BraveHelper : CivilianPersonality.FrozenInShock)));
            }
            else // Man
            {
                pers = bucket < 28 ? CivilianPersonality.CautiousEvacuee
                    : (bucket < 52 ? CivilianPersonality.BraveHelper
                    : (bucket < 72 ? CivilianPersonality.ProtectiveParent
                    : (bucket < 86 ? CivilianPersonality.Panicked : CivilianPersonality.CuriousBystander)));
            }

            switch (kind)
            {
                case CivilianKind.Woman:
                    return new CivilianProfile
                    {
                        Kind = kind,
                        Personality = pers,
                        DisplayNameRu = WomanNames[nameIdx],
                        BodyScale = 0.94f,
                        WalkSpeed = 1.18f,
                        RunSpeed = 2.35f,
                        MaxStamina = 0.92f,
                        PanicSensitivity = pers == CivilianPersonality.Panicked ? 1.25f : 0.95f,
                        Empathy = pers == CivilianPersonality.ProtectiveParent || pers == CivilianPersonality.BraveHelper ? 0.92f : 0.65f,
                        HunchBase = 0.0f,
                        OutfitVariant = outfit
                    };

                case CivilianKind.Child:
                    return new CivilianProfile
                    {
                        Kind = kind,
                        Personality = pers,
                        DisplayNameRu = ChildNames[nameIdx],
                        BodyScale = 0.68f,
                        WalkSpeed = 1.12f,
                        RunSpeed = 2.55f,
                        MaxStamina = 0.85f,
                        PanicSensitivity = 1.35f,
                        Empathy = 0.50f,
                        HunchBase = 0.0f,
                        OutfitVariant = outfit
                    };

                case CivilianKind.Elderly:
                    return new CivilianProfile
                    {
                        Kind = kind,
                        Personality = pers,
                        DisplayNameRu = ElderlyNames[nameIdx],
                        BodyScale = 0.92f,
                        WalkSpeed = 0.78f,
                        RunSpeed = 1.32f,
                        MaxStamina = 0.45f,
                        PanicSensitivity = 1.10f,
                        Empathy = 0.75f,
                        HunchBase = 0.36f,
                        OutfitVariant = outfit
                    };

                default: // Man
                    return new CivilianProfile
                    {
                        Kind = CivilianKind.Man,
                        Personality = pers,
                        DisplayNameRu = ManNames[nameIdx],
                        BodyScale = 1.0f,
                        WalkSpeed = 1.25f,
                        RunSpeed = 2.55f,
                        MaxStamina = 1.0f,
                        PanicSensitivity = pers == CivilianPersonality.Panicked ? 1.15f : 0.80f,
                        Empathy = pers == CivilianPersonality.BraveHelper ? 0.90f : 0.58f,
                        HunchBase = 0.0f,
                        OutfitVariant = outfit
                    };
            }
        }

        public static string KindNameRu(CivilianKind kind)
        {
            switch (kind)
            {
                case CivilianKind.Woman: return "Женщина";
                case CivilianKind.Child: return "Ребёнок";
                case CivilianKind.Elderly: return "Старик";
                default: return "Мужчина";
            }
        }

        public static string PersonalityNameRu(CivilianPersonality p)
        {
            switch (p)
            {
                case CivilianPersonality.Panicked: return "Паникёр";
                case CivilianPersonality.ProtectiveParent: return "Защищает детей";
                case CivilianPersonality.BraveHelper: return "Помогает людям";
                case CivilianPersonality.FrozenInShock: return "Впадает в ступор";
                case CivilianPersonality.CuriousBystander: return "Растерянный";
                default: return "Осторожный";
            }
        }

        public void OnGunshotOrBlast(float distanceMeters, float intensity = 1f)
        {
            if (float.IsNaN(distanceMeters) || float.IsInfinity(distanceMeters) || distanceMeters < 0f || distanceMeters > 85f) return;
            if (float.IsNaN(intensity) || float.IsInfinity(intensity) || intensity <= 0f) return;

            float prox = SimMath.Clamp01(1f - distanceMeters / 85f);
            float gain = prox * intensity * Profile.PanicSensitivity * 0.85f;
            Fear = SimMath.Clamp01(Fear + gain);

            bool closeHeavyBlast = distanceMeters < 12f && intensity >= 1.4f;
            if (Profile.Personality == CivilianPersonality.FrozenInShock
                && Fear > 0.45f
                && ShockTimer <= 0f
                && (ShockCooldown <= 0f || closeHeavyBlast))
            {
                ShockTimer = 3.2f + prox * 2.5f;
                ShockCooldown = 24f;
            }
            else if (Profile.Personality == CivilianPersonality.CuriousBystander
                && State == CivilianAiState.CalmWander
                && HesitateTimer <= 0f)
            {
                HesitateTimer = 1.2f;
            }
        }

        public CivilianStepOutput Step(in CivilianStepInput inp)
        {
            float dt = (float.IsNaN(inp.Dt) || float.IsInfinity(inp.Dt)) ? 0f : Math.Max(0f, inp.Dt);
            float gunDist = (float.IsNaN(inp.NearestGunshotDist) || float.IsInfinity(inp.NearestGunshotDist) || inp.NearestGunshotDist < 0f)
                ? 999f : inp.NearestGunshotDist;
            float timeSinceShot = (float.IsNaN(inp.TimeSinceGunshot) || float.IsInfinity(inp.TimeSinceGunshot))
                ? 999f : Math.Max(0f, inp.TimeSinceGunshot);
            float soldierDist = (float.IsNaN(inp.NearestSoldierDist) || float.IsInfinity(inp.NearestSoldierDist) || inp.NearestSoldierDist < 0f)
                ? 999f : inp.NearestSoldierDist;
            float injury = (float.IsNaN(inp.InjurySeverity) || float.IsInfinity(inp.InjurySeverity))
                ? 0f : SimMath.Clamp01(inp.InjurySeverity);

            if (timeSinceShot > 5f && soldierDist > 18f)
            {
                Fear = Math.Max(0f, Fear - dt * 0.07f);
            }
            else if (timeSinceShot > 12f && !inp.SoldierAimingClose)
            {
                Fear = Math.Max(0f, Fear - dt * 0.03f);
            }
            if (gunDist < 45f && timeSinceShot < 1.5f)
            {
                Fear = SimMath.Clamp01(Math.Max(Fear, (1f - gunDist / 45f) * Profile.PanicSensitivity));
            }
            if (ShockTimer > 0f) ShockTimer = Math.Max(0f, ShockTimer - dt);
            else if (ShockCooldown > 0f) ShockCooldown = Math.Max(0f, ShockCooldown - dt);
            if (HesitateTimer > 0f) HesitateTimer = Math.Max(0f, HesitateTimer - dt);

            var outp = new CivilianStepOutput
            {
                Fear01 = Fear,
                Stamina01 = Stamina,
                Hunch01 = Profile.HunchBase
            };

            // 1. Injured civilian -> crawls/stumbles to cover, then stays hunkered once inside cover
            if (injury > 0.35f)
            {
                State = CivilianAiState.WoundedCrawl;
                outp.State = State;
                if (inp.InCover)
                {
                    Stamina = Math.Min(1f, Stamina + dt * 0.06f);
                    outp.MoveSpeed = 0f;
                    outp.Crouch01 = 1.0f;
                    outp.Hunch01 = 0.95f;
                    outp.CoverHeadOrEars = Fear > 0.55f;
                    outp.Stamina01 = Stamina;
                }
                else
                {
                    outp.MoveSpeed = Profile.WalkSpeed * 0.45f;
                    outp.Crouch01 = 0.9f;
                    outp.Hunch01 = 0.92f;
                    outp.CoverHeadOrEars = false;
                }
                return outp;
            }

            // 2. Armed soldier right in front aiming at civilian -> raise hands in fear!
            if (inp.SoldierAimingClose && soldierDist < 10f)
            {
                State = CivilianAiState.HandsUpYield;
                Fear = Math.Max(Fear, 0.78f);
                outp.State = State;
                outp.MoveSpeed = 0f;
                outp.Crouch01 = Profile.Kind == CivilianKind.Child || Profile.Kind == CivilianKind.Elderly ? 0.45f : 0.1f;
                outp.Hunch01 = Math.Max(Profile.HunchBase, 0.25f);
                outp.HandsUp = true;
                outp.Fear01 = Fear;
                return outp;
            }

            // 3. Frozen in shock
            if (ShockTimer > 0f && !inp.InCover)
            {
                State = CivilianAiState.FrozenShock;
                outp.State = State;
                outp.MoveSpeed = 0f;
                outp.Crouch01 = 0.95f;
                outp.Hunch01 = 0.90f;
                outp.CoverHeadOrEars = true;
                return outp;
            }

            // 4. Child follows nearby parent tightly when scared
            if (Profile.Kind == CivilianKind.Child && Fear > 0.25f && inp.HasParentNearby)
            {
                if (inp.InCover) Stamina = Math.Min(1f, Stamina + dt * 0.14f);
                State = inp.InCover ? CivilianAiState.ShelterCower : CivilianAiState.FollowParent;
                outp.State = State;
                outp.MoveSpeed = inp.InCover ? 0f : ComputeSpeed(true, dt);
                outp.Crouch01 = inp.InCover ? 0.95f : 0.25f;
                outp.Hunch01 = inp.InCover ? 0.85f : 0.35f;
                outp.CoverHeadOrEars = inp.InCover || Fear > 0.65f;
                outp.Stamina01 = Stamina;
                return outp;
            }

            // 5. Protective Parent rushes to shield/lead nearby child (leaves cover if child is still exposed!)
            if (Profile.Personality == CivilianPersonality.ProtectiveParent && Fear > 0.28f && inp.HasChildNearby)
            {
                bool stayInCover = inp.InCover && !inp.ChildExposedNearby;
                if (stayInCover) Stamina = Math.Min(1f, Stamina + dt * 0.14f);
                State = stayInCover ? CivilianAiState.ShelterCower : CivilianAiState.ProtectChild;
                outp.State = State;
                outp.MoveSpeed = stayInCover ? 0f : ComputeSpeed(true, dt);
                outp.Crouch01 = stayInCover ? 0.90f : 0.30f;
                outp.Hunch01 = stayInCover ? 0.85f : 0.45f;
                outp.CoverHeadOrEars = stayInCover;
                outp.Stamina01 = Stamina;
                return outp;
            }

            // 6. Brave Helper escorts elderly/wounded exposed civilian to cover
            if (Profile.Personality == CivilianPersonality.BraveHelper && Fear > 0.25f && inp.HasNeedyCivilianNearby && !inp.InCover)
            {
                State = CivilianAiState.HelpElderlyOrWounded;
                outp.State = State;
                outp.MoveSpeed = ComputeSpeed(true, dt) * 0.88f;
                outp.Crouch01 = 0.25f;
                outp.Hunch01 = 0.45f;
                outp.Stamina01 = Stamina;
                return outp;
            }

            // 7. Scared & in danger -> flee to cover or cower inside cover
            if (Fear > 0.30f)
            {
                if (HesitateTimer > 0f)
                {
                    State = CivilianAiState.AlertLook;
                    outp.State = State;
                    outp.MoveSpeed = 0f;
                    outp.Crouch01 = 0.25f;
                    outp.Hunch01 = Math.Max(Profile.HunchBase, 0.25f);
                    return outp;
                }

                if (inp.InCover)
                {
                    State = CivilianAiState.ShelterCower;
                    Stamina = Math.Min(1f, Stamina + dt * 0.14f);
                    outp.State = State;
                    outp.MoveSpeed = 0f;
                    outp.Crouch01 = 1.0f;
                    outp.Hunch01 = 0.90f;
                    outp.CoverHeadOrEars = Fear > 0.50f;
                    outp.Stamina01 = Stamina;
                    return outp;
                }

                State = CivilianAiState.FleeToCover;
                outp.State = State;
                outp.MoveSpeed = ComputeSpeed(true, dt);
                outp.Crouch01 = Fear > 0.72f ? 0.40f : 0.15f;
                outp.Hunch01 = Math.Max(Profile.HunchBase, 0.55f);
                outp.CoverHeadOrEars = Fear > 0.78f;
                outp.Stamina01 = Stamina;
                return outp;
            }

            // 8. Calm everyday strolling
            State = CivilianAiState.CalmWander;
            Stamina = Math.Min(1f, Stamina + dt * 0.20f);
            outp.State = State;
            outp.MoveSpeed = Profile.WalkSpeed;
            outp.Crouch01 = 0f;
            outp.Hunch01 = Profile.HunchBase;
            outp.Stamina01 = Stamina;
            return outp;
        }

        public static float ScoreCoverCandidate(in CivilianCoverCandidate candidate, float fear01, CivilianKind kind)
        {
            if (float.IsNaN(candidate.DistanceMeters) || float.IsInfinity(candidate.DistanceMeters) || candidate.DistanceMeters < 0f) return float.NegativeInfinity;
            if (float.IsNaN(candidate.ThreatDistanceMeters) || float.IsInfinity(candidate.ThreatDistanceMeters) || candidate.ThreatDistanceMeters < 0f) return float.NegativeInfinity;
            float fear = (float.IsNaN(fear01) || float.IsInfinity(fear01)) ? 0.5f : SimMath.Clamp01(fear01);
            float quality = (float.IsNaN(candidate.CoverQuality01) || float.IsInfinity(candidate.CoverQuality01)) ? 0f : SimMath.Clamp01(candidate.CoverQuality01);
            float dist = SimMath.Clamp(candidate.DistanceMeters, 0f, 120f);
            float threatDist = SimMath.Clamp(candidate.ThreatDistanceMeters, 0f, 120f);
            float score = quality * (1.25f + fear * 0.45f) + (candidate.BlocksLineOfFire ? (1.15f + fear * 0.35f) : -0.65f);
            if (candidate.IsInteriorShelter) score += ((kind == CivilianKind.Child || kind == CivilianKind.Elderly) ? 0.85f : 0.48f) + fear * 0.20f;
            score += SimMath.Clamp01(threatDist / 35f) * 1.10f;
            if (threatDist < 8f) score -= 1.35f;
            else if (threatDist < 14f) score -= 0.55f;
            score -= dist * (kind == CivilianKind.Elderly ? 0.060f : 0.036f);
            if (candidate.IsCrowded) score -= 0.50f;
            return score;
        }

        public static int SelectBestSafeCover(CivilianCoverCandidate[] candidates, float fear01, CivilianKind kind, out float bestScore)
        {
            bestScore = float.NegativeInfinity;
            if (candidates == null || candidates.Length == 0) return -1;
            int bestIdx = -1;
            for (int i = 0; i < candidates.Length; i++)
            {
                float sc = ScoreCoverCandidate(in candidates[i], fear01, kind);
                if (float.IsNaN(sc) || float.IsInfinity(sc)) continue;
                if (bestIdx < 0 || sc > bestScore) { bestScore = sc; bestIdx = i; }
            }
            return bestIdx;
        }

        private float ComputeSpeed(bool sprinting, float dt)
        {
            if (!sprinting) return Profile.WalkSpeed;
            float drain = (1f / Math.Max(0.2f, Profile.MaxStamina)) * 0.08f;
            Stamina = Math.Max(0f, Stamina - drain * dt);
            float fatigueFactor = SimMath.Lerp(0.55f, 1.0f, SimMath.Clamp01(Stamina * 2.5f));
            return Profile.RunSpeed * fatigueFactor;
        }

        /// <summary>
        /// Scores a candidate cover point for a fleeing civilian during a firefight:
        /// favors short travel distance, strong threat separation, and solid LOS blocking,
        /// with extra distance sensitivity for children and elderly civilians.
        /// Full NaN/Infinity safety: invalid candidates return -1f.
        /// </summary>
        public static float EvaluateSafeCoverScore(
            float distToCoverM,
            float threatDistToCoverM,
            bool blocksThreatLos,
            float fear01,
            bool isChildOrElderly)
        {
            if (float.IsNaN(distToCoverM) || float.IsInfinity(distToCoverM) || distToCoverM < 0f
                || float.IsNaN(threatDistToCoverM) || float.IsInfinity(threatDistToCoverM) || threatDistToCoverM < 0f)
            {
                return -1f;
            }

            float safeFear = (float.IsNaN(fear01) || float.IsInfinity(fear01)) ? 0.5f : SimMath.Clamp01(fear01);
            float maxSearchM = isChildOrElderly ? 18.0f : 28.0f;
            if (distToCoverM > maxSearchM) return -1f;

            float distScore = SimMath.Clamp01(1f - distToCoverM / maxSearchM);
            float threatSafety = SimMath.Clamp01(threatDistToCoverM / 22.0f);
            float losBonus = blocksThreatLos ? 0.45f : 0.0f;

            float distWeight = isChildOrElderly ? 0.52f : SimMath.Lerp(0.45f, 0.32f, safeFear);
            float safetyWeight = SimMath.Lerp(0.35f, 0.52f, safeFear);

            return distScore * distWeight + threatSafety * safetyWeight + losBonus;
        }
    }
}
