using System;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void TestOpticCalibrationModelInvariants()
        {
            ScopeOpticalCalibration[] all = OpticCalibrationModel.GetAllScopeCalibrations();
            Assert(all.Length == 7, $"Expected 7 calibrated magnified scopes, got {all.Length}");

            for (int i = 0; i < all.Length; i++)
            {
                ScopeOpticalCalibration cal = all[i];
                float alignedX = OpticCalibrationModel.GetAlignedLensCenterX(cal);
                Assert(Math.Abs(alignedX) < 0.0001f,
                    $"Optic {cal.OpticTypeId} must be centered on X=0 (got {alignedX:0.0000}m)");
                Assert(cal.IsUnobstructedAndSeated,
                    $"Optic {cal.OpticTypeId} failed seating check: OpticQuadZ={cal.OpticQuadZ:0.0000}, BodyRearZ={cal.BodyRearZ:0.0000}, ScopeCamZ={cal.ScopeCameraZ:0.0000}, BodyFrontZ={cal.BodyFrontZ:0.0000}");
                Assert(Math.Abs(cal.StudioReticleZ - cal.OpticQuadZ) < 0.003f,
                    $"Optic {cal.OpticTypeId} studio reticle Z drifted from combat quad Z");
            }

            Assert(OpticCalibrationModel.TryGetScopeCalibration(12, out var nvg) && Math.Abs(nvg.MwpOffsetY - (-0.0276f)) < 0.0005f,
                "NVG 1PN93 must seat its rail clamp at -0.0276m (no hovering)");
            Assert(!OpticCalibrationModel.TryGetScopeCalibration(2, out _),
                "Reflex sights must not appear in magnified scope calibration table");
        }

        private static void TestPickupKeybindSeparation()
        {
            // 1. Default T dedicated key while player binds LeanRight=E and leaves Use=E
            var r1 = PickupKeybindModel.ResolvePickupKey(PickupKeybindModel.KeyT, PickupKeybindModel.KeyE, PickupKeybindModel.KeyQ, PickupKeybindModel.KeyE);
            Assert(r1.EffectiveKey == PickupKeybindModel.KeyT && r1.UsesDedicatedKey && !r1.ConflictWithLeanResolved,
                "Dedicated T must win cleanly when LeanRight=E");
            Assert(!PickupKeybindModel.ShouldTriggerPickup(PickupKeybindModel.KeyE, PickupKeybindModel.KeyQ, PickupKeybindModel.KeyE, r1.EffectiveKey),
                "LeanRight (E) must NEVER trigger weapon pickup");
            Assert(PickupKeybindModel.ShouldTriggerPickup(PickupKeybindModel.KeyT, PickupKeybindModel.KeyQ, PickupKeybindModel.KeyE, r1.EffectiveKey),
                "T must trigger weapon pickup");

            // 2. User sets Auto (None) with Use=E and LeanRight=E -> auto-fallback to T & E blocked
            var r2 = PickupKeybindModel.ResolvePickupKey(PickupKeybindModel.KeyNone, PickupKeybindModel.KeyE, PickupKeybindModel.KeyQ, PickupKeybindModel.KeyE);
            Assert(r2.EffectiveKey == PickupKeybindModel.KeyT && r2.ConflictWithLeanResolved,
                "Auto mode with Use=LeanRight=E must fall back to T");
            Assert(!PickupKeybindModel.ShouldTriggerPickup(PickupKeybindModel.KeyE, PickupKeybindModel.KeyQ, PickupKeybindModel.KeyE, r2.EffectiveKey),
                "Auto mode must still block E when LeanRight=E");

            // 3. User sets Pickup=E while LeanRight=E -> E is strictly blocked, fallback to T
            var r3 = PickupKeybindModel.ResolvePickupKey(PickupKeybindModel.KeyE, PickupKeybindModel.KeyF, PickupKeybindModel.KeyQ, PickupKeybindModel.KeyE);
            Assert(r3.EffectiveKey == PickupKeybindModel.KeyT && r3.ConflictWithLeanResolved,
                "Even explicitly configured E must be blocked when LeanRight=E");

            // 4. LeanLeft (Q) also blocked & custom F/G honored
            var r4 = PickupKeybindModel.ResolvePickupKey(PickupKeybindModel.KeyF, PickupKeybindModel.KeyE, PickupKeybindModel.KeyQ, PickupKeybindModel.KeyE);
            Assert(r4.EffectiveKey == PickupKeybindModel.KeyF && !r4.ConflictWithLeanResolved,
                "Custom key F must be honored");
            Assert(!PickupKeybindModel.ShouldTriggerPickup(PickupKeybindModel.KeyQ, PickupKeybindModel.KeyQ, PickupKeybindModel.KeyE, PickupKeybindModel.KeyQ),
                "LeanLeft (Q) must NEVER trigger pickup");
        }

        private static void TestWeaponPickupArbiterNoLoops()
        {
            var arbiter = new WeaponPickupArbiterModel();
            var baseElig = new AiPickupEligibilityInput
            {
                IsAlive = true,
                IsPlayerControlled = false,
                IsArmed = false,
                IsWalking = true,
                CanHoldRifle = true
            };

            // Disqualifiers: treating, dragging, aiding, holding wound, own usable weapon
            var treating = baseElig; treating.IsTreating = true;
            Assert(!arbiter.CanBotScavengeFloorWeapon(treating, 1, 10f), "Treating bot must NOT grab floor guns");

            var dragging = baseElig; dragging.HasDraggingOrPatient = true;
            Assert(!arbiter.CanBotScavengeFloorWeapon(dragging, 1, 10f), "Dragging bot must NOT grab floor guns");

            var ownGun = baseElig; ownGun.HasOwnUsableStowedOrSlungWeapon = true;
            Assert(!arbiter.CanBotScavengeFloorWeapon(ownGun, 1, 10f), "Bot with own usable stowed/slung gun must NOT grab floor guns");

            // Ping-pong simulation: 2 bots, 2 guns (101, 102) over 30s
            int bot1 = 10, bot2 = 20;
            int gunA = 101, gunB = 102;
            Assert(arbiter.TryClaimWeapon(bot1, gunB, 10f), "Bot 1 must claim gunB");
            Assert(!arbiter.CanBotTargetWeapon(bot2, gunB, 11f), "Bot 2 must not steal gunB while Bot 1 claims it");

            arbiter.RecordBotPickedUpWeapon(bot1, gunB, gunA, 10f);
            // Immediately after swap: bot1 is on 5s cooldown AND gunA is ignored for 15s
            Assert(!arbiter.CanBotScavengeFloorWeapon(baseElig, bot1, 12f), "Bot 1 must honor 5s pickup cooldown");
            Assert(arbiter.CanBotScavengeFloorWeapon(baseElig, bot1, 16f), "Bot 1 cooldown must expire after 5s");
            Assert(!arbiter.CanBotTargetWeapon(bot1, gunA, 16f), "Bot 1 must ignore its dropped gunA for 15s");
            Assert(!arbiter.CanBotTargetWeapon(bot1, gunA, 24f), "Bot 1 must still ignore gunA at +14s");
            Assert(arbiter.CanBotTargetWeapon(bot1, gunA, 26f), "Ignore ring expires cleanly after 15s");

            // Bot 2 can target unclaimed gunB after bot 1 picked it up / dropped it elsewhere, then bot 1's claim expired
            Assert(arbiter.CanBotTargetWeapon(bot2, gunB, 17f), "Claim must expire cleanly after 6s");
        }

        private static void TestOperator12SlotCustomizationAndWeight()
        {
            Assert(OperatorLoadoutModel.SlotCatalog.Length == 12, "Must define all 12 OPERATOR slots");
            Assert(OperatorLoadoutModel.CamoNamesRu.Length == 8, "Must expose 8 tactical colorways");

            var store = new OperatorPresetStoreData();
            store.EnsureSlots();
            var p = store.Slots[0];
            p.HelmetStyle = 2; // Altyn
            p.HelmetColor = 6; // Ranger Green
            p.EyewearStyle = 2;
            p.EarproStyle = 1;
            p.FaceStyle = 2;
            p.TopStyle = 1;
            p.PatchStyle = 1;
            OperatorLoadoutModel.SetSlotValue(p, OperatorSlotId.Vest, 3); // Heavy assault
            Assert(p.ArmorTier == 3, "VestStyle must sync ArmorTier");
            p.VestColor = 7; // Urban Grey
            p.VestPouchPreset = 3; // MG Box
            p.HasChestPhone = true;
            p.HasChestRadio = true;
            p.HasIfakPouch = true;
            p.BackpackStyle = 3;
            p.BeltStyle = 1;
            p.GlovesStyle = 1;
            p.GlovesColor = 3;
            p.PantsStyle = 1;
            p.PantsColor = 6;
            p.BootsStyle = 1;

            float heavyKg = OperatorLoadoutModel.EvaluateGearWeightKg(p, 4.2f);
            var light = new OperatorProfile { HelmetStyle = 4, VestStyle = 0, BackpackStyle = 0, BeltStyle = 2, HasChestPhone = false, HasChestRadio = false, HasIfakPouch = false, HasNvg = false, GrenadeCount = 0 };
            float lightKg = OperatorLoadoutModel.EvaluateGearWeightKg(light, 2.8f);
            Assert(heavyKg > lightKg + 15f, $"Heavy kit ({heavyKg:0.0}kg) must outweigh light kit ({lightKg:0.0}kg)");

            // Round-trip serialization of all 12 slots
            string txt = OperatorLoadoutModel.SerializeStore(store);
            var restored = OperatorLoadoutModel.DeserializeStore(txt);
            var r = restored.Slots[0];
            Assert(r.HelmetStyle == 2 && r.HelmetColor == 6 && r.VestStyle == 3 && r.VestColor == 7
                && r.VestPouchPreset == 3 && r.BackpackStyle == 3 && r.PantsColor == 6 && r.GlovesColor == 3,
                "All 12 OPERATOR slots and colors must round-trip via INI serialization");

            // Backward compatibility: legacy INI v2 without new keys parses safely with valid defaults
            string legacyIni = "version=2\nactive_slot=0\n[slot_0]\ncallsign=LEGACY-1\nprimary=ak74m\n";
            var legacy = OperatorLoadoutModel.DeserializeStore(legacyIni);
            Assert(legacy.Slots[0].Callsign == "LEGACY-1" && legacy.Slots[0].HelmetStyle == 0 && legacy.Slots[0].VestStyle == 1,
                "Legacy INI v2 without 12-slot keys must load cleanly with valid defaults");
        }
    }
}
