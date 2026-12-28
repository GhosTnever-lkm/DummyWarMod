using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Weapons;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Zero-GC runtime manager for clinical human physiology (ATLS hemorrhagic shock, BP/HR/SpO2,
    /// pneumothorax, spinal cord injury tiers, hand tendon grip loss, and field trauma medicine).
    /// Steps up to 128 soldiers in a single native Rust batch call (`NativeRustBridge.BatchStepPhysiology`)
    /// at ~6.5 Hz so 100+ active combatants add &lt; 0.02 ms/frame.
    /// </summary>
    public sealed class DeepPhysiologyRuntime : MonoBehaviour
    {
        public static DeepPhysiologyRuntime Instance { get; private set; }

        private const int MaxSlots = 128;
        private const float StepIntervalSec = 0.15f;

        private struct Slot
        {
            public bool Active;
            public int TargetId;
            public ArenaTarget Target;
            public HemodynamicsState State;
            public PhysiologyOutput Output;
            public bool WeaponDroppedForTendon;
            public bool SpinalCollapseApplied;
            public AnatomicalRegion LastBleedRegion;
            public bool LastBleedRight;
        }

        private readonly Slot[] slots = new Slot[MaxSlots];
        private readonly Dictionary<int, int> idToSlot = new Dictionary<int, int>(MaxSlots);
        private int activeCount;

        // Pre-allocated SoA buffers for zero-GC Rust batch physiology step
        private readonly float[] bufBloodMl = new float[MaxSlots];
        private readonly float[] bufBleedRate = new float[MaxSlots];
        private readonly float[] bufPneumoSev = new float[MaxSlots];
        private readonly byte[] bufChestSealed = new byte[MaxSlots];
        private readonly byte[] bufInfusionActive = new byte[MaxSlots];
        private readonly float[] bufPain01 = new float[MaxSlots];
        private readonly float[] bufSysBp = new float[MaxSlots];
        private readonly float[] bufHrBpm = new float[MaxSlots];
        private readonly float[] bufSpo2Pct = new float[MaxSlots];
        private readonly byte[] bufOutShock = new byte[MaxSlots];
        private readonly int[] bufSlotMap = new int[MaxSlots];

        private float nextStepAt;
        public int ActiveTrackedCount => activeCount;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            ClearAll();
            if (Instance == this) Instance = null;
        }

        private void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            ClearAll();
        }

        public void ClearAll()
        {
            for (int i = 0; i < MaxSlots; i++)
            {
                slots[i] = default;
            }
            idToSlot.Clear();
            activeCount = 0;
            nextStepAt = 0f;
        }

        private int GetOrCreateSlot(ArenaTarget target)
        {
            if (target == null) return -1;
            int id = target.GetInstanceID();
            if (idToSlot.TryGetValue(id, out int existing))
            {
                return existing;
            }

            // Find free slot
            int freeIdx = -1;
            for (int i = 0; i < MaxSlots; i++)
            {
                if (!slots[i].Active)
                {
                    freeIdx = i;
                    break;
                }
            }

            // Evict a dead or null slot if full
            if (freeIdx < 0)
            {
                for (int i = 0; i < MaxSlots; i++)
                {
                    ArenaTarget t = slots[i].Target;
                    if (t == null || t.Body == null || t.Body.Dead)
                    {
                        idToSlot.Remove(slots[i].TargetId);
                        freeIdx = i;
                        activeCount = Math.Max(0, activeCount - 1);
                        break;
                    }
                }
            }

            if (freeIdx < 0) return -1;

            HemodynamicsState healthy = HemodynamicsState.CreateHealthy();
            if (target.Vitals != null && target.Vitals.BloodLost > 0f)
            {
                healthy.BloodVolumeMl = Mathf.Clamp(HemodynamicsState.NormalBloodMl - target.Vitals.BloodLost, 0f, HemodynamicsState.NormalBloodMl);
            }

            slots[freeIdx] = new Slot
            {
                Active = true,
                TargetId = id,
                Target = target,
                State = healthy,
                Output = new PhysiologyOutput { MoveSpeedScale = 1f },
                WeaponDroppedForTendon = false,
                SpinalCollapseApplied = false,
                LastBleedRegion = AnatomicalRegion.Thigh,
                LastBleedRight = true
            };
            idToSlot[id] = freeIdx;
            activeCount++;
            return freeIdx;
        }

        public void HealTarget(ArenaTarget target)
        {
            if (target == null) return;
            int id = target.GetInstanceID();
            if (idToSlot.TryGetValue(id, out int idx) && slots[idx].Active)
            {
                slots[idx].State = HemodynamicsState.CreateHealthy();
                slots[idx].Output = new PhysiologyOutput { MoveSpeedScale = 1f };
                slots[idx].WeaponDroppedForTendon = false;
                slots[idx].SpinalCollapseApplied = false;
            }
        }

        public void RegisterBlastTrauma(ArenaTarget target, float bleedMlPerSec, bool pneumothorax, float painAdd)
        {
            if (target == null || PlayerSandboxController.IsProtectedPlayer(target)) return;
            int idx = GetOrCreateSlot(target);
            if (idx < 0) return;
            DeepPhysiologyModel.RegisterTrauma(
                ref slots[idx].State, AnatomicalRegion.Chest, true,
                bleedMlPerSec, pneumothorax, false, false, SpinalInjuryLevel.None, painAdd);
        }

        /// <summary>
        /// Registers anatomical bullet trauma into clinical hemodynamics, neurology, and respiration.
        /// </summary>
        public void RegisterBulletTrauma(
            ArenaTarget target,
            HitZone zone,
            AnatomicalOrgan organs,
            BoneFractureFlags bones,
            float energy,
            bool isRightSide)
        {
            if (target == null || zone == null) return;
            if (PlayerSandboxController.IsProtectedPlayer(target)) return;

            int idx = GetOrCreateSlot(target);
            if (idx < 0) return;

            AnatomicalRegion region = BodyDeformationSystem.MapRegion(zone.Region);
            float eScale = Mathf.Clamp(energy, 0.35f, 4.5f);

            // Calculate clinically grounded bleeding rate (ml/s)
            float bleedMl = 3.5f * eScale;
            if ((organs & (AnatomicalOrgan.Heart | AnatomicalOrgan.CarotidArtery | AnatomicalOrgan.Aorta | AnatomicalOrgan.VenaCava)) != 0)
                bleedMl += 52f;
            if ((organs & (AnatomicalOrgan.FemoralArtery | AnatomicalOrgan.SubclavianArtery | AnatomicalOrgan.IliacArtery)) != 0)
                bleedMl += 38f;
            if ((organs & (AnatomicalOrgan.Liver | AnatomicalOrgan.Spleen | AnatomicalOrgan.Kidneys)) != 0)
                bleedMl += 24f;
            if ((organs & AnatomicalOrgan.StomachGut) != 0)
                bleedMl += 12f;

            bool hitLung = (organs & (AnatomicalOrgan.LeftLung | AnatomicalOrgan.RightLung)) != 0;
            bool openFracture = DeepPhysiologyModel.IsLimbRegion(region)
                && (bones != BoneFractureFlags.None || energy >= 1.55f);
            bool severedHandTendon = (region == AnatomicalRegion.Hand || region == AnatomicalRegion.Forearm)
                && energy >= 0.75f;

            SpinalInjuryLevel spinal = SpinalInjuryLevel.None;
            if ((organs & AnatomicalOrgan.CervicalSpine) != 0)
            {
                spinal = energy >= 1.25f ? SpinalInjuryLevel.CervicalHigh_C1_C4 : SpinalInjuryLevel.CervicalLow_C5_C7;
            }
            else if ((organs & (AnatomicalOrgan.ThoracicSpine | AnatomicalOrgan.LumbarSpine)) != 0)
            {
                spinal = SpinalInjuryLevel.ThoracicLumbar_T1_L5;
            }

            float painSpike = Mathf.Clamp(0.18f + 0.14f * eScale + (openFracture ? 0.25f : 0f) + (hitLung ? 0.18f : 0f), 0.12f, 0.85f);

            ref Slot sl = ref slots[idx];
            DeepPhysiologyModel.RegisterTrauma(
                ref sl.State,
                region,
                isRightSide,
                bleedMl,
                hitLung,
                openFracture,
                severedHandTendon,
                spinal,
                painSpike);

            sl.LastBleedRegion = region;
            sl.LastBleedRight = isRightSide;

            // Immediate grip loss on severed right-hand tendon.
            // Symmetric player rule: players only drop weapon on severe right-hand/forearm shatter (energy >= 1.85 or open fracture),
            // otherwise weapon stays in hand with strong tremor and slower reload.
            bool isPlayer = target.Brain != null && target.Brain.PlayerControlled;
            bool allowDrop = !isPlayer || (isRightSide && (region == AnatomicalRegion.Hand || region == AnatomicalRegion.Forearm) && (energy >= 1.85f || openFracture));
            if (severedHandTendon && allowDrop && !sl.WeaponDroppedForTendon && target.Brain != null && target.Armed && target.Rifle != null)
            {
                sl.WeaponDroppedForTendon = true;
                Vector3 kick = (target.Body != null && target.Body.Chest != null ? target.Body.Chest.transform.right : Vector3.right) * 0.65f + Vector3.up * 0.25f;
                WeaponDropPickupSystem.DropWeaponToWorld(target.Brain, target.Rifle, kick);
                if (isPlayer)
                {
                    BattleDirector.Instance?.Notice?.Invoke("Сухожилия кисти перебиты — оружие выбито из рук!");
                }
            }
        }

        public bool TryGetState(ArenaTarget target, out HemodynamicsState state, out PhysiologyOutput output)
        {
            if (target != null && idToSlot.TryGetValue(target.GetInstanceID(), out int idx) && slots[idx].Active)
            {
                state = slots[idx].State;
                output = slots[idx].Output;
                return true;
            }
            state = HemodynamicsState.CreateHealthy();
            output = new PhysiologyOutput { MoveSpeedScale = 1f };
            return false;
        }

        public bool TryGetPlayerState(out HemodynamicsState state, out PhysiologyOutput output)
        {
            CombatBrain player = PlayerSandboxController.GetPlayer();
            if (player != null && player.Body != null)
            {
                return TryGetState(player.Body, out state, out output);
            }
            state = HemodynamicsState.CreateHealthy();
            output = new PhysiologyOutput { MoveSpeedScale = 1f };
            return false;
        }

        /// <summary>
        /// Applies a field medical treatment to the player-controlled soldier with realistic anatomical validation.
        /// </summary>
        public bool ApplyPlayerTreatment(FieldTreatmentKind kind, AnatomicalRegion region, bool isRightSide = true)
        {
            CombatBrain player = PlayerSandboxController.GetPlayer();
            if (player == null || player.Body == null) return false;

            int idx = GetOrCreateSlot(player.Body);
            if (idx < 0) return false;

            ref Slot sl = ref slots[idx];
            AnatomicalRegion effectiveRegion = region;
            if (kind == FieldTreatmentKind.Tourniquet && !DeepPhysiologyModel.IsLimbRegion(effectiveRegion))
            {
                // Auto-target last bleeding limb if player had a limb bleed; otherwise reject cleanly
                if (DeepPhysiologyModel.IsLimbRegion(sl.LastBleedRegion))
                {
                    effectiveRegion = sl.LastBleedRegion;
                    isRightSide = sl.LastBleedRight;
                }
            }

            bool ok = DeepPhysiologyModel.ApplyFieldTreatment(ref sl.State, kind, effectiveRegion, isRightSide);
            if (!ok)
            {
                if (kind == FieldTreatmentKind.Tourniquet)
                {
                    BattleDirector.Instance?.Notice?.Invoke("Жгут можно наложить ТОЛЬКО на конечность! Для торса/шеи используйте Тампонаду.");
                }
                else if (kind == FieldTreatmentKind.ChestSeal)
                {
                    BattleDirector.Instance?.Notice?.Invoke("Окклюзионный пластырь уже наложен или пневмоторакс отсутствует.");
                }
                return false;
            }

            // Mirror treatment into vanilla Vitals / WoundBleeding so both systems stay synchronized
            try
            {
                if (kind == FieldTreatmentKind.Tourniquet || kind == FieldTreatmentKind.HemostaticPacking)
                {
                    if (TacticalReflectionCache.TargetBleedingRef != null)
                    {
                        WoundBleeding wb = TacticalReflectionCache.TargetBleedingRef(player.Body);
                        if (wb != null && sl.State.LimbBleedMlPerSec < 1f && sl.State.TorsoBleedMlPerSec < 2f)
                        {
                            wb.ResetWounds();
                        }
                    }
                }
                else if (kind == FieldTreatmentKind.Analgesic)
                {
                    player.Body.Inject(0.6f);
                }
                else if (kind == FieldTreatmentKind.SalineInfusion)
                {
                    player.Body.Inject(0.45f);
                }
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("DeepPhysiologyRuntime.ApplyPlayerTreatment", ex);
            }

            string msg;
            switch (kind)
            {
                case FieldTreatmentKind.Tourniquet:
                    msg = "Наложен турникет (жгут) — артериальное кровотечение конечности остановлено!";
                    break;
                case FieldTreatmentKind.HemostaticPacking:
                    msg = "Гемостатическая тампонада выполнена — глубокое кровотечение снижено на 75%!";
                    break;
                case FieldTreatmentKind.ChestSeal:
                    msg = "Наложен окклюзионный пластырь (Chest Seal) — пневмоторакс разгерметизирован, SpO2 восстанавливается!";
                    break;
                case FieldTreatmentKind.Splint:
                    msg = "Наложена жёсткая шина — открытый перелом зафиксирован, боль снижена!";
                    break;
                case FieldTreatmentKind.Analgesic:
                    msg = "Введён обезболивающий (морфин/кетамин) — тремор рук и болевой шок подавлены!";
                    break;
                case FieldTreatmentKind.SalineInfusion:
                    msg = "Запущена инфузия физраствора (IV) — объём крови и АД восстанавливаются!";
                    break;
                default:
                    msg = "Полевая медицинская помощь оказана.";
                    break;
            }
            BattleDirector.Instance?.Notice?.Invoke(msg);
            return true;
        }

        private void Update()
        {
            if (activeCount <= 0) return;
            float now = Time.time;
            if (now < nextStepAt) return;
            float dt = nextStepAt <= 0f ? StepIntervalSec : Mathf.Clamp(now - (nextStepAt - StepIntervalSec), 0.05f, 0.50f);
            nextStepAt = now + StepIntervalSec;

            TickBatch(dt);
        }

        private void TickBatch(float dt)
        {
            int count = 0;

            for (int i = 0; i < MaxSlots; i++)
            {
                if (!slots[i].Active) continue;
                ArenaTarget t = slots[i].Target;
                if (t == null || t.Body == null || t.Body.Dead)
                {
                    idToSlot.Remove(slots[i].TargetId);
                    slots[i] = default;
                    activeCount = Math.Max(0, activeCount - 1);
                    continue;
                }

                if (PlayerSandboxController.IsProtectedPlayer(t))
                {
                    slots[i].State = HemodynamicsState.CreateHealthy();
                    slots[i].Output = new PhysiologyOutput { MoveSpeedScale = 1f };
                    continue;
                }

                ref HemodynamicsState s = ref slots[i].State;

                // Advance local timers & clotting before native hemodynamic step
                bool infusing = s.InfusionRemainingSec > 0f;
                if (infusing) s.InfusionRemainingSec = Math.Max(0f, s.InfusionRemainingSec - dt);

                if (s.AnalgesicRemainingSec > 0f)
                {
                    s.AnalgesicRemainingSec = Math.Max(0f, s.AnalgesicRemainingSec - dt);
                    s.PainLevel01 = Math.Max(0f, s.PainLevel01 - 0.08f * dt);
                }
                else
                {
                    s.PainLevel01 = Math.Max(0f, s.PainLevel01 - 0.015f * dt);
                }

                if (s.LimbBleedMlPerSec > 0f && s.LimbBleedMlPerSec < 2.2f)
                    s.LimbBleedMlPerSec = Math.Max(0f, s.LimbBleedMlPerSec - 0.12f * dt);

                if (s.PneumothoraxSeverity01 > 0.05f && !s.ChestSealApplied)
                    s.PneumothoraxSeverity01 = Math.Min(1f, s.PneumothoraxSeverity01 + 0.018f * dt);

                if (s.SpinalLevel == SpinalInjuryLevel.CervicalHigh_C1_C4)
                    s.SpO2Percent = Mathf.Clamp(s.SpO2Percent - 18f * dt, 0f, 100f);

                // Pack SoA arrays for Rust batch step
                bufBloodMl[count] = s.BloodVolumeMl;
                bufBleedRate[count] = s.LimbBleedMlPerSec + s.TorsoBleedMlPerSec;
                bufPneumoSev[count] = s.PneumothoraxSeverity01;
                bufChestSealed[count] = (byte)(s.ChestSealApplied ? 1 : 0);
                bufInfusionActive[count] = (byte)(infusing ? 1 : 0);
                bufPain01[count] = s.PainLevel01;
                bufSysBp[count] = s.SystolicBp;
                bufHrBpm[count] = s.HeartRateBpm;
                bufSpo2Pct[count] = s.SpO2Percent;
                bufSlotMap[count] = i;
                count++;
            }

            if (count <= 0) return;

            // Single native Rust AVX2/SIMD-friendly call for all active combatants!
            NativeRustBridge.BatchStepPhysiology(
                bufBloodMl,
                bufBleedRate,
                bufPneumoSev,
                bufChestSealed,
                bufInfusionActive,
                bufPain01,
                bufSysBp,
                bufHrBpm,
                bufSpo2Pct,
                bufOutShock,
                count,
                dt);

            // Unpack & apply neurological/clinical consequences
            for (int k = 0; k < count; k++)
            {
                int slotIdx = bufSlotMap[k];
                ref Slot sl = ref slots[slotIdx];
                ref HemodynamicsState s = ref sl.State;

                s.BloodVolumeMl = bufBloodMl[k];
                s.SystolicBp = bufSysBp[k];
                s.DiastolicBp = Mathf.Clamp(s.SystolicBp * 0.65f, 0f, 100f);
                s.HeartRateBpm = bufHrBpm[k];
                s.SpO2Percent = bufSpo2Pct[k];
                s.Shock = (ShockStage)bufOutShock[k];

                float lossFrac = Mathf.Clamp01(1f - (s.BloodVolumeMl / HemodynamicsState.NormalBloodMl));
                float o2Penalty = Mathf.Clamp01((92f - s.SpO2Percent) / 45f);

                float targetConsc = 1f;
                if (s.SpinalLevel == SpinalInjuryLevel.CervicalHigh_C1_C4) targetConsc = 0f;
                else
                {
                    if (s.SystolicBp < 78f) targetConsc -= Mathf.Clamp01((78f - s.SystolicBp) / 42f);
                    if (s.SpO2Percent < 82f) targetConsc -= Mathf.Clamp01((82f - s.SpO2Percent) / 30f);
                    targetConsc = Mathf.Clamp01(targetConsc);
                }
                s.Consciousness01 = Mathf.MoveTowards(s.Consciousness01, targetConsc, 0.38f * dt);

                bool fatal = s.BloodVolumeMl <= 2200f
                    || s.SpO2Percent <= 42f
                    || s.SpinalLevel == SpinalInjuryLevel.CervicalHigh_C1_C4;
                bool unconscious = fatal || s.Consciousness01 < 0.25f;

                float effectivePain = s.AnalgesicRemainingSec > 0f ? s.PainLevel01 * 0.30f : s.PainLevel01;
                float tremorDeg = effectivePain * 2.4f + ((int)s.Shock) * 0.85f + o2Penalty * 1.6f;
                float speedScale = 1f - ((int)s.Shock) * 0.14f - o2Penalty * 0.35f - effectivePain * 0.15f;
                if ((s.OpenFractureMask & (LimbMask.LeftLeg | LimbMask.RightLeg)) != 0)
                {
                    bool splinted = ((s.OpenFractureMask & s.SplintMask) & (LimbMask.LeftLeg | LimbMask.RightLeg)) != 0;
                    speedScale *= splinted ? 0.58f : 0.22f;
                }
                speedScale = Mathf.Clamp(speedScale, 0.12f, 1f);
                float tunnel = Mathf.Clamp01(lossFrac * 1.45f + o2Penalty * 0.75f + (1f - s.Consciousness01) * 0.65f);

                sl.Output = new PhysiologyOutput
                {
                    Shock = s.Shock,
                    AimTremorDeg = tremorDeg,
                    MoveSpeedScale = speedScale,
                    VisionTunnel01 = tunnel,
                    IsUnconscious = unconscious,
                    IsFatal = fatal,
                    LegsParalyzed = s.SpinalLevel != SpinalInjuryLevel.None,
                    ArmsParalyzed = s.SpinalLevel >= SpinalInjuryLevel.CervicalLow_C5_C7,
                    MustDropWeapon = s.HandTendonSeveredRight || s.SpinalLevel >= SpinalInjuryLevel.CervicalLow_C5_C7 || unconscious
                };

                ArenaTarget t = sl.Target;
                if (t == null || t.Body == null || t.Body.Dead) continue;

                // Synchronize blood volume with vanilla Vitals
                if (t.Vitals != null && s.InfusionRemainingSec <= 0f)
                {
                    float desiredLost = HemodynamicsState.NormalBloodMl - s.BloodVolumeMl;
                    float delta = desiredLost - t.Vitals.BloodLost;
                    if (delta > 0.5f)
                    {
                        t.Vitals.Bleed(Mathf.Min(delta, 45f * dt));
                    }
                }

                // Enforce unconscious/spinal weapon drop
                if (sl.Output.MustDropWeapon && !sl.WeaponDroppedForTendon && t.Brain != null && t.Armed && t.Rifle != null && !t.Brain.PlayerControlled)
                {
                    sl.WeaponDroppedForTendon = true;
                    WeaponDropPickupSystem.DropWeaponToWorld(t.Brain, t.Rifle, Vector3.up * 0.2f);
                }

                // Enforce fatal shock / hypoxia / high cervical arrest
                if (fatal && !sl.SpinalCollapseApplied)
                {
                    sl.SpinalCollapseApplied = true;
                    if (TacticalReflectionCache.TargetDie != null)
                    {
                        try
                        {
                            DeathCause cause = s.SpinalLevel == SpinalInjuryLevel.CervicalHigh_C1_C4
                                ? DeathCause.Brain
                                : (s.SpO2Percent <= 42f ? DeathCause.Hypoxia : DeathCause.BloodLoss);
                            TacticalReflectionCache.TargetDie(t, cause);
                        }
                        catch (Exception ex)
                        {
                            ModDiagnostics.LogCaught("DeepPhysiologyRuntime.FatalCollapse", ex);
                        }
                    }
                }
            }
        }
    }
}
