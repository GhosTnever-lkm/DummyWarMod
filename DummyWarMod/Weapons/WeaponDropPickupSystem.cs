using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Audio;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Weapons
{
    /// <summary>
    /// Full Drop & Pick Up ANY Weapon mechanic:
    /// - Press M (ModConfig.DropWeaponKey) to physically drop/throw your currently held weapon (preserving ammo & mods!).
    /// - Aim at ANY dropped weapon on the ground (friendly, enemy, SVD, PKM, pistol, shotgun...) within 2.6m and press E to pick it up!
    /// - Also exposes FindNearestLooseWeapon / TryAiPickupWeapon so disarmed or fake-surrendering AI bots can grab guns off the floor!
    /// </summary>
    public sealed class WeaponDropPickupSystem : MonoBehaviour
    {
        public static WeaponDropPickupSystem Instance { get; private set; }

        public static readonly List<CarriedRifle> WorldDroppedWeapons = new List<CarriedRifle>(64);
        private static readonly Dictionary<int, ArenaTarget> lastOwnerByRifleId = new Dictionary<int, ArenaTarget>(64);

        public CarriedRifle HoveredWeapon { get; private set; }
        public string PickupPromptText { get; private set; }

        private static readonly List<CarriedRifle> KnownRifles = new List<CarriedRifle>(128);
        private float nextHoverScan;
        private float nextCorpseWeaponScan;
        private bool initialSceneScanDone;
        private int lastPromptWeaponId;
        private int lastPromptLoaded = -1;
        private int lastPromptScavenge = -1;
        private int lastPromptReplacedId;
        private string lastPromptKeyLbl;
        private float lastPickupAt = -10f;
        private static int suppressUseKeyFrame = -1;
        private static int suppressSlowMoKeyFrame = -1;

        public static KeyCode GetEffectivePickupKey()
        {
            int cfgKey = ModConfig.PickupWeaponKey != null ? (int)ModConfig.PickupWeaponKey.Value : PickupKeybindModel.KeyT;
            var res = PickupKeybindModel.ResolvePickupKey(
                cfgKey,
                (int)Keys.Of(Keys.Act.Use),
                (int)Keys.Of(Keys.Act.LeanLeft),
                (int)Keys.Of(Keys.Act.LeanRight));
            return (KeyCode)res.EffectiveKey;
        }

        public static string GetEffectivePickupKeyLabel()
        {
            KeyCode k = GetEffectivePickupKey();
            if (k == KeyCode.None) return Keys.Label(Keys.Act.Use);
            return k.ToString().ToUpperInvariant();
        }

        public static bool ShouldSuppressSlowMoThisFrame()
        {
            return suppressSlowMoKeyFrame == Time.frameCount;
        }
        private static readonly List<int> scavengeScratchMags = new List<int>(16);
        private static readonly FieldInfo fiRifleShape = AccessTools.Field(typeof(CarriedRifle), "shape");
        private static readonly FieldInfo fiRifleMagShape = AccessTools.Field(typeof(CarriedRifle), "magazineShape");
        private static readonly AccessTools.FieldRef<CarriedRifle, BoxCollider> refRifleShape = BindBoxColliderRef(fiRifleShape, "CarriedRifle.shape");
        private static readonly AccessTools.FieldRef<CarriedRifle, BoxCollider> refRifleMagShape = BindBoxColliderRef(fiRifleMagShape, "CarriedRifle.magazineShape");

        private static AccessTools.FieldRef<CarriedRifle, BoxCollider> BindBoxColliderRef(FieldInfo fi, string label)
        {
            if (fi == null) return null;
            try { return AccessTools.FieldRefAccess<CarriedRifle, BoxCollider>(fi); }
            catch (Exception ex) { ModDiagnostics.LogCaught("WeaponDropPickup." + label, ex); return null; }
        }

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (Instance == this)
            {
                Instance = null;
                WorldDroppedWeapons.Clear();
                KnownRifles.Clear();
                lastOwnerByRifleId.Clear();
                HoveredWeapon = null;
                PickupPromptText = null;
            }
        }

        private void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            if (m == LoadSceneMode.Single)
            {
                WorldDroppedWeapons.Clear();
                KnownRifles.Clear();
                lastOwnerByRifleId.Clear();
            }
            else
            {
                PruneDroppedList();
                PruneKnownRifles();
            }
            initialSceneScanDone = false;
            lastPromptWeaponId = 0;
            lastPromptLoaded = -1;
            lastPromptScavenge = -1;
            lastPromptReplacedId = 0;
            lastPromptKeyLbl = null;
            HoveredWeapon = null;
            PickupPromptText = null;
        }

        public static bool IsOwnerAlive(ArenaTarget owner)
        {
            if (owner == null) return false;
            if (owner.Body != null && owner.Body.Dead) return false;
            if (owner.Brain != null && !owner.Brain.Alive) return false;
            return true;
        }

        public static bool IsSlungOnLivingOwner(CarriedRifle r)
        {
            if (r == null || !r.Slung || r.Owner == null) return false;
            return IsOwnerAlive(r.Owner);
        }

        public static bool IsHeldOrOwnedByLiving(CarriedRifle r)
        {
            if (r == null) return false;
            if (r.Owner != null && IsOwnerAlive(r.Owner))
            {
                if (r.Held || r.Stowed || r.Slung) return true;
            }
            return false;
        }

        public static bool IsLootableWeapon(CarriedRifle r)
        {
            if (r == null || r.Def == null || !r.gameObject.activeInHierarchy) return false;
            if (IsHeldOrOwnedByLiving(r)) return false;
            return true;
        }

        private static void PruneDroppedList()
        {
            for (int i = WorldDroppedWeapons.Count - 1; i >= 0; i--)
            {
                CarriedRifle r = WorldDroppedWeapons[i];
                if (!IsLootableWeapon(r) || IsSlungOnLivingOwner(r))
                {
                    WorldDroppedWeapons.RemoveAt(i);
                }
            }
        }

        private void ScanDeadAndLooseWeapons()
        {
            // 1. Register weapons still attached to dead corpses (Primary/Sidearm/Shotgun/Launcher/Body.Rifle)
            // Zero-alloc iteration over CombatBrain.All; Harmony Drop/Restore hooks cover standard drops.
            var allBrains = CombatBrain.All;
            for (int i = 0; i < allBrains.Count; i++)
            {
                CombatBrain b = allBrains[i];
                if (b == null || b.Alive) continue;
                TryRegisterCorpseGun(b.Primary);
                TryRegisterCorpseGun(b.Sidearm);
                TryRegisterCorpseGun(b.Shotgun);
                TryRegisterCorpseGun(b.Launcher);
                if (b.Body != null) TryRegisterCorpseGun(b.Body.Rifle);
            }

            // 2. One-time initial scene sweep for pre-placed loose rifles (no periodic FindObjectsByType during combat)
            if (!initialSceneScanDone)
            {
                initialSceneScanDone = true;
                var allRifles = UnityEngine.Object.FindObjectsByType<CarriedRifle>(FindObjectsSortMode.None);
                for (int i = 0; i < allRifles.Length; i++)
                {
                    CarriedRifle r = allRifles[i];
                    TrackKnownRifle(r);
                    if (IsLootableWeapon(r))
                    {
                        RegisterDropped(r);
                    }
                }
                return;
            }

            // 3. Zero-GC sweep of registered rifles (populated via CarriedRifle.SetWeapon / initial scan)
            for (int i = KnownRifles.Count - 1; i >= 0; i--)
            {
                CarriedRifle r = KnownRifles[i];
                if (r == null)
                {
                    KnownRifles.RemoveAt(i);
                    continue;
                }
                if (IsLootableWeapon(r))
                {
                    RegisterDropped(r);
                }
            }
        }

        private static void TrackKnownRifle(CarriedRifle rifle)
        {
            if (rifle == null) return;
            if (!KnownRifles.Contains(rifle))
            {
                KnownRifles.Add(rifle);
            }
        }

        private static void PruneKnownRifles()
        {
            for (int i = KnownRifles.Count - 1; i >= 0; i--)
            {
                if (KnownRifles[i] == null) KnownRifles.RemoveAt(i);
            }
        }

        private static void TryRegisterCorpseGun(CarriedRifle r)
        {
            if (r == null || r.Def == null || !r.gameObject.activeInHierarchy) return;
            if (IsLootableWeapon(r))
            {
                RegisterDropped(r);
            }
        }

        public static void RegisterDropped(CarriedRifle rifle)
        {
            if (rifle == null || IsHeldOrOwnedByLiving(rifle) || IsSlungOnLivingOwner(rifle)) return;
            if (WorldDroppedWeapons.Count >= 96)
            {
                PruneDroppedList();
            }
            if (!WorldDroppedWeapons.Contains(rifle))
            {
                WorldDroppedWeapons.Add(rifle);
            }
        }

        public static void UnregisterDropped(CarriedRifle rifle)
        {
            if (rifle == null) return;
            WorldDroppedWeapons.Remove(rifle);
        }

        private void Update()
        {
            if (!ModConfig.EnableWeaponDropPickup.Value)
            {
                HoveredWeapon = null;
                PickupPromptText = null;
                return;
            }
            if (GameMenu.Blocking || SandboxEditor.Typing || UI.ModUI.IsAnyWindowOpen)
            {
                HoveredWeapon = null;
                PickupPromptText = null;
                return;
            }

            BattleDirector dir = BattleDirector.Instance;
            if (dir == null || dir.Mode != BattleDirector.ViewMode.Possessed || dir.Possessed == null || !dir.Possessed.Alive)
            {
                HoveredWeapon = null;
                PickupPromptText = null;
                return;
            }

            CombatBrain player = dir.Possessed;

            // 1. Drop / Throw currently held weapon (Default key: M)
            if (!Autopilot.AutopilotManager.IsActive && Input.GetKeyDown(ModConfig.DropWeaponKey.Value))
            {
                if (player.Body != null && player.Body.Armed && player.Body.Rifle != null)
                {
                    CarriedRifle held = player.Body.Rifle;
                    Camera cam = dir.View != null ? dir.View : ModCameraUtil.GetActiveCamera();
                    Vector3 fwd = cam != null ? cam.transform.forward : player.transform.forward;
                    Vector3 toss = fwd * 2.6f + Vector3.up * 0.9f;
                    string wName = held.Def != null ? held.Def.Name : "Оружие";
                    if (DropWeaponToWorld(player, held, toss, autoSwitchNext: true))
                    {
                        dir.Notice?.Invoke($"Выброшено: {wName}  (подобрать любое оружие на земле — [{GetEffectivePickupKeyLabel()}])");
                    }
                }
                else
                {
                    dir.Notice?.Invoke("В руках нет оружия для сброса");
                }
            }

            // 2. Periodically register weapons on dead bodies or unregistered world guns (1x/sec)
            if (Time.unscaledTime >= nextCorpseWeaponScan)
            {
                nextCorpseWeaponScan = Time.unscaledTime + 0.9f;
                ScanDeadAndLooseWeapons();
            }

            // 3. Scan for pickable loose weapon in front of player (7x/sec)
            if (Time.unscaledTime >= nextHoverScan)
            {
                nextHoverScan = Time.unscaledTime + 0.14f;
                UpdateHoveredWeapon(dir, player);
            }

            // 4. Pick up hovered weapon on dedicated/resolved Pickup key (default T; NEVER triggers on Lean E/Q),
            //    OR scavenge compatible ammo on Alt+<PickupKey> (IDEA-008)!
            KeyCode pickupKey = GetEffectivePickupKey();
            bool usePressed = pickupKey != KeyCode.None
                && Input.GetKeyDown(pickupKey)
                && PickupKeybindModel.ShouldTriggerPickup(
                    (int)pickupKey,
                    (int)Keys.Of(Keys.Act.LeanLeft),
                    (int)Keys.Of(Keys.Act.LeanRight),
                    (int)pickupKey);
            if (!Autopilot.AutopilotManager.IsActive
                && HoveredWeapon != null
                && Time.unscaledTime - lastPickupAt > 0.35f
                && usePressed)
            {
                bool altHeld = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
                CarriedRifle targetGun = HoveredWeapon;
                if (altHeld && TryScavengeAmmo(player, targetGun, out int roundsTaken))
                {
                    if (pickupKey == Keys.Of(Keys.Act.Use)) suppressUseKeyFrame = Time.frameCount;
                    if (pickupKey == Keys.Of(Keys.Act.SlowMotion)) suppressSlowMoKeyFrame = Time.frameCount;
                    lastPickupAt = Time.unscaledTime;
                    string cal = targetGun.Def != null ? targetGun.Def.Caliber : "";
                    dir.Notice?.Invoke($"Забрано боеприпасов ({cal}): +{roundsTaken} патр.");
                    UpdateHoveredWeapon(dir, player);
                }
                else if (!altHeld && PickupWorldWeapon(player, targetGun))
                {
                    if (pickupKey == Keys.Of(Keys.Act.Use)) suppressUseKeyFrame = Time.frameCount;
                    if (pickupKey == Keys.Of(Keys.Act.SlowMotion)) suppressSlowMoKeyFrame = Time.frameCount;
                    lastPickupAt = Time.unscaledTime;
                    HoveredWeapon = null;
                    PickupPromptText = null;
                }
            }
        }

        private void UpdateHoveredWeapon(BattleDirector dir, CombatBrain player)
        {
            HoveredWeapon = null;
            PickupPromptText = null;

            if (player.Body == null || !player.Body.CanHoldRifle || player.Body.Vehicle != null) return;
            Camera cam = dir.View != null ? dir.View : ModCameraUtil.GetActiveCamera();
            if (cam == null) return;

            Vector3 camPos = cam.transform.position;
            Vector3 camFwd = cam.transform.forward;
            Vector3 playerPos = TacticalCombatManager.SafePos(player);

            CarriedRifle best = null;
            float bestScore = float.MaxValue;

            for (int i = WorldDroppedWeapons.Count - 1; i >= 0; i--)
            {
                CarriedRifle r = WorldDroppedWeapons[i];
                if (!IsLootableWeapon(r) || IsSlungOnLivingOwner(r)) { WorldDroppedWeapons.RemoveAt(i); continue; }

                Vector3 wPos = r.transform.position;
                Vector3 dPlayer = playerPos - wPos;
                float distPlayerSqr = dPlayer.sqrMagnitude;
                if (distPlayerSqr > 11.56f) continue; // 3.4^2

                Vector3 toW = wPos - camPos;
                float distCamSqr = toW.sqrMagnitude;
                if (distCamSqr < 0.0225f || distCamSqr > 23.04f) continue; // 0.15^2 .. 4.8^2

                float distCam = Mathf.Sqrt(distCamSqr);
                float angle = Vector3.Angle(camFwd, toW / distCam);
                if (angle > 55f) continue;

                float score = angle * 0.08f + Mathf.Sqrt(distPlayerSqr);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = r;
                }
            }

            if (best != null && best.Def != null)
            {
                HoveredWeapon = best;
                string keyLbl = GetEffectivePickupKeyLabel();
                CarriedRifle replaced = ResolveReplacedSlot(player, best.Def, out _);
                int wId = best.GetInstanceID();
                int rId = replaced != null ? replaced.GetInstanceID() : 0;
                int scavengeRounds = PreviewScavengeRounds(player, best);
                if (PickupPromptText == null
                    || wId != lastPromptWeaponId
                    || best.Loaded != lastPromptLoaded
                    || scavengeRounds != lastPromptScavenge
                    || rId != lastPromptReplacedId
                    || keyLbl != lastPromptKeyLbl)
                {
                    lastPromptWeaponId = wId;
                    lastPromptLoaded = best.Loaded;
                    lastPromptScavenge = scavengeRounds;
                    lastPromptReplacedId = rId;
                    lastPromptKeyLbl = keyLbl;
                    string repName = (replaced != null && replaced.Def != null) ? replaced.Def.Name : null;
                    string swapHint = string.IsNullOrEmpty(repName) ? "  (в свободный слот)" : $"  (заменит {repName})";
                    string scavHint = scavengeRounds > 0 ? $"   |   [Alt+{keyLbl}] Забрать патроны (+{scavengeRounds})" : "";
                    PickupPromptText = $"[{keyLbl}] Подобрать {best.Def.Name}  ({best.Loaded}/{best.Def.Magazine}){swapHint}{scavHint}";
                }
            }
            else if (lastPromptWeaponId != 0)
            {
                lastPromptWeaponId = 0;
                lastPromptLoaded = -1;
                lastPromptScavenge = -1;
                lastPromptReplacedId = 0;
            }
        }

        public static AmmoCompatGroup ResolveWeaponAmmoGroup(CarriedRifle rifle)
        {
            if (rifle == null || rifle.Def == null) return AmmoCompatGroup.None;
            WeaponDef d = rifle.Def;
            bool isLauncher = rifle.Launcher || d.Class == WeaponClass.Launcher || d.Lobbed;
            bool isMg = d.Class == WeaponClass.MachineGun;
            return AmmoScavengeModel.ResolveGroup(d.Id, d.Caliber, d.Magazine, isLauncher, isMg);
        }

        public static int PreviewScavengeRounds(CombatBrain actor, CarriedRifle donor)
        {
            if (actor == null || actor.Body == null || actor.Body.Rifle == null || donor == null || donor.Def == null)
                return 0;
            CarriedRifle recv = actor.Body.Rifle;
            if (recv == donor || recv.Def == null) return 0;
            var gRecv = ResolveWeaponAmmoGroup(recv);
            var gDonor = ResolveWeaponAmmoGroup(donor);
            if (!AmmoScavengeModel.AreCompatible(gRecv, gDonor)) return 0;
            int curSpare = recv.Spare != null ? recv.Spare.Count : 0;
            var plan = AmmoScavengeModel.PlanTransfer(
                gRecv, gDonor, recv.Def.Magazine, curSpare, recv.Def.BoxMagazine,
                donor.Rounds, donor.Spare, null, AmmoScavengeModel.DefaultMaxSpareMags);
            return plan.TotalRoundsTaken;
        }

        public static bool TryScavengeAmmo(CombatBrain actor, CarriedRifle donor, out int roundsTaken)
        {
            roundsTaken = 0;
            if (actor == null || !actor.Alive || actor.Body == null || actor.Body.Rifle == null || donor == null || donor.Def == null)
                return false;
            if (!IsLootableWeapon(donor))
                return false;

            CarriedRifle recv = actor.Body.Rifle;
            if (recv == donor || recv.Def == null) return false;

            var gRecv = ResolveWeaponAmmoGroup(recv);
            var gDonor = ResolveWeaponAmmoGroup(donor);
            if (!AmmoScavengeModel.AreCompatible(gRecv, gDonor)) return false;

            if (recv.Spare == null) return false;
            var plan = AmmoScavengeModel.PlanTransfer(
                gRecv, gDonor, recv.Def.Magazine, recv.Spare.Count, recv.Def.BoxMagazine,
                donor.Rounds, donor.Spare, scavengeScratchMags, AmmoScavengeModel.DefaultMaxSpareMags);

            if (!plan.CanScavenge) return false;

            // Remove taken spare magazines from donor first
            if (donor.Spare != null && plan.DonorSpareRemoved > 0)
            {
                int leftToRemove = plan.DonorSpareRemoved;
                for (int i = donor.Spare.Count - 1; i >= 0 && leftToRemove > 0; i--)
                {
                    if (donor.Spare[i] > 0)
                    {
                        donor.Spare.RemoveAt(i);
                        leftToRemove--;
                    }
                }
            }

            // Update donor loaded rounds (writable field CarriedRifle.Rounds!)
            donor.Rounds = plan.DonorRemainingRounds;

            // Append scavenged magazines to receiver
            for (int i = 0; i < scavengeScratchMags.Count; i++)
            {
                recv.Spare.Add(scavengeScratchMags[i]);
            }
            scavengeScratchMags.Clear();

            roundsTaken = plan.TotalRoundsTaken;
            if (!TestLab.TestLabConfig.IsHeadless)
            {
                try { WeaponAudioManager.PlayJamClearClick(donor.transform.position); }
                catch (Exception ex) { ModDiagnostics.LogCaught("WeaponDropPickup.ScavengeSound", ex); }
            }
            return true;
        }

        /// <summary>
        /// Zero-alloc AI ammo scavenging: if an AI soldier is completely dry (0 spare mags, <=3 rounds)
        /// and stands within 2.6m of a compatible dropped gun, grab its magazines!
        /// </summary>
        public static bool TryAiScavengeAmmo(CombatBrain bot)
        {
            if (bot == null || !bot.Alive || bot.PlayerControlled || bot.Captive != CombatBrain.Captivity.None) return false;
            if (bot.Body == null || bot.Body.Rifle == null || bot.Body.Rifle.Def == null || bot.Body.Rifle.Launcher) return false;
            CarriedRifle held = bot.Body.Rifle;
            if (held.Rounds > 3) return false;
            if (held.Spare != null && held.Spare.Count > 0) return false;

            var gRecv = ResolveWeaponAmmoGroup(held);
            if (gRecv == AmmoCompatGroup.None) return false;

            Vector3 pos = TacticalCombatManager.SafePos(bot);
            const float maxDistSq = 2.65f * 2.65f;
            for (int i = WorldDroppedWeapons.Count - 1; i >= 0; i--)
            {
                CarriedRifle cand = WorldDroppedWeapons[i];
                if (cand == null || cand == held || cand.Held || cand.Stowed || IsSlungOnLivingOwner(cand)) continue;
                if (!cand.gameObject.activeInHierarchy) continue;
                if ((cand.transform.position - pos).sqrMagnitude > maxDistSq) continue;
                if (TryScavengeAmmo(bot, cand, out _))
                {
                    return true;
                }
            }
            return false;
        }

        [HarmonyPatch(typeof(Keys), nameof(Keys.Down))]
        private static class Patch_Keys_Down_ScavengeSuppress
        {
            private static bool Prefix(Keys.Act a, ref bool __result)
            {
                if (a == Keys.Act.Use && suppressUseKeyFrame == Time.frameCount)
                {
                    __result = false;
                    return false;
                }
                if (a == Keys.Act.SlowMotion && suppressSlowMoKeyFrame == Time.frameCount)
                {
                    __result = false;
                    return false;
                }
                return true;
            }
        }

        private static CarriedRifle ResolveReplacedSlot(CombatBrain actor, WeaponDef def, out int slotKind)
        {
            // slotKind: 0 = Primary, 1 = Sidearm, 2 = Shotgun, 3 = Launcher
            if (def.Pistol)
            {
                slotKind = 1;
                return actor.Sidearm;
            }
            if (def.Class == WeaponClass.Launcher || def.Lobbed)
            {
                slotKind = 3;
                return actor.Launcher;
            }
            if (def.Class == WeaponClass.Shotgun)
            {
                if (actor.Shotgun != null)
                {
                    slotKind = 2;
                    return actor.Shotgun;
                }
                if (actor.Primary != null)
                {
                    slotKind = 2;
                    return null; // Fits cleanly into free 3rd Shotgun slot
                }
                slotKind = 0;
                return null;
            }
            slotKind = 0;
            return actor.Primary;
        }

        /// <summary>
        /// Cleanly drops a CarriedRifle into the world so ANY soldier or player can pick it up.
        /// Detaches parent safely and preserves ammo, spare mags, and attached WeaponModSystem mods!
        /// </summary>
        public static bool DropWeaponToWorld(CombatBrain actor, CarriedRifle rifle, Vector3 toss, bool autoSwitchNext = false)
        {
            if (rifle == null) return false;
            try
            {
                ArenaTarget prevOwner = rifle.Owner ?? (actor != null ? actor.Body : null);
                bool wasStowed = rifle.Stowed;
                bool wasSlung = rifle.Slung;
                if (wasStowed) rifle.Unstow();
                else if (wasSlung) rifle.Restore(smooth: false);

                // Detach from soldier hierarchy so weapon persists independently even if soldier moves/despawns
                rifle.transform.SetParent(null, true);

                if (rifle.Held || rifle.Stowed || wasStowed || wasSlung)
                {
                    rifle.Drop(toss, false);
                }

                // Clear slot references on previous owner
                if (actor != null)
                {
                    if (actor.Primary == rifle) actor.Primary = null;
                    if (actor.Sidearm == rifle) actor.Sidearm = null;
                    if (actor.Shotgun == rifle) actor.Shotgun = null;
                    if (actor.Launcher == rifle) actor.Launcher = null;
                    if (actor.Body != null && actor.Body.Rifle == rifle)
                    {
                        actor.Body.Rifle = null;
                    }
                }

                // Remember previous owner so collisions are cleanly re-enabled when another soldier picks it up
                if (prevOwner != null)
                {
                    if (lastOwnerByRifleId.Count >= 256) lastOwnerByRifleId.Clear();
                    lastOwnerByRifleId[rifle.GetInstanceID()] = prevOwner;
                }

                rifle.Owner = null;
                WeaponModSystem.NotifyWeaponDroppedToGround(rifle);
                RegisterDropped(rifle);
                TacticalTelemetry.WeaponsDropped++;
                if (actor != null && !actor.PlayerControlled)
                {
                    TacticalCombatManager.NotifyAiWeaponDropped(actor, rifle);
                }

                if (autoSwitchNext && actor != null && actor.Body != null && actor.Body.Rifle == null)
                {
                    CarriedRifle next = actor.Primary ?? actor.Sidearm ?? actor.Shotgun ?? actor.Launcher;
                    if (next != null)
                    {
                        if (next.Stowed) next.Unstow();
                        actor.Body.Rifle = next;
                        WeaponModSystem.Instance?.OnWeaponSwapped(next);
                    }
                }

                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[WeaponDropPickup] Drop failed: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Picks up ANY loose CarriedRifle from the ground for a player or AI soldier,
        /// transferring ownership cleanly, preserving remaining ammo/mags, swapping old slot cleanly!
        /// </summary>
        public static bool PickupWorldWeapon(CombatBrain actor, CarriedRifle gun)
        {
            if (actor == null || !actor.Alive || actor.Body == null || !actor.Body.CanHoldRifle || actor.Body.Vehicle != null)
                return false;
            if (!IsLootableWeapon(gun) || IsSlungOnLivingOwner(gun))
                return false;

            try
            {
                WeaponDef def = gun.Def;
                if (def == null) return false;

                int gunId = gun.GetInstanceID();
                ArenaTarget prevOwner = gun.Owner;
                if (prevOwner == null)
                {
                    lastOwnerByRifleId.TryGetValue(gunId, out prevOwner);
                }
                lastOwnerByRifleId.Remove(gunId);

                // Cleanly detach from dead corpse / previous owner if still Held/Stowed/Slung on a dead body!
                if (gun.Stowed) gun.Unstow();
                if (gun.Held || gun.Slung)
                {
                    gun.transform.SetParent(null, true);
                    gun.Drop(Vector3.zero, false);
                }
                if (prevOwner != null)
                {
                    CombatBrain prevBrain = prevOwner.Brain;
                    if (prevBrain != null)
                    {
                        if (prevBrain.Primary == gun) prevBrain.Primary = null;
                        if (prevBrain.Sidearm == gun) prevBrain.Sidearm = null;
                        if (prevBrain.Shotgun == gun) prevBrain.Shotgun = null;
                        if (prevBrain.Launcher == gun) prevBrain.Launcher = null;
                    }
                    if (prevOwner.Rifle == gun) prevOwner.Rifle = null;
                    if (prevOwner != actor.Body)
                    {
                        SetOwnerCollisionsIgnored(gun, prevOwner, ignore: false);
                    }
                }

                // Determine target slot & drop existing weapon in that slot if already occupied
                CarriedRifle oldInSlot = ResolveReplacedSlot(actor, def, out int slotKind);

                // If currently holding another weapon that won't be dropped, stow it cleanly
                if (actor.Body.Rifle != null && actor.Body.Rifle != oldInSlot && actor.Body.Rifle.Held)
                {
                    actor.Body.Rifle.Stow();
                }

                if (oldInSlot != null && oldInSlot != gun)
                {
                    Transform ch = (actor.Body.Body != null && actor.Body.Body.Chest != null) ? actor.Body.Body.Chest.transform : actor.transform;
                    Vector3 toss = ch.right * 1.1f + ch.forward * 0.7f + Vector3.up * 0.5f;
                    DropWeaponToWorld(actor, oldInSlot, toss, autoSwitchNext: false);
                }

                // Re-parent, ignore collisions with the NEW owner's ragdoll, and transfer ownership cleanly!
                UnregisterDropped(gun);
                WeaponModSystem.NotifyWeaponPickedUp(gun);
                gun.Owner = actor.Body;
                SetOwnerCollisionsIgnored(gun, actor.Body, ignore: true);
                gun.transform.SetParent(actor.transform, true);
                gun.Holstered = false;
                gun.Restore(smooth: true);

                // Ensure at least 1 spare mag if completely empty so picked-up guns feel usable
                if (gun.Spare != null && gun.Spare.Count == 0 && gun.Loaded > 0)
                {
                    gun.Spare.Add(Mathf.Max(1, def.Magazine / 2));
                }

                switch (slotKind)
                {
                    case 1: actor.Sidearm = gun; break;
                    case 2: actor.Shotgun = gun; break;
                    case 3: actor.Launcher = gun; break;
                    default: actor.Primary = gun; break;
                }

                actor.Body.Rifle = gun;

                SoldierLook look = actor.GetComponent<SoldierLook>();
                if (look != null)
                {
                    try { look.FitMagazines(gun); }
                    catch (Exception ex) { ModDiagnostics.LogCaught("WeaponDropPickup.FitMagazines", ex); }
                }

                if (actor.PlayerControlled)
                {
                    WeaponModSystem.Instance?.OnWeaponSwapped(gun);
                    BattleDirector.Instance?.Notice?.Invoke($"Подобрано оружие: {def.Name} ({gun.Loaded}/{def.Magazine})");
                }
                else
                {
                    TacticalCombatManager.NotifyAiWeaponPickup(actor, gun, oldInSlot);
                }

                TacticalTelemetry.WeaponsPickedUp++;
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[WeaponDropPickup] Pickup failed: {ex.Message}");
                return false;
            }
        }

        private static void SetOwnerCollisionsIgnored(CarriedRifle gun, ArenaTarget owner, bool ignore)
        {
            if (gun == null || owner == null || owner.Body == null || owner.Body.Parts == null) return;
            BoxCollider s1 = refRifleShape != null ? refRifleShape(gun) : (fiRifleShape?.GetValue(gun) as BoxCollider);
            BoxCollider s2 = refRifleMagShape != null ? refRifleMagShape(gun) : (fiRifleMagShape?.GetValue(gun) as BoxCollider);
            if (s1 == null && s2 == null) return;
            foreach (HitZone p in owner.Body.Parts)
            {
                if (p != null && p.Shape != null)
                {
                    if (s1 != null) Physics.IgnoreCollision(s1, p.Shape, ignore);
                    if (s2 != null) Physics.IgnoreCollision(s2, p.Shape, ignore);
                }
            }
        }

        /// <summary>
        /// Finds the closest loose weapon eligible for a specific AI bot under WeaponPickupArbiterModel
        /// (skips weapons recently dropped by this bot and weapons claimed by another bot).
        /// </summary>
        public static CarriedRifle FindNearestLooseWeaponForBot(
            Vector3 pos,
            float maxRadius,
            int botId,
            WeaponPickupArbiterModel arbiter,
            float now,
            bool requireAmmo = true)
        {
            if (float.IsNaN(maxRadius) || float.IsInfinity(maxRadius) || maxRadius <= 0f) return null;
            if (float.IsNaN(pos.x) || float.IsInfinity(pos.x) || float.IsNaN(pos.y) || float.IsInfinity(pos.y) || float.IsNaN(pos.z) || float.IsInfinity(pos.z)) return null;
            CarriedRifle best = null;
            float bestSq = maxRadius * maxRadius;
            for (int i = WorldDroppedWeapons.Count - 1; i >= 0; i--)
            {
                CarriedRifle r = WorldDroppedWeapons[i];
                if (r == null) { WorldDroppedWeapons.RemoveAt(i); continue; }
                if (r.Held || r.Stowed || IsSlungOnLivingOwner(r) || !r.gameObject.activeInHierarchy)
                {
                    WorldDroppedWeapons.RemoveAt(i);
                    continue;
                }
                if (requireAmmo && r.Loaded <= 0 && (r.Spare == null || r.Spare.Count == 0)) continue;
                if (arbiter != null && !arbiter.CanBotTargetWeapon(botId, r.GetInstanceID(), now)) continue;
                float sq = (r.transform.position - pos).sqrMagnitude;
                if (sq < bestSq)
                {
                    bestSq = sq;
                    best = r;
                }
            }
            return best;
        }

        /// <summary>
        /// Finds the closest loose loaded weapon within radius (for AI scramble & fake-surrender ambushes).
        /// </summary>
        public static CarriedRifle FindNearestLooseWeapon(Vector3 pos, float maxRadius, bool requireAmmo = true)
        {
            if (float.IsNaN(maxRadius) || float.IsInfinity(maxRadius) || maxRadius <= 0f) return null;
            if (float.IsNaN(pos.x) || float.IsInfinity(pos.x) || float.IsNaN(pos.y) || float.IsInfinity(pos.y) || float.IsNaN(pos.z) || float.IsInfinity(pos.z)) return null;
            CarriedRifle best = null;
            float bestSq = maxRadius * maxRadius;
            for (int i = WorldDroppedWeapons.Count - 1; i >= 0; i--)
            {
                CarriedRifle r = WorldDroppedWeapons[i];
                if (r == null) { WorldDroppedWeapons.RemoveAt(i); continue; }
                if (r.Held || r.Stowed || IsSlungOnLivingOwner(r) || !r.gameObject.activeInHierarchy)
                {
                    WorldDroppedWeapons.RemoveAt(i);
                    continue;
                }
                if (requireAmmo && r.Empty) continue;
                float sq = (r.transform.position - pos).sqrMagnitude;
                if (sq < bestSq)
                {
                    bestSq = sq;
                    best = r;
                }
            }
            return best;
        }

        // Automatically register every dropped rifle in the scene (dead soldiers, disarmed POWs, shot hands, etc.)
        [HarmonyPatch(typeof(CarriedRifle), nameof(CarriedRifle.SetWeapon))]
        private static class Patch_CarriedRifle_SetWeapon
        {
            private static void Postfix(CarriedRifle __instance)
            {
                TrackKnownRifle(__instance);
            }
        }

        [HarmonyPatch(typeof(CarriedRifle), nameof(CarriedRifle.Drop))]
        private static class Patch_CarriedRifle_Drop
        {
            private static void Postfix(CarriedRifle __instance)
            {
                TrackKnownRifle(__instance);
                if (__instance != null && !__instance.Held && !__instance.Stowed && !IsSlungOnLivingOwner(__instance))
                {
                    RegisterDropped(__instance);
                }
            }
        }

        [HarmonyPatch(typeof(CarriedRifle), nameof(CarriedRifle.Restore))]
        private static class Patch_CarriedRifle_Restore
        {
            private static void Postfix(CarriedRifle __instance)
            {
                if (__instance != null && __instance.Held)
                {
                    UnregisterDropped(__instance);
                }
            }
        }
    }
}
