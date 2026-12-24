using System;

namespace DummyWarMod.Simulation
{
    /// <summary>
    /// Steering and turret-drive constants in the units of the game's own Vehicle and GunMount.
    /// The game divides by SteerInertia and by the mount's inertia, so none of them may be zero.
    /// </summary>
    public struct VehicleDriveTuning
    {
        public float SteerInertia, SteerArms, MaxSteer;
        public float TurretInertia, TurretLaying, TurretDamping;

        public static VehicleDriveTuning For(VehicleTypeId type)
        {
            switch (type)
            {
                case VehicleTypeId.Tank_T72B3:
                    return new VehicleDriveTuning { SteerInertia = 1f, SteerArms = 300f, MaxSteer = 9f, TurretInertia = 14f, TurretLaying = 2600f, TurretDamping = 340f };
                case VehicleTypeId.IFV_BMP2M:
                    return new VehicleDriveTuning { SteerInertia = 1f, SteerArms = 300f, MaxSteer = 9f, TurretInertia = 8f, TurretLaying = 2600f, TurretDamping = 240f };
                case VehicleTypeId.APC_BTR82A:
                    return new VehicleDriveTuning { SteerInertia = 1.6f, SteerArms = 700f, MaxSteer = 28f, TurretInertia = 7f, TurretLaying = 2500f, TurretDamping = 220f };
                default:
                    return new VehicleDriveTuning { SteerInertia = 0.9f, SteerArms = 600f, MaxSteer = 31f, TurretInertia = 4f, TurretLaying = 1700f, TurretDamping = 130f };
            }
        }

        /// <summary>One step of the game's turret equation with a gunner on the handles. Angles in degrees.</summary>
        public static void StepTurret(float inertia, float laying, float damping, float handTorque,
            float wantYaw, float dt, ref float yaw, ref float yawVelocity)
        {
            const float rad = 0.0174532925f;
            float torque = laying * (wantYaw - yaw) * rad - damping * yawVelocity * rad
                - 8f * yawVelocity * rad + handTorque * 0.15f;
            yawVelocity += torque / inertia * dt / rad;
            yaw += yawVelocity * dt;
        }
    }

    /// <summary>Holds a standing man where he stopped on a slope. Metres, seconds, horizontal axis only.</summary>
    public static class SlopeHoldModel
    {
        public const float Stiffness = 45f, Damping = 9f, MaxAccel = 7f;
        public const float SlopeNormalY = 0.997f, ReleaseDistance = 0.45f, ReleaseSpeed = 0.9f;

        public static bool IsSlope(float normalY) => normalY < SlopeNormalY;

        /// <summary>A push, a blast or a moving floor carries him away: let go instead of dragging him back.</summary>
        public static bool MustRelease(float dx, float dz, float vx, float vz)
            => dx * dx + dz * dz > ReleaseDistance * ReleaseDistance || vx * vx + vz * vz > ReleaseSpeed * ReleaseSpeed;

        public static void Accel(float dx, float dz, float vx, float vz, out float ax, out float az)
        {
            ax = dx * Stiffness - vx * Damping;
            az = dz * Stiffness - vz * Damping;
            float m = (float)Math.Sqrt(ax * ax + az * az);
            if (m <= MaxAccel) return;
            ax *= MaxAccel / m;
            az *= MaxAccel / m;
        }
    }
}
