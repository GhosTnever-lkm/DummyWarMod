using System;
using System.IO;

namespace DummyWarMod.Simulation
{
    /// <summary>Optional FIT1 block between ART1 and ART2. Positions use Unity's local space.</summary>
    internal sealed class WeaponAssembly
    {
        internal const int HeaderBytes = 44;
        internal readonly float JointZ, JointY, Start, End, CenterY, Radius, GripZ, RailZ, RailY, Shoulder;
        private readonly byte[] roles;
        private static readonly string[] Names = { null, "FactoryStock_", "Handguard_", "RearSight_", "FixedGrip_", "FactoryTip_", "Bolt" };

        private WeaponAssembly(BinaryReader br, int count)
        {
            JointZ = br.ReadSingle(); JointY = br.ReadSingle();
            Start = br.ReadSingle(); End = br.ReadSingle(); CenterY = br.ReadSingle(); Radius = br.ReadSingle();
            GripZ = br.ReadSingle(); RailZ = br.ReadSingle(); RailY = br.ReadSingle(); Shoulder = br.ReadSingle();
            roles = br.ReadBytes(count);
        }

        internal string Name(int i)
        {
            byte role = roles[i];
            return role == 0 || role == 6 ? Names[role] : Names[role] + i;
        }

        internal static WeaponAssembly Read(BinaryReader br, int count)
        {
            if (count < 1 || count > 64 || br.ReadUInt32() != 0x31544946) throw new InvalidDataException("Invalid FIT1 header");
            var data = new WeaponAssembly(br, count);
            if (data.roles.Length != count || data.roles[0] != 0 ||
                !(Math.Abs(data.JointZ) <= 1f && Math.Abs(data.JointY) <= .3f && Math.Abs(data.CenterY) <= .3f
                && Math.Abs(data.RailZ) <= 1f && Math.Abs(data.RailY) <= .3f && Math.Abs(data.GripZ) <= 1.5f
                && data.Shoulder >= 0 && data.Shoulder < 1.6f && data.Start >= -.5f && data.End >= data.Start
                && data.End < 1.6f && data.Radius >= 0 && data.Radius <= .1f))
                throw new InvalidDataException("Invalid FIT1 seats");
            for (int i = 0; i < count; i++)
                if (data.roles[i] >= Names.Length) throw new InvalidDataException("Unknown FIT1 part");
            return data;
        }
    }
}
