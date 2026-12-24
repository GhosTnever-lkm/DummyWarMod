using System;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void TestNativeVehicleDriveTuning()
        {
            var types = new[] { VehicleTypeId.Tank_T72B3, VehicleTypeId.APC_BTR82A, VehicleTypeId.IFV_BMP2M, VehicleTypeId.ArmoredCar_TigrM };
            foreach (var type in types)
            {
                var t = VehicleDriveTuning.For(type);
                Assert(t.SteerInertia > 0f && t.SteerArms > 0f && t.MaxSteer > 0f, type + ": the game divides by steering inertia");
                float yaw = 0f, velocity = 0f, peak = 0f, readyAt = -1f;
                for (int i = 0; i < 200; i++)
                {
                    VehicleDriveTuning.StepTurret(t.TurretInertia, t.TurretLaying, t.TurretDamping, 60f, 60f, 0.02f, ref yaw, ref velocity);
                    peak = Math.Max(peak, yaw);
                    if (readyAt < 0f && Math.Abs(60f - yaw) < 4f) readyAt = i * 0.02f;
                }
                Assert(readyAt >= 0f && readyAt < 2f, type + ": turret must reach its firing window, at " + readyAt);
                Assert(Math.Abs(60f - yaw) < 1f && peak < 72f, type + ": turret must settle, yaw " + yaw + " peak " + peak);
            }

            float oldYaw = 0f, oldVelocity = 0f;
            for (int i = 0; i < 200; i++) VehicleDriveTuning.StepTurret(0.45f, 1.8f, 6.5f, 60f, 60f, 0.02f, ref oldYaw, ref oldVelocity);
            Assert(Math.Abs(60f - oldYaw) > 4f, "Regression guard: the former drive never reached the firing window");
        }

        private static void TestSlopeHold()
        {
            Assert(!SlopeHoldModel.IsSlope(1f) && SlopeHoldModel.IsSlope(0.96f), "Flat ground is left alone");
            Assert(SlopeHoldModel.MustRelease(0.6f, 0f, 0f, 0f) && SlopeHoldModel.MustRelease(0f, 0f, 1.2f, 0f), "A push must not be fought");
            float x = 0f, v = 0f;
            for (int i = 0; i < 500; i++)
            {
                SlopeHoldModel.Accel(-x, 0f, v, 0f, out float ax, out _);
                v += (1.2f + ax) * 0.02f;
                x += v * 0.02f;
            }
            Assert(Math.Abs(v) < 0.01f && Math.Abs(x) < 0.12f, "Downhill drift must stop, x=" + x + " v=" + v);
        }

        private static void TestNewAttachmentsSurviveSanitize()
        {
            var p = new OperatorProfile { Muzzle = 7, Grip = 7, Laser = 4, Flashlight = 3, MagAmmo = 6, Barrel = 4, Stock = 5, Handguard = 5 };
            p.Sanitize();
            Assert(p.Muzzle == 7 && p.Grip == 7 && p.Laser == 4 && p.Flashlight == 3 && p.MagAmmo == 6
                && p.Barrel == 4 && p.Stock == 5 && p.Handguard == 5, "New modules must survive saving");
            Assert(OperatorLoadoutModel.MuzzlePricesRub.Length == 8 && OperatorLoadoutModel.GripPricesRub.Length == 8
                && OperatorLoadoutModel.MagAmmoPricesRub.Length == 7 && OperatorLoadoutModel.HandguardPricesRub.Length == 6
                && OperatorLoadoutModel.StockPricesRub.Length == 6, "Every new module needs a price");
            p.Muzzle = 99;
            p.Sanitize();
            Assert(p.Muzzle == 7, "Out of range is clamped");
        }
    }
}
