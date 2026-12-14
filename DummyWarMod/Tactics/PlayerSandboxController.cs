using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Civilians;
using DummyWarMod.Simulation;
using DummyWarMod.Weapons;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Player Sandbox & Cheat/Arsenal Controller accessed from the F7 (ModConfig.WorkbenchKey) Menu:
    /// - God Mode (invincibility for the player-controlled soldier)
    /// - Infinite Ammo (auto-refills magazine & reserve)
    /// - Full Heal (resets Physiology, WoundBleeding, trauma, broken bones, pain, suppression, neck wounds)
    /// - Give ANY of the 16 weapons in WeaponCatalog, grenades (MK2/F-1/RGD-5/RGO), and full medical supplies
    /// - Quick test spawning (ally, enemy, surrendered prisoner, or vengeful witness enemy) right in front of the player!
    /// </summary>
    public sealed class PlayerSandboxController : MonoBehaviour
    {
        public static PlayerSandboxController Instance { get; private set; }

        public static bool GodModeEnabled;
        public static bool InfiniteAmmoEnabled;
        public static bool FreezeAllExceptPlayer;
        public static bool DisableBotAI;
        public static string SelectedGrenadeId = "f1";
        public static string SelectedPresetId = "cqb";
        public const int MaxSquadEquipCount = 6;
        public const int MaxActiveAiFlashlights = 2;

        private static readonly List<CombatBrain> squadEquipScratch = new List<CombatBrain>(32);
        private static readonly List<Rigidbody> freezeRbScratch = new List<Rigidbody>(32);
        private static readonly HashSet<Rigidbody> frozenBodies = new HashSet<Rigidbody>();
        private static float nextFreezeSweepAt;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
        }

        private void OnDestroy()
        {
            UnfreezeAllTracked();
            if (Instance == this) Instance = null;
        }

        public static void SetFreezeAllExceptPlayer(bool enable)
        {
            FreezeAllExceptPlayer = enable;
            if (!enable)
            {
                UnfreezeAllTracked();
                BattleDirector.Instance?.Notice?.Invoke("Заморозка снята — все персонажи снова активны");
            }
            else
            {
                ApplyFreezeSweep();
                BattleDirector.Instance?.Notice?.Invoke("ВСЕ персонажи кроме вас ЗАМОРОЖЕНЫ! (Игрок свободно двигается и стреляет)");
            }
        }

        public static void SetDisableBotAI(bool enable)
        {
            DisableBotAI = enable;
            if (enable)
            {
                var all = CombatBrain.All;
                for (int i = 0; i < all.Count; i++)
                {
                    CombatBrain b = all[i];
                    if (b == null || b.PlayerControlled || b.Body == null) continue;
                    CombatOrders o = b.Body.Orders;
                    o.Move = false;
                    o.Active = false;
                    o.Reach = false;
                    b.Body.Orders = o;
                }
                BattleDirector.Instance?.Notice?.Invoke("ИИ ботов ВЫКЛЮЧЕН — боты работают как живые физические куклы!");
            }
            else
            {
                BattleDirector.Instance?.Notice?.Invoke("ИИ ботов ВКЛЮЧЕН — боты вернулись в бой");
            }
        }

        private static void ApplyFreezeSweep()
        {
            CombatBrain player = GetPlayer();
            var all = CombatBrain.All;
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain b = all[i];
                if (b == null || b == player || b.PlayerControlled) continue;
                if (b.Body != null)
                {
                    CombatOrders o = b.Body.Orders;
                    o.Move = false;
                    o.Active = false;
                    o.Reach = false;
                    b.Body.Orders = o;
                }
                freezeRbScratch.Clear();
                b.GetComponentsInChildren(false, freezeRbScratch);
                for (int r = 0; r < freezeRbScratch.Count; r++)
                {
                    Rigidbody rb = freezeRbScratch[r];
                    if (rb == null) continue;
                    if (!rb.isKinematic)
                    {
                        rb.velocity = Vector3.zero;
                        rb.angularVelocity = Vector3.zero;
                        rb.isKinematic = true;
                        frozenBodies.Add(rb);
                    }
                }
            }

            var civs = CivilianManager.All;
            if (civs != null)
            {
                for (int i = 0; i < civs.Count; i++)
                {
                    CivilianAgent c = civs[i];
                    if (c == null) continue;
                    freezeRbScratch.Clear();
                    c.GetComponentsInChildren(false, freezeRbScratch);
                    for (int r = 0; r < freezeRbScratch.Count; r++)
                    {
                        Rigidbody rb = freezeRbScratch[r];
                        if (rb == null) continue;
                        if (!rb.isKinematic)
                        {
                            rb.velocity = Vector3.zero;
                            rb.angularVelocity = Vector3.zero;
                            rb.isKinematic = true;
                            frozenBodies.Add(rb);
                        }
                    }
                }
            }
        }

        private static void UnfreezeAllTracked()
        {
            if (frozenBodies.Count == 0) return;
            foreach (Rigidbody rb in frozenBodies)
            {
                if (rb == null) continue;
                rb.isKinematic = false;
                rb.WakeUp();
            }
            frozenBodies.Clear();
        }

        private void Update()
        {
            if (FreezeAllExceptPlayer && Time.unscaledTime >= nextFreezeSweepAt)
            {
                nextFreezeSweepAt = Time.unscaledTime + 0.25f;
                ApplyFreezeSweep();
            }

            BattleDirector dir = BattleDirector.Instance;
            if (dir == null || dir.Mode != BattleDirector.ViewMode.Possessed || dir.Possessed == null)
                return;

            CombatBrain player = dir.Possessed;
            ArenaTarget body = player.Body;
            if (body == null) return;

            if (GodModeEnabled)
            {
                KeepPlayerInvincible(player, body);
            }

            if (InfiniteAmmoEnabled && body.Rifle != null && body.Rifle.Def != null)
            {
                CarriedRifle r = body.Rifle;
                if (r.Rounds >= 0 && r.Rounds < Math.Max(1, r.Def.Magazine / 2))
                {
                    r.Rounds = r.Def.Magazine;
                }
                if (r.Spare != null)
                {
                    for (int i = 0; i < r.Spare.Count; i++)
                    {
                        if (r.Spare[i] < r.Def.Magazine) r.Spare[i] = r.Def.Magazine;
                    }
                }
                if (player.Grenades < 2) player.Grenades = 5;
            }
        }

        public static bool IsProtectedPlayer(ArenaTarget target)
        {
            if (!GodModeEnabled || target == null) return false;
            BattleDirector dir = BattleDirector.Instance;
            if (dir != null && dir.Mode == BattleDirector.ViewMode.Possessed && dir.Possessed != null && dir.Possessed.Body == target)
                return true;
            return target.Brain != null && target.Brain.PlayerControlled;
        }

        public static bool IsProtectedPlayer(Physiology vitals)
        {
            if (!GodModeEnabled || vitals == null) return false;
            BattleDirector dir = BattleDirector.Instance;
            if (dir != null && dir.Mode == BattleDirector.ViewMode.Possessed && dir.Possessed != null && dir.Possessed.Body != null)
            {
                return dir.Possessed.Body.Vitals == vitals;
            }
            return false;
        }

        private static void KeepPlayerInvincible(CombatBrain player, ArenaTarget body)
        {
            if (body.Vitals != null && (body.Vitals.BloodLost > 0f || body.Vitals.Dying || body.Vitals.Stun > 0f || body.Vitals.InShock || body.Vitals.Injuries != Organ.None))
            {
                body.Vitals.Reset();
            }
            if (TacticalReflectionCache.TargetTraumaRef != null && TacticalReflectionCache.TargetTraumaRef(body) > 0f)
            {
                TacticalReflectionCache.TargetTraumaRef(body) = 0f;
            }
            if (TacticalReflectionCache.TargetHeartFailsAtRef != null && TacticalReflectionCache.TargetHeartFailsAtRef(body) >= 0f)
            {
                TacticalReflectionCache.TargetHeartFailsAtRef(body) = -1f;
            }
            if (body.Health < 100f)
            {
                body.Health = 100f;
            }
            if (body.Response != null && body.Response.Pain > 0.01f)
            {
                body.Response.Reset();
            }
            if (TacticalReflectionCache.TargetBleedingRef != null)
            {
                WoundBleeding wb = TacticalReflectionCache.TargetBleedingRef(body);
                if (wb != null && wb.WoundCount > 0) wb.ResetWounds();
            }
            SoldierTacticalState pst = TacticalCombatManager.Instance?.GetState(player);
            if (pst != null)
            {
                pst.NeckWound.Reset();
                pst.WoundAnim.Reset();
                pst.Anatomy.Reset();
                pst.BoneFractureZone = null;
                pst.HasHitReactionGoal = false;
                pst.HitReactionUntil = -100f;
                pst.WasDefensiveShielding = false;
                pst.BlindedUntil = -100f;
                pst.BlindAimPenaltyDeg = 0f;
                pst.BlindShieldEyes = false;
                pst.LastPose = default;
            }
            FlashbangSystem.ResetFlashOverlay();
        }

        public static bool FullHealPlayer()
        {
            CombatBrain player = GetPlayer();
            if (player == null || player.Body == null) return false;
            ArenaTarget body = player.Body;

            try
            {
                if (body.Body != null && body.Body.Dead)
                {
                    body.Body.Revive();
                }
                body.Vitals?.Reset();
                body.Response?.Reset();
                if (TacticalReflectionCache.TargetTraumaRef != null) TacticalReflectionCache.TargetTraumaRef(body) = 0f;
                if (TacticalReflectionCache.TargetHeartFailsAtRef != null) TacticalReflectionCache.TargetHeartFailsAtRef(body) = -1f;
                if (TacticalReflectionCache.TargetBleedingRef != null)
                {
                    WoundBleeding wb = TacticalReflectionCache.TargetBleedingRef(body);
                    wb?.ResetWounds();
                }
                if (body.Body != null && body.Body.Parts != null)
                {
                    for (int i = 0; i < body.Body.Parts.Count; i++)
                    {
                        HitZone hz = body.Body.Parts[i];
                        if (hz != null)
                        {
                            hz.Strength = 1f;
                        }
                    }
                }
                body.Health = 100f;
                body.Inject(1f);
                body.Rally();
                TacticalReflectionCache.TargetUpdateHealth?.Invoke(body);

                SoldierTacticalState st = TacticalCombatManager.Instance?.GetState(player);
                if (st != null)
                {
                    st.Medical.Reset();
                    st.NeckWound.Reset();
                    st.WoundAnim.Reset();
                    st.Anatomy.Reset();
                    st.BoneFractureZone = null;
                    st.HasHitReactionGoal = false;
                    st.HitReactionUntil = -100f;
                    st.WasDefensiveShielding = false;
                    st.BlindedUntil = -100f;
                    st.BlindAimPenaltyDeg = 0f;
                    st.BlindShieldEyes = false;
                    st.LastPose = default;
                    st.TargetedByFriendlyCommissar = false;
                    st.DeserterExecutionTarget = null;
                    st.DeserterExecUntil = -100f;
                    st.HasWithdrawGoal = false;
                    st.WithdrawGoalUntil = -100f;
                    st.PlateDamage[0] = st.PlateDamage[1] = 0;
                    st.Suppression.Reset();
                    st.Morale.Reset(100f);
                }
                TacticalCombatManager.SetVanillaSuppression(player, 0f);
                DeepPhysiologyRuntime.Instance?.HealTarget(body);
                FlashbangSystem.ResetFlashOverlay();
                BattleDirector.Instance?.Notice?.Invoke("Полное лечение выполнено (100% кровь, раны и боль сняты)!");
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[Sandbox] FullHeal failed: {ex.Message}");
                return false;
            }
        }

        public static bool GiveWeaponToPlayer(string weaponId)
        {
            CombatBrain player = GetPlayer();
            if (player == null || player.Body == null) return false;
            WeaponDef def = WeaponCatalog.Get(weaponId);
            if (def == null) return false;

            try
            {
                if (def.Class == WeaponClass.Launcher || def.Lobbed)
                {
                    player.EquipLauncher(6, def.Id);
                    player.SwitchWeapon(2);
                }
                else if (def.Pistol)
                {
                    string curPrim = (player.Primary != null && player.Primary.Def != null) ? player.Primary.Def.Id : "ak74";
                    player.Equip(curPrim, def.Id, Mathf.Max(player.Grenades, 2), SelectedGrenadeId);
                    player.SwitchWeapon(1);
                }
                else
                {
                    // Equip as primary and immediately hold it in hands
                    if (player.Primary == null && player.Body.Rifle != null)
                    {
                        player.Primary = player.Body.Rifle;
                    }
                    if (player.Body.Rifle != player.Primary && player.Primary != null)
                    {
                        if (player.Body.Rifle != null && player.Body.Rifle.Held) player.Body.Rifle.Stow();
                        if (player.Primary.Stowed) player.Primary.Unstow();
                        player.Body.Rifle = player.Primary;
                    }
                    if (player.Primary != null)
                    {
                        if (!player.Primary.Held) player.Primary.Unstow();
                        player.Primary.SetWeapon(def);
                        player.Primary.Rounds = def.Magazine;
                        SoldierLook look = player.GetComponent<SoldierLook>();
                        if (look != null) look.FitMagazines(player.Primary);
                        WeaponModSystem.Instance?.OnWeaponSwapped(player.Primary);
                    }
                    else
                    {
                        string curPistol = (player.Sidearm != null && player.Sidearm.Def != null) ? player.Sidearm.Def.Id : "g17";
                        player.Equip(def.Id, curPistol, Mathf.Max(player.Grenades, 2), SelectedGrenadeId);
                    }
                }
                BattleDirector.Instance?.Notice?.Invoke($"Выдано оружие: {def.Name} ({def.Caliber})");
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[Sandbox] GiveWeapon({weaponId}) failed: {ex.Message}");
                return false;
            }
        }

        public static bool GiveGrenadesToPlayer(string grenadeId, int count = 5)
        {
            CombatBrain player = GetPlayer();
            if (player == null) return false;
            SelectedGrenadeId = grenadeId ?? "f1";
            GrenadeDef gd = GrenadeCatalog.Get(SelectedGrenadeId) ?? GrenadeCatalog.GetOr("f1");
            player.GrenadeType = gd;
            player.Grenades = Mathf.Clamp(count, 1, 9);
            player.GrenadesIssued = Mathf.Max(player.GrenadesIssued, player.Grenades);
            BattleDirector.Instance?.Notice?.Invoke($"Выданы гранаты: {gd.Name} ×{player.Grenades}");
            return true;
        }

        public static bool RefillAmmoAndMeds()
        {
            CombatBrain player = GetPlayer();
            if (player == null) return false;

            RefillRifle(player.Primary);
            RefillRifle(player.Sidearm);
            RefillRifle(player.Shotgun);
            RefillRifle(player.Launcher);
            if (player.Body != null) RefillRifle(player.Body.Rifle);

            player.Bandages = Mathf.Max(player.Bandages, 10);
            player.Tourniquets = Mathf.Max(player.Tourniquets, 5);
            player.Injectors = Mathf.Max(player.Injectors, 5);
            player.Grenades = Mathf.Max(player.Grenades, 5);
            FlashbangSystem.RefillPlayerFlashbangs(3);

            BattleDirector.Instance?.Notice?.Invoke("Боекомплект, гранаты (×5), Заря-2 (×3) и аптечка (Бинты ×10, Жгуты ×5, Обезбол ×5) пополнены!");
            return true;
        }

        public static bool ApplyPresetToPlayer(SquadLoadoutPreset preset)
        {
            if (preset == null) return false;
            CombatBrain player = GetPlayer();
            if (player == null || player.Body == null) return false;

            SelectedPresetId = string.IsNullOrEmpty(preset.Id) ? "cqb" : preset.Id;
            string weaponId = !string.IsNullOrEmpty(preset.WeaponId) && WeaponCatalog.Get(preset.WeaponId) != null
                ? preset.WeaponId
                : "ak74";

            GiveWeaponToPlayer(weaponId);
            CarriedRifle rifle = player.Body.Rifle;
            if (rifle != null && !rifle.Launcher && WeaponModSystem.Instance != null && preset.Config != null)
            {
                WeaponAttachmentConfig cfg = preset.Config.Clone();
                cfg.WeaponId = weaponId;
                WeaponModSystem.Instance.ApplyAttachments(rifle, cfg, savePreset: false);
            }

            if (string.Equals(preset.Id, "cqb", StringComparison.OrdinalIgnoreCase)
                || string.Equals(preset.Id, "night", StringComparison.OrdinalIgnoreCase))
            {
                FlashbangSystem.RefillPlayerFlashbangs(3);
            }

            BattleDirector.Instance?.Notice?.Invoke($"Применён комплект «{preset.NameRu}»");
            return true;
        }

        /// <summary>
        /// Arms up to MaxSquadEquipCount (6) closest living allied AI soldiers within radiusMeters (20m)
        /// using the selected preset, strictly obeying Intel UHD limits (&lt;= 2 active AI SpotLights,
        /// savePreset: false, zero PiP scopes for AI).
        /// </summary>
        public static int ApplyPresetToNearbySquad(SquadLoadoutPreset preset, float radiusMeters = 20f)
        {
            if (preset == null) return 0;
            CombatBrain player = GetPlayer();
            if (player == null || player.Body == null) return 0;

            string weaponId = !string.IsNullOrEmpty(preset.WeaponId) && WeaponCatalog.Get(preset.WeaponId) != null
                ? preset.WeaponId
                : "ak74";
            WeaponDef def = WeaponCatalog.Get(weaponId);
            if (def == null || def.Class == WeaponClass.Launcher || def.Lobbed || def.Pistol) return 0;

            Vector3 pPos = TacticalCombatManager.SafePos(player);
            float radSq = radiusMeters * radiusMeters;

            squadEquipScratch.Clear();
            var all = CombatBrain.All;
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain b = all[i];
                if (b == null || b == player || !b.Alive || b.PlayerControlled) continue;
                if (b.Team != player.Team || b.Captive != CombatBrain.Captivity.None) continue;
                if (b.Body == null || b.Body.Vehicle != null) continue;
                if ((TacticalCombatManager.SafePos(b) - pPos).sqrMagnitude > radSq) continue;
                squadEquipScratch.Add(b);
            }

            if (squadEquipScratch.Count == 0)
            {
                BattleDirector.Instance?.Notice?.Invoke($"Рядом (<{radiusMeters:0} м) нет живых союзников для экипировки");
                return 0;
            }

            // Sort closest first (simple insertion sort, zero delegate allocation)
            for (int i = 1; i < squadEquipScratch.Count; i++)
            {
                CombatBrain key = squadEquipScratch[i];
                float keyD = (TacticalCombatManager.SafePos(key) - pPos).sqrMagnitude;
                int j = i - 1;
                while (j >= 0 && (TacticalCombatManager.SafePos(squadEquipScratch[j]) - pPos).sqrMagnitude > keyD)
                {
                    squadEquipScratch[j + 1] = squadEquipScratch[j];
                    j--;
                }
                squadEquipScratch[j + 1] = key;
            }

            int limit = Mathf.Min(squadEquipScratch.Count, MaxSquadEquipCount);
            int activeAiLights = TacticalModules.CountActiveAiFlashlights();
            int equipped = 0;

            for (int i = 0; i < limit; i++)
            {
                CombatBrain ally = squadEquipScratch[i];
                try
                {
                    CarriedRifle targetRifle = ally.Primary != null ? ally.Primary : ally.Body.Rifle;
                    if (targetRifle == null || targetRifle.Launcher) continue;

                    targetRifle.SetWeapon(def);
                    targetRifle.Rounds = def.Magazine;
                    targetRifle.IssueMagazines();
                    SoldierLook look = ally.GetComponent<SoldierLook>();
                    if (look != null) look.FitMagazines(targetRifle);

                    if (WeaponModSystem.Instance != null && preset.Config != null)
                    {
                        WeaponAttachmentConfig aiCfg = preset.Config.Clone();
                        aiCfg.WeaponId = weaponId;
                        if (aiCfg.FlashlightEnum != FlashlightType.None && aiCfg.FlashlightOn)
                        {
                            if (activeAiLights < MaxActiveAiFlashlights)
                            {
                                activeAiLights++;
                            }
                            else
                            {
                                aiCfg.FlashlightOn = false;
                            }
                        }
                        WeaponModSystem.Instance.ApplyAttachments(targetRifle, aiCfg, savePreset: false);
                    }
                    equipped++;
                }
                catch (Exception ex)
                {
                    Plugin.Log?.LogWarning($"[Sandbox] SquadEquip({ally.name}) failed: {ex.Message}");
                }
            }

            squadEquipScratch.Clear();
            BattleDirector.Instance?.Notice?.Invoke(
                $"Отряд экипирован («{preset.NameRu}»): {equipped} бойцов (лимит 6, фонарей ИИ ≤ {MaxActiveAiFlashlights})");
            return equipped;
        }

        private static void RefillRifle(CarriedRifle r)
        {
            if (r == null || r.Def == null) return;
            r.Rounds = r.Def.Magazine;
            if (r.Spare != null)
            {
                int targetMags = Mathf.Max(4, CarriedRifle.MagazinesFor(r.Def));
                while (r.Spare.Count < targetMags) r.Spare.Add(r.Def.Magazine);
                for (int i = 0; i < r.Spare.Count; i++) r.Spare[i] = r.Def.Magazine;
            }
        }

        public static bool PossessNearestAlly()
        {
            BattleDirector dir = BattleDirector.Instance;
            if (dir == null) return false;
            Camera cam = dir.View != null ? dir.View : ModCameraUtil.GetActiveCamera();
            Vector3 refPos = cam != null ? cam.transform.position : Vector3.zero;

            CombatBrain best = null;
            float bestD = float.MaxValue;
            foreach (CombatBrain b in CombatBrain.All)
            {
                if (b == null || !b.Alive || b.Captive != CombatBrain.Captivity.None) continue;
                float d = Vector3.Distance(refPos, TacticalCombatManager.SafePos(b));
                if (b.Team == 0) d *= 0.5f;
                if (d < bestD) { bestD = d; best = b; }
            }
            if (best == null)
            {
                best = dir.Spawn(0, FindSpawnPointInFront(4f), CombatBrain.Role.Rifleman);
            }
            if (best != null && TacticalReflectionCache.DirectorPossess != null)
            {
                TacticalReflectionCache.DirectorPossess(dir, best);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Spawns a test soldier directly in front of the player/camera for live experimentation:
        /// mode: 0 = Ally, 1 = Enemy, 2 = Surrendered Prisoner, 3 = Vengeful Enemy (witnessed POW execution -> NEVER surrenders!)
        /// </summary>
        public static CombatBrain SpawnTestSoldierInFront(int mode)
        {
            BattleDirector dir = BattleDirector.Instance;
            if (dir == null) return null;

            CombatBrain player = GetPlayer();
            int playerTeam = player != null ? player.Team : 0;
            int enemyTeam = 1 - playerTeam;
            int team = mode == 0 ? playerTeam : enemyTeam;

            float dist = (mode == 2) ? 3.8f : 6.0f;
            Vector3 spot = FindSpawnPointInFront(dist);
            CombatBrain spawned = dir.Spawn(team, spot, CombatBrain.Role.Rifleman);
            if (spawned == null) return null;

            SoldierTacticalState st = TacticalCombatManager.Instance?.GetState(spawned);
            if (mode == 2)
            {
                // Surrendered prisoner ready for Y commands!
                spawned.Surrender();
                if (player != null)
                {
                    spawned.Captor = player;
                    spawned.Captive = CombatBrain.Captivity.Held;
                    spawned.CaptivityDecided = true;
                    if (st != null)
                    {
                        st.PlayerCaptor = player;
                        st.PowCommand = PrisonerCommand.HoldHere;
                        st.PowHoldPosition = spot;
                    }
                }
                dir.Notice?.Invoke($"Заспавнен пленный {spawned.name} — наведите прицел и нажмите Y для приказов!");
            }
            else if (mode == 3)
            {
                if (st != null)
                {
                    st.Memory.RecordPowExecutionWitnessed(directSight: true, Time.time);
                    st.Morale.Reset(40f);
                }
                dir.Notice?.Invoke($"Заспавнен ожесточённый враг {spawned.name} (видел казнь пленного — НИКОГДА не сдастся!)");
            }
            else if (mode == 4)
            {
                // Fake-surrendering deceiver enemy! Keeps concealed sidearm unless player uses [4] Disarm!
                spawned.Surrender();
                if (spawned.Primary != null)
                {
                    WeaponDropPickupSystem.DropWeaponToWorld(spawned, spawned.Primary, Vector3.right * 0.8f + Vector3.up * 0.35f);
                }
                if (player != null)
                {
                    spawned.Captor = player;
                    spawned.Captive = CombatBrain.Captivity.Held;
                    spawned.CaptivityDecided = true;
                }
                if (st != null)
                {
                    st.Traits.Archetype = BotArchetype.Deceiver;
                    st.Traits.Deception = 0.98f;
                    st.Perfidy = PerfidyState.FakingSurrender;
                    st.FakeSurrenderStartedAt = Time.time;
                    st.CompletelyDisarmed = false;
                    st.PlayerCaptor = player;
                    st.PowCommand = PrisonerCommand.HoldHere;
                    st.PowHoldPosition = spot;
                    TacticalTelemetry.FakeSurrendersPlanned++;
                }
                dir.Notice?.Invoke($"Заспавнен ХИТРЫЙ ПЛЕННЫЙ {spawned.name} (прячет пистолет! Отвернитесь — нападёт, или обыщите на Y -> [4]!)");
            }
            else if (mode == 0)
            {
                dir.Notice?.Invoke($"Заспавнен союзник {spawned.name}");
            }
            else
            {
                dir.Notice?.Invoke($"Заспавнен противник {spawned.name}");
            }
            return spawned;
        }

        public static void SpawnCivilianInFront(int kindOrFamily)
        {
            CivilianManager mgr = CivilianManager.Instance;
            if (mgr == null) return;
            Vector3 spot = FindSpawnPointInFront(4.8f);
            if (kindOrFamily == 4)
            {
                mgr.SpawnFamily(spot);
            }
            else
            {
                CivilianKind k = (CivilianKind)Mathf.Clamp(kindOrFamily, 0, 3);
                CivilianAgent c = mgr.SpawnCivilian(k, spot);
                if (c != null)
                {
                    BattleDirector.Instance?.Notice?.Invoke(
                        $"Заспавнен гражданский: {c.Profile.DisplayNameRu} ({CivilianModel.KindNameRu(k)} • {CivilianModel.PersonalityNameRu(c.Profile.Personality)})");
                }
            }
        }

        public static Vector3 FindSpawnPointInFront(float distance)
        {
            BattleDirector dir = BattleDirector.Instance;
            Camera cam = (dir != null && dir.View != null) ? dir.View : ModCameraUtil.GetActiveCamera();
            Vector3 origin = cam != null ? cam.transform.position : Vector3.zero;
            Vector3 fwd = cam != null ? cam.transform.forward : Vector3.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
            fwd.Normalize();

            Vector3 probe = origin + fwd * distance;
            if (NavMesh.SamplePosition(probe, out NavMeshHit hit, 6f, -1))
                return hit.position;
            if (Physics.Raycast(probe + Vector3.up * 4f, Vector3.down, out RaycastHit rh, 12f, ~((1 << 8) | (1 << 2)), QueryTriggerInteraction.Ignore))
                return rh.point;
            return probe;
        }

        public static CombatBrain SpawnTestDummyInFront(bool armored)
        {
            BattleDirector dir = BattleDirector.Instance;
            if (dir == null) return null;

            CombatBrain player = GetPlayer();
            int enemyTeam = player != null ? (1 - player.Team) : 1;
            Vector3 spot = FindSpawnPointInFront(armored ? 5.0f : 4.2f);
            CombatBrain.Role role = armored ? CombatBrain.Role.Gunner : CombatBrain.Role.Rifleman;
            CombatBrain spawned = dir.Spawn(enemyTeam, spot, role);
            if (spawned == null) return null;

            if (!armored)
            {
                // Unarmed test dummy: drop weapon so it stands cleanly as a physics/anatomy mannequin
                if (spawned.Body != null && spawned.Body.Rifle != null)
                {
                    WeaponDropPickupSystem.DropWeaponToWorld(spawned, spawned.Body.Rifle, Vector3.right * 0.5f, autoSwitchNext: false);
                }
                if (spawned.Sidearm != null)
                {
                    WeaponDropPickupSystem.DropWeaponToWorld(spawned, spawned.Sidearm, Vector3.left * 0.5f, autoSwitchNext: false);
                }
            }
            if (FreezeAllExceptPlayer) ApplyFreezeSweep();
            dir.Notice?.Invoke(armored
                ? $"Заспавнена БРОНИРОВАННАЯ кукла {spawned.name} (5м)"
                : $"Заспавнена БЕЗОРУЖНАЯ кукла-мишень {spawned.name} (4м)");
            return spawned;
        }

        public static int KillAllBotsExceptPlayer()
        {
            CombatBrain player = GetPlayer();
            int count = 0;
            var all = CombatBrain.All;
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain b = all[i];
                if (b == null || b == player || b.PlayerControlled || !b.Alive || b.Body == null) continue;
                try
                {
                    b.Body.Health = 0f;
                    if (TacticalReflectionCache.TargetTraumaRef != null) TacticalReflectionCache.TargetTraumaRef(b.Body) = 100f;
                    if (TacticalReflectionCache.TargetHeartFailsAtRef != null) TacticalReflectionCache.TargetHeartFailsAtRef(b.Body) = Time.time;
                    TacticalReflectionCache.TargetUpdateHealth?.Invoke(b.Body);
                    count++;
                }
                catch (Exception ex) { DummyWarMod.Diagnostics.ModDiagnostics.LogCaught("PlayerSandboxController.KillAllEnemies", ex); }
            }
            BattleDirector.Instance?.Notice?.Invoke($"Уничтожено ботов: {count}");
            return count;
        }

        public static int HealAllBots()
        {
            int count = 0;
            var all = CombatBrain.All;
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain b = all[i];
                if (b == null || b.Body == null) continue;
                try
                {
                    if (b.Body.Body != null && b.Body.Body.Dead) b.Body.Body.Revive();
                    b.Body.Vitals?.Reset();
                    b.Body.Response?.Reset();
                    b.Body.Health = 100f;
                    b.Body.Inject(1f);
                    b.Body.Rally();
                    count++;
                }
                catch (Exception ex) { DummyWarMod.Diagnostics.ModDiagnostics.LogCaught("PlayerSandboxController.HealAllBots", ex); }
            }
            BattleDirector.Instance?.Notice?.Invoke($"Оживлено и вылечено бойцов: {count}");
            return count;
        }

        public static void SetSandboxTimeScale(float scale)
        {
            float clamped = Mathf.Clamp(scale, 0.05f, 1.5f);
            Time.timeScale = clamped;
            Time.fixedDeltaTime = (1f / Mathf.Clamp(ModConfig.PhysicsTickHz.Value, 30, 60)) * clamped;
            BattleDirector.Instance?.Notice?.Invoke($"Скорость времени: {clamped:0.00}×");
        }

        public static CombatBrain GetPlayer()
        {
            BattleDirector dir = BattleDirector.Instance;
            if (dir != null && dir.Mode == BattleDirector.ViewMode.Possessed && dir.Possessed != null)
                return dir.Possessed;
            return null;
        }

        [HarmonyPatch(typeof(CombatBrain), "Tick")]
        private static class Patch_CombatBrain_Tick_SandboxControls
        {
            [HarmonyPriority(Priority.First)]
            private static bool Prefix(CombatBrain __instance)
            {
                if (__instance == null || __instance.PlayerControlled) return true;
                if (!FreezeAllExceptPlayer && !DisableBotAI) return true;

                if (__instance.Body != null)
                {
                    CombatOrders o = __instance.Body.Orders;
                    o.Move = false;
                    o.Active = false;
                    o.Reach = false;
                    __instance.Body.Orders = o;
                }
                return false;
            }
        }
    }
}
