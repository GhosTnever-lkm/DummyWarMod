using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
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

        public CarriedRifle HoveredWeapon { get; private set; }
        public string PickupPromptText { get; private set; }

        private float nextHoverScan;
        private float lastPickupAt = -10f;
        private static readonly FieldInfo fiRifleShape = AccessTools.Field(typeof(CarriedRifle), "shape");
        private static readonly FieldInfo fiRifleMagShape = AccessTools.Field(typeof(CarriedRifle), "magazineShape");

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (Instance == this) Instance = null;
        }

        private void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            WorldDroppedWeapons.Clear();
            HoveredWeapon = null;
            PickupPromptText = null;
        }

        public static void RegisterDropped(CarriedRifle rifle)
        {
            if (rifle == null) return;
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
                    Camera cam = dir.View != null ? dir.View : Camera.main;
                    Vector3 fwd = cam != null ? cam.transform.forward : player.transform.forward;
                    Vector3 toss = fwd * 2.6f + Vector3.up * 0.9f;
                    string wName = held.Def != null ? held.Def.Name : "Оружие";
                    if (DropWeaponToWorld(player, held, toss, autoSwitchNext: true))
                    {
                        dir.Notice?.Invoke($"Выброшено: {wName}  (подобрать любое оружие на земле — [E])");
                    }
                }
                else
                {
                    dir.Notice?.Invoke("В руках нет оружия для сброса");
                }
            }

            // 2. Scan for pickable loose weapon in front of player (6x/sec)
            if (Time.unscaledTime >= nextHoverScan)
            {
                nextHoverScan = Time.unscaledTime + 0.14f;
                UpdateHoveredWeapon(dir, player);
            }

            // 3. Pick up hovered weapon on E (Keys.Act.Use)
            if (!Autopilot.AutopilotManager.IsActive
                && HoveredWeapon != null
                && Time.unscaledTime - lastPickupAt > 0.35f
                && Keys.Down(Keys.Act.Use))
            {
                CarriedRifle targetGun = HoveredWeapon;
                if (PickupWorldWeapon(player, targetGun))
                {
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
            Camera cam = dir.View != null ? dir.View : Camera.main;
            if (cam == null) return;

            Vector3 camPos = cam.transform.position;
            Vector3 camFwd = cam.transform.forward;
            Vector3 playerPos = TacticalCombatManager.SafePos(player);

            CarriedRifle best = null;
            float bestScore = float.MaxValue;

            for (int i = WorldDroppedWeapons.Count - 1; i >= 0; i--)
            {
                CarriedRifle r = WorldDroppedWeapons[i];
                if (r == null) { WorldDroppedWeapons.RemoveAt(i); continue; }
                if (r.Held || r.Stowed) { WorldDroppedWeapons.RemoveAt(i); continue; }
                if (!r.gameObject.activeInHierarchy) continue;

                Vector3 wPos = r.transform.position;
                float distPlayer = Vector3.Distance(playerPos, wPos);
                if (distPlayer > 2.85f) continue;

                Vector3 toW = wPos - camPos;
                float distCam = toW.magnitude;
                if (distCam < 0.15f || distCam > 4.2f) continue;

                float angle = Vector3.Angle(camFwd, toW / distCam);
                if (angle > 48f) continue;

                float score = angle * 0.08f + distPlayer;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = r;
                }
            }

            if (best != null && best.Def != null)
            {
                HoveredWeapon = best;
                string keyLbl = Keys.Label(Keys.Act.Use);
                string curName = (player.Body.Rifle != null && player.Body.Rifle.Def != null) ? player.Body.Rifle.Def.Name : null;
                string swapHint = string.IsNullOrEmpty(curName) ? "" : $"  (заменит {curName})";
                PickupPromptText = $"[{keyLbl}] Подобрать {best.Def.Name}  ({best.Loaded}/{best.Def.Magazine}){swapHint}";
            }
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
                if (rifle.Stowed) rifle.Unstow();

                // Detach from soldier hierarchy so weapon persists independently even if soldier moves/despawns
                rifle.transform.SetParent(null, true);

                if (rifle.Held || rifle.Stowed)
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

                rifle.Owner = null;
                RegisterDropped(rifle);
                TacticalTelemetry.WeaponsDropped++;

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
            if (actor == null || actor.Body == null || gun == null || gun.Held || gun.Stowed)
                return false;

            try
            {
                WeaponDef def = gun.Def;
                if (def == null) return false;

                ArenaTarget prevOwner = gun.Owner;
                ReenableOwnerCollisions(gun, prevOwner);

                // Determine target slot & drop existing weapon in that slot if already occupied
                CarriedRifle oldInSlot = null;
                if (def.Pistol)
                {
                    oldInSlot = actor.Sidearm;
                }
                else if (def.Class == WeaponClass.Launcher || def.Lobbed)
                {
                    oldInSlot = actor.Launcher;
                }
                else if (def.Class == WeaponClass.Shotgun && actor.Primary != null && actor.Shotgun == null)
                {
                    oldInSlot = null; // Fits cleanly in 3rd slot!
                }
                else
                {
                    oldInSlot = actor.Primary;
                }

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

                // Re-parent and transfer ownership cleanly!
                UnregisterDropped(gun);
                gun.Owner = actor.Body;
                gun.transform.SetParent(actor.transform, true);
                gun.Holstered = false;
                gun.Restore(smooth: true);

                // Ensure at least 1 spare mag if completely empty so picked-up guns feel usable
                if (gun.Spare != null && gun.Spare.Count == 0 && gun.Loaded > 0)
                {
                    gun.Spare.Add(Mathf.Max(1, def.Magazine / 2));
                }

                if (def.Pistol)
                {
                    actor.Sidearm = gun;
                }
                else if (def.Class == WeaponClass.Launcher || def.Lobbed)
                {
                    actor.Launcher = gun;
                }
                else if (def.Class == WeaponClass.Shotgun && actor.Primary != null && actor.Shotgun == null)
                {
                    actor.Shotgun = gun;
                }
                else
                {
                    actor.Primary = gun;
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

                TacticalTelemetry.WeaponsPickedUp++;
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[WeaponDropPickup] Pickup failed: {ex.Message}");
                return false;
            }
        }

        private static void ReenableOwnerCollisions(CarriedRifle gun, ArenaTarget oldOwner)
        {
            if (gun == null || oldOwner == null || oldOwner.Body == null || oldOwner.Body.Parts == null) return;
            BoxCollider s1 = fiRifleShape?.GetValue(gun) as BoxCollider;
            BoxCollider s2 = fiRifleMagShape?.GetValue(gun) as BoxCollider;
            if (s1 == null && s2 == null) return;
            foreach (HitZone p in oldOwner.Body.Parts)
            {
                if (p != null && p.Shape != null)
                {
                    if (s1 != null) Physics.IgnoreCollision(s1, p.Shape, false);
                    if (s2 != null) Physics.IgnoreCollision(s2, p.Shape, false);
                }
            }
        }

        /// <summary>
        /// Finds the closest loose loaded weapon within radius (for AI scramble & fake-surrender ambushes).
        /// </summary>
        public static CarriedRifle FindNearestLooseWeapon(Vector3 pos, float maxRadius, bool requireAmmo = true)
        {
            CarriedRifle best = null;
            float bestSq = maxRadius * maxRadius;
            for (int i = WorldDroppedWeapons.Count - 1; i >= 0; i--)
            {
                CarriedRifle r = WorldDroppedWeapons[i];
                if (r == null) { WorldDroppedWeapons.RemoveAt(i); continue; }
                if (r.Held || r.Stowed || !r.gameObject.activeInHierarchy)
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
        [HarmonyPatch(typeof(CarriedRifle), nameof(CarriedRifle.Drop))]
        private static class Patch_CarriedRifle_Drop
        {
            private static void Postfix(CarriedRifle __instance)
            {
                if (__instance != null && !__instance.Held && !__instance.Stowed)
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
