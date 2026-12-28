using System;
using System.Collections.Generic;
using CombatSandbox.Demo;
using DummyWarMod.Simulation;
using UnityEngine;

namespace DummyWarMod.Weapons
{
    // All coordinates are rifle-local. Cache the costly triangle pass, never the player's choices.
    internal struct WeaponMountLayout
    {
        private static readonly Dictionary<(RifleKit, string, bool), WeaponMountLayout> cache =
            new Dictionary<(RifleKit, string, bool), WeaponMountLayout>();
        internal string Id;
        internal Vector3 Top, Muzzle, Right, Left, Bottom, Mag, Joint, Guard, Accessory;
        internal float StockLength, StockRadius, GuardLength, GuardRadius;
        internal bool Pistol;
        internal WeaponAssembly Assembly;
        internal Vector3 BarrelSeat(bool changed) => changed && Assembly != null && Assembly.Shoulder > 0f
            ? new Vector3(Muzzle.x, Muzzle.y, Assembly.Shoulder) : Muzzle;
        internal static void ClearCache() { cache.Clear(); WeaponMeshRegionStripper.ClearCache(); }

        internal static WeaponMountLayout For(RifleKit kit, WeaponDef def, bool optic, HandguardType guard = HandguardType.Stock)
        {
            string id = def?.Id ?? "";
            var key = (kit, id, optic);
            if (kit == null || !cache.TryGetValue(key, out var fit))
            {
                fit = Measure(kit, def, id, optic);
                if (kit != null && kit.Pieces != null && kit.Pieces.Length > 0) cache[key] = fit;
            }
            if (guard != HandguardType.Stock && AttachmentCatalog.IsHandguardCompatible(def, guard)) fit.UseGuard(guard);
            return fit;
        }

        private void UseGuard(HandguardType type)
        {
            bool carbon = type == HandguardType.Carbon_FreeFloat;
            bool quad = type == HandguardType.Tactical_QuadRail;
            if (Assembly != null && Assembly.End > Assembly.Start)
            {
                // The tube occupies the complete seat left by the factory fore-end.
                float rear = type == HandguardType.Ribbed_Polymer ? 0.083f : type == HandguardType.Walnut_Classic ? 0.0835f : 0.084f;
                float front = carbon ? 0.104f : quad || type == HandguardType.B30_Rail ? 0.082f : 0.083f;
                GuardLength = (Assembly.End - Assembly.Start + .002f) / (rear + front);
                GuardRadius = Assembly.Radius / 0.025f;
                Guard = new Vector3(Muzzle.x, Assembly.CenterY, Assembly.Start - .001f + rear * GuardLength);
                // Small flat pads cut across the vents. Only the clamp lips extend beyond them.
                float pad = (quad ? .0293f : carbon ? .0285f : type == HandguardType.B30_Rail ? .0268f :
                    type == HandguardType.Honeycomb ? .0265f : .0245f) * GuardRadius;
                float side = (quad ? .0293f : type == HandguardType.B30_Rail ? .0275f : .026f) * GuardRadius;
                float z0 = Assembly.Start, z1 = Assembly.End;
                float dz = Mathf.Min(0.048f, (z1 - z0) * .30f);
                float center = .5f * (z0 + z1);
                Bottom = new Vector3(Guard.x, Guard.y - pad, center + (carbon ? .031f * GuardLength : 0f));
                Right = new Vector3(Guard.x + side, Guard.y, center + dz);
                Left = new Vector3(Guard.x - side, Guard.y, center + dz);
                Accessory = new Vector3(Guard.x - side, Guard.y, center - dz);
                return;
            }
            float halfWidth = (quad ? 0.0295f : carbon ? 0.024f : 0.026f) * GuardRadius;
            float depth = (quad ? 0.0306f : carbon ? 0.028f : 0.023f) * GuardRadius;
            // Handguards are sleeves on monolithic models. Keep the lower rail
            // outside the existing fore-end rather than burying the grip inside it.
            Guard.y = Mathf.Min(Guard.y, Bottom.y + depth - 0.002f);
            Bottom = Guard + new Vector3(0f, -depth, carbon ? 0.045f * GuardLength : 0f);
            float z = Guard.z + 0.044f * GuardLength;
            Right = new Vector3(Guard.x + halfWidth, Guard.y, z);
            Left = new Vector3(Guard.x - halfWidth, Guard.y, z);
            Accessory = new Vector3(Mathf.Min(Accessory.x, Guard.x - halfWidth), Accessory.y, Accessory.z);
        }

        internal Vector3 MagazineScale(string part, Vector3 original)
        {
            if (Id == "p90") return new Vector3(original.x * 1.02f, original.y * 1.02f, original.z * 1.08f);
            bool drum = Id == "pkp" || Id == "pkm" || Id == "m249" || Id == "m60" || Id.StartsWith("rpk", StringComparison.OrdinalIgnoreCase)
                || part.IndexOf("drum", StringComparison.OrdinalIgnoreCase) >= 0;
            return new Vector3(original.x * 1.05f, original.y * (drum ? 1.06f : 1.24f), original.z * (drum ? 1.05f : 1.04f));
        }

        internal Vector3 StockAnchor(StockType stock)
        {
            // All furniture uses the same front plate. Its lip seats just inside the joint.
            return Joint + new Vector3(0f, -0.006f * StockRadius, 0.0015f - 0.032f * StockLength);
        }

        private static bool Body(RifleKit.Piece p, bool optic)
        {
            if (p == null || p.Mesh == null) return false;
            string name = p.Name;
            return !string.Equals(name, "Magazine", StringComparison.OrdinalIgnoreCase) && name != "Internals"
                && name != "BoreAndPort" && name != "ChamberBullet" && name != "ChamberBrass" && name != "TritiumSights"
                && !(optic && WeaponModSystem.IsStockOpticPieceName(name))
                && !(name != null && name.StartsWith("FixedGrip_", StringComparison.Ordinal));
        }

        private static WeaponMountLayout Measure(RifleKit kit, WeaponDef def, string id, bool optic)
        {
            bool pistol = def != null && def.Pistol;
            var pieces = kit != null ? kit.Pieces : null;
            var assembly = ExternalWeaponMeshLoader.AssemblyFor(id, pieces);
            float lo = float.MaxValue, hi = float.MinValue;
            Vector3? mag = null;
            if (pieces != null) foreach (var p in pieces)
            {
                if (p == null || p.Mesh == null) continue;
                if (string.Equals(p.Name, "Magazine", StringComparison.OrdinalIgnoreCase)) mag = p.Position + p.Mesh.bounds.center;
                if (!Body(p, optic)) continue;
                lo = Mathf.Min(lo, p.Position.z + p.Mesh.bounds.min.z);
                hi = Mathf.Max(hi, p.Position.z + p.Mesh.bounds.max.z);
            }
            bool measured = kit != null && kit.Muzzle.z > 0.01f;
            Vector3 bore = measured ? kit.Muzzle : new Vector3(0f, pistol ? 0.042f : 0.055f, pistol ? 0.16f : 0.65f);
            if (hi <= lo + 0.05f) { lo = pistol ? -0.04f : -0.29f; hi = bore.z; }
            float length = hi - lo;
            float x = bore.x, y = bore.y;
            float railZ = lo + length * (pistol ? 0.32f : 0.39f);
            // Keep the footprint off rear posts, raised feed covers and front furniture.
            switch (id)
            {
                case "p90": railZ = 0.105f; break;
                case "mp7": railZ = -0.022f; break;
                case "svd": railZ = 0.098f; break;
                case "m60": railZ = 0.055f; break;
                case "vector": railZ = 0.093f; break;
                case "awm": case "dvl10": railZ = 0.036f; break;
                case "saiga12": railZ = 0.085f; break;
            }
            float gripZ = Mathf.Clamp(measured ? kit.Support.z : 0.29f, lo + length * 0.615f, lo + length * 0.73f);
            // Calibrated accessory zones for short fore-ends, long magazines and bipod stocks.
            switch (id)
            {
                case "ak74m": gripZ = 0.306f; break;
                case "aks74u": gripZ = 0.298f; break;
                case "vector": gripZ = 0.278f; break;
                case "mp7": gripZ = 0.108f; break;
                case "awm": gripZ = 0.275f; break;
                case "dvl10": gripZ = 0.250f; break;
                case "m82": gripZ = 0.257f; break;
                case "rpk74": gripZ = 0.311f; break;
                case "m249": gripZ = 0.340f; break;
            }
            float tacZ = pistol ? hi - 0.044f : Mathf.Min(gripZ + 0.047f, hi - 0.067f);
            if (id == "mp7") tacZ = 0.076f;
            if (id == "aks74u") tacZ = 0.316f;
            if (assembly != null)
            {
                railZ = assembly.RailZ;
                if (!pistol)
                {
                    gripZ = assembly.GripZ;
                    tacZ = assembly.End > assembly.Start ? Mathf.Min(gripZ + .046f, assembly.End - .025f) : gripZ;
                }
            }
            float span = pistol ? 0.015f : 0.032f;
            var rail = new MountSurface(x, railZ, span, true);
            var under = new MountSurface(x, pistol ? tacZ : gripZ, 0.017f, false);
            // A vent along the seam can expose the inner barrel to a centre probe.
            var underL = new MountSurface(x - 0.007f, pistol ? tacZ : gripZ, 0.017f, false);
            var underR = new MountSurface(x + 0.007f, pistol ? tacZ : gripZ, 0.017f, false);
            var right = new MountSurface(y, tacZ, 0.016f, true);
            var left = new MountSurface(y, tacZ, 0.016f, false);
            // Behind the lamp on the left side, clear of its longest body.
            float accZ = tacZ - 0.090f;
            var accessory = new MountSurface(y, accZ, 0.022f, false);
            var fit = new WeaponMountLayout { Id = id, Pistol = pistol, Assembly = assembly,
                Muzzle = assembly != null ? bore : new Vector3(x, y, hi - 0.003f) };
            if (pieces != null) foreach (var p in pieces)
            {
                if (!Body(p, optic)) continue;
                Mesh m = WeaponMeshRegionStripper.Fit(p.Mesh, p.Position, fit, optic, false, true);
                var vertices = m.vertices;
                int[] tris = m.triangles;
                for (int i = 0; i < tris.Length; i += 3)
                {
                    Vector3 a = vertices[tris[i]] + p.Position, b = vertices[tris[i+1]] + p.Position, c = vertices[tris[i+2]] + p.Position;
                    rail.Add(a.x,a.z,a.y, b.x,b.z,b.y, c.x,c.z,c.y);
                    under.Add(a.x,a.z,a.y, b.x,b.z,b.y, c.x,c.z,c.y);
                    underL.Add(a.x,a.z,a.y, b.x,b.z,b.y, c.x,c.z,c.y);
                    underR.Add(a.x,a.z,a.y, b.x,b.z,b.y, c.x,c.z,c.y);
                    right.Add(a.y,a.z,a.x, b.y,b.z,b.x, c.y,c.z,c.x);
                    left.Add(a.y,a.z,a.x, b.y,b.z,b.x, c.y,c.z,c.x);
                    accessory.Add(a.y,a.z,a.x, b.y,b.z,b.x, c.y,c.z,c.x);
                }
            }
            float top = rail.Read(y + (pistol ? 0.014f : 0.032f));
            float bottom = under.Read(y - (pistol ? 0.026f : 0.028f));
            bottom = Mathf.Min(bottom, Mathf.Min(underL.Read(bottom), underR.Read(bottom)));
            // The side bracket on the AK-74M is higher than the cover at x=0.
            if (id == "ak74m" && optic && assembly == null) top = Mathf.Max(top, y + 0.049f);
            fit.Top = new Vector3(x, assembly != null ? assembly.RailY : top - 0.001f, railZ);
            fit.Bottom = new Vector3(x, bottom, gripZ);
            fit.Mag = mag ?? new Vector3(x, y - 0.079f, railZ + 0.03f);
            float rx = right.Read(x + 0.016f), lx = left.Read(x - 0.016f);
            fit.Right = new Vector3(rx, y, tacZ);
            fit.Left = new Vector3(lx, y, tacZ);
            fit.Accessory = new Vector3(accessory.Read(lx), y, accZ);
            if (pistol)
            {
                // Both pods sit on the same under-frame shoe, not on two invisible side rails.
                fit.Right = new Vector3(x + 0.002f, bottom - 0.006f, tacZ);
                fit.Left = new Vector3(x - 0.002f, bottom - 0.006f, tacZ);
            }
            float jointZ = assembly?.JointZ ?? Mathf.Min(-0.047f, lo + length * 0.235f);
            fit.Joint = new Vector3(x, assembly?.JointY ?? (y - 0.005f), jointZ);
            fit.StockLength = Mathf.Clamp((jointZ - lo) / 0.171f, 0.76f, 1.28f);
            fit.StockRadius = Mathf.Clamp(0.78f + 0.24f * length, 0.88f, 1.10f);
            fit.GuardLength = Mathf.Clamp(Mathf.Min(length * 1.12f, (hi - gripZ - 0.026f) / 0.106f), 0.58f, 1.28f);
            if (id == "vector" || id == "aks74u" || id == "mp7") fit.GuardLength = 0.58f;
            fit.GuardRadius = Mathf.Clamp(Mathf.Max((rx - lx) / 0.048f, (y - bottom) / 0.032f), 0.90f, 1.45f); // wide fore-ends used to poke through the sleeve
            fit.Guard = new Vector3(x, y, gripZ);
            return fit;
        }
    }
}
