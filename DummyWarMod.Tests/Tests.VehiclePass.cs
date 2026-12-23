using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static VehicleAiInput VehicleContact(VehicleTypeId type, float range)
        {
            var spec = VehicleModel.GetSpec(type);
            return new VehicleAiInput
            {
                Spec = spec, CurrentHp = spec.MaxHp, DeltaTime = 0.1f,
                TargetKind = VehicleAiTargetKind.Infantry, HasLineOfSight = true,
                TargetPos = new SimVec3(0f, spec.TurretPivotY, range), NearestFriendlyToTargetDist = 50f
            };
        }

        private static void TestVehicleCrewRoles()
        {
            var tank = VehicleContact(VehicleTypeId.Tank_T72B3, 40f);
            tank.HasLineOfSight = false;
            var hold = VehicleAiModel.Step(tank);
            Assert(!hold.ShouldFire && hold.DesiredThrottle == 0f, "Tank should hold its lane through smoke");
            var apc = VehicleContact(VehicleTypeId.APC_BTR82A, 60f);
            Assert(VehicleAiModel.Step(apc).DesiredThrottle > 0f, "APC must close without dismounts");
            apc.FriendlyNearby = true;
            var cover = VehicleAiModel.Step(apc);
            Assert(cover.ShouldFire && cover.DesiredThrottle == 0f, "APC must stop and cover the dismounts");
            var bmp = VehicleContact(VehicleTypeId.IFV_BMP2M, 35f);
            bmp.FriendlyNearby = true;
            bmp.FriendlyAdvance = 9f;
            Assert(VehicleAiModel.Step(bmp).DesiredThrottle > 0f, "IFV must follow its infantry screen");
            bmp.FriendlyAdvance = 2f;
            Assert(VehicleAiModel.Step(bmp).DesiredThrottle == 0f, "IFV must not overtake the screen");
            var car = VehicleContact(VehicleTypeId.ArmoredCar_TigrM, 30f);
            car.RelocationTurn = -1f;
            var flank = VehicleAiModel.Step(car);
            Assert(flank.DesiredSteer < 0f && flank.DesiredThrottle > 0f, "Tigr must change position");
            var truck = VehicleContact(VehicleTypeId.Guntruck_UralZU23, 36f);
            Assert(VehicleAiModel.Step(truck).IsRetreating, "ZU should open the range");
            truck = VehicleContact(VehicleTypeId.Guntruck_UralZU23, 72f);
            var support = VehicleAiModel.Step(truck);
            Assert(support.ShouldFire && support.DesiredThrottle == 0f, "ZU should fire from standoff");
            Assert(VehicleAiModel.TargetCost(tank.Spec.TypeId, VehicleAiTargetKind.EnemyVehicle, 50f, true) < 30f
                && VehicleAiModel.TargetCost(car.Spec.TypeId, VehicleAiTargetKind.EnemyVehicle, 50f, true) > 50f,
                "Tank and car must not select the same target by default");
        }

        private static void TestVehicleMobility()
        {
            foreach (var id in VehicleModel.AllTypes)
            {
                var input = VehicleContact(id, 55f);
                var spec = input.Spec;
                var low = VehicleModel.EvaluateHit(spec, ArmorFace.Side, 30f, 260f, spec.MaxHp, 0.25f);
                var high = VehicleModel.EvaluateHit(spec, ArmorFace.Side, 30f, 260f, spec.MaxHp, 0.75f);
                Assert(VehicleModel.DriveScale(low.MobilityLoss) == 0f && high.MobilityLoss == 0f, "Running gear zone: " + id);
                input.ObstacleAhead = true;
                input.AvoidanceTurn = -1f;
                var avoid = VehicleAiModel.Step(input);
                Assert(avoid.DesiredThrottle < 0f && avoid.DesiredSteer < 0f, "Must avoid to left: " + id);
                input.RearBlocked = true;
                Assert(VehicleAiModel.Step(input).DesiredThrottle == 0f, "Do not back into wall: " + id);
                input.Immobilized = true;
                var stopped = VehicleAiModel.Step(input);
                Assert(stopped.DesiredThrottle == 0f && stopped.DesiredSteer == 0f && stopped.ShouldFire, "Disabled chassis must retain gun: " + id);
                input.NearestFriendlyToTargetDist = 0f;
                Assert(!VehicleAiModel.Step(input).ShouldFire, "Ally at hit point blocks fire: " + id);
            }
            var tank = VehicleModel.GetSpec(VehicleTypeId.Tank_T72B3);
            var direct = VehicleModel.EvaluateHit(tank, ArmorFace.Rear, 70f, 120f, tank.MaxHp, 0.42f);
            var angled = VehicleModel.EvaluateHit(tank, ArmorFace.Rear, 70f, 120f, tank.MaxHp, 0.42f, 0.5f);
            Assert(direct.MobilityLoss > 0f && !angled.Penetrated && angled.MobilityLoss == 0f, "Engine requires a penetrative hit");
        }
    }
}
