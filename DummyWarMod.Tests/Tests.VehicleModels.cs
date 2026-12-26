using System;
using System.Collections.Generic;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        // Triangle soup of an axis-aligned box (12 triangles, 36 corners, flat normals).
        private static void SoupBox(List<float> p, List<float> n, List<float> uv, float cx, float cy, float cz, float hx, float hy, float hz)
        {
            float[][] faces =
            {
                new float[] { 1, 0, 0 }, new float[] { -1, 0, 0 }, new float[] { 0, 1, 0 },
                new float[] { 0, -1, 0 }, new float[] { 0, 0, 1 }, new float[] { 0, 0, -1 }
            };
            foreach (var f in faces)
            {
                // two tangents
                float[] u = f[0] != 0 ? new float[] { 0, 1, 0 } : new float[] { 1, 0, 0 };
                float[] v = { f[1] * u[2] - f[2] * u[1], f[2] * u[0] - f[0] * u[2], f[0] * u[1] - f[1] * u[0] };
                float[][] q = new float[4][];
                int k = 0;
                foreach (var s in new[] { new[] { -1f, -1f }, new[] { 1f, -1f }, new[] { 1f, 1f }, new[] { -1f, 1f } })
                {
                    q[k++] = new[]
                    {
                        cx + (f[0] + u[0] * s[0] + v[0] * s[1]) * hx,
                        cy + (f[1] + u[1] * s[0] + v[1] * s[1]) * hy,
                        cz + (f[2] + u[2] * s[0] + v[2] * s[1]) * hz
                    };
                }
                foreach (int i in new[] { 0, 1, 2, 0, 2, 3 })
                {
                    p.AddRange(q[i]); n.AddRange(f); uv.Add(i == 1 || i == 2 ? 1f : 0f); uv.Add(i >= 2 ? 1f : 0f);
                }
            }
        }

        // Wheel as a closed cylinder about X (segments around), as triangle soup with smooth rim normals.
        private static void SoupWheel(List<float> p, List<float> n, List<float> uv, float cx, float cy, float cz, float r, float hw, int seg)
        {
            for (int i = 0; i < seg; i++)
            {
                double a0 = 2 * Math.PI * i / seg, a1 = 2 * Math.PI * (i + 1) / seg;
                float y0 = (float)Math.Sin(a0), z0 = (float)Math.Cos(a0), y1 = (float)Math.Sin(a1), z1 = (float)Math.Cos(a1);
                void V(float x, float yy, float zz, float nx, float ny, float nz)
                {
                    p.Add(cx + x); p.Add(cy + yy * r); p.Add(cz + zz * r); n.Add(nx); n.Add(ny); n.Add(nz); uv.Add(0f); uv.Add(0f);
                }
                // rim quad
                V(-hw, y0, z0, 0, y0, z0); V(hw, y0, z0, 0, y0, z0); V(hw, y1, z1, 0, y1, z1);
                V(-hw, y0, z0, 0, y0, z0); V(hw, y1, z1, 0, y1, z1); V(-hw, y1, z1, 0, y1, z1);
                // side caps
                V(hw, 0, 0, 1, 0, 0); V(hw, y1, z1, 1, 0, 0); V(hw, y0, z0, 1, 0, 0);
                V(-hw, 0, 0, -1, 0, 0); V(-hw, y0, z0, -1, 0, 0); V(-hw, y1, z1, -1, 0, 0);
            }
        }

        private static IndexedMesh WeldLists(List<float> p, List<float> n, List<float> uv) =>
            VehicleMeshOptimizer.Weld(p.ToArray(), n.ToArray(), uv.ToArray(), p.Count / 3);

        private static void TestVehicleMeshWeld()
        {
            var p = new List<float>(); var n = new List<float>(); var uv = new List<float>();
            SoupBox(p, n, uv, 0f, 1f, 0f, 1f, 0.5f, 2f);
            var m = WeldLists(p, n, uv);
            Assert(m.TriangleCount == 12, "Weld keeps every box triangle: " + m.TriangleCount);
            Assert(m.VertexCount == 24, "Flat-shaded box welds to 4 corners per face: " + m.VertexCount);
            // degenerate triangle is dropped
            p.AddRange(new float[] { 0, 0, 0, 0, 0, 0, 1, 0, 0 }); n.AddRange(new float[] { 0, 1, 0, 0, 1, 0, 0, 1, 0 }); uv.AddRange(new float[6]);
            Assert(WeldLists(p, n, uv).TriangleCount == 12, "Zero-area triangle must be removed by weld");
            foreach (int i in m.Indices) Assert(i >= 0 && i < m.VertexCount, "Weld index out of range");
        }

        private static void TestVehicleMeshLod()
        {
            var p = new List<float>(); var n = new List<float>(); var uv = new List<float>();
            SoupBox(p, n, uv, 0f, 1f, 0f, 1.7f, 0.6f, 3.4f);
            for (int i = 0; i < 6; i++) SoupWheel(p, n, uv, -1.5f, 0.42f, -2.5f + i, 0.4f, 0.2f, 48);
            for (int i = 0; i < 6; i++) SoupWheel(p, n, uv, 1.5f, 0.42f, -2.5f + i, 0.4f, 0.2f, 48);
            var m = WeldLists(p, n, uv);
            var lod1 = VehicleMeshOptimizer.SimplifyToRatio(m, 0.45f);
            var lod2 = VehicleMeshOptimizer.SimplifyToRatio(m, 0.15f);
            Assert(lod1.TriangleCount <= m.TriangleCount * 0.45f && lod1.TriangleCount > m.TriangleCount * 0.15f, $"LOD1 ratio {lod1.TriangleCount}/{m.TriangleCount}");
            Assert(lod2.TriangleCount <= m.TriangleCount * 0.15f && lod2.TriangleCount >= 12, $"LOD2 ratio {lod2.TriangleCount}/{m.TriangleCount}");
            m.GetBounds(out float ax, out float ay, out float az, out float bx, out float by, out float bz);
            lod2.GetBounds(out float cx, out float cy, out float cz, out float dx, out float dy, out float dz);
            float size = bz - az;
            Assert(Math.Abs(ax - cx) < size * 0.03f && Math.Abs(bz - dz) < size * 0.03f && Math.Abs(by - dy) < size * 0.03f, "LOD must keep the silhouette bounds");
            foreach (int i in lod2.Indices) Assert(i >= 0 && i < lod2.VertexCount, "LOD index out of range");
            for (int v = 0; v < lod2.VertexCount; v++)
            {
                float x = lod2.Normals[v * 3], y = lod2.Normals[v * 3 + 1], z = lod2.Normals[v * 3 + 2];
                Assert(Math.Abs(x * x + y * y + z * z - 1f) < 1e-3f, "LOD normals must stay unit length");
            }
            // a thin barrel must never vanish from a LOD
            var bp = new List<float>(); var bn = new List<float>(); var buv = new List<float>();
            SoupWheel(bp, bn, buv, 0f, 0f, 0f, 0.06f, 2.2f, 40);
            var barrel = WeldLists(bp, bn, buv);
            var far = VehicleMeshOptimizer.SimplifyToRatio(barrel, 0.12f);
            far.GetBounds(out float fx0, out float fy0, out float fz0, out float fx1, out float fy1, out float fz1);
            Assert(far.TriangleCount > 0 && fx1 - fx0 > 4.2f, "Barrel LOD keeps its length: " + far.TriangleCount);
        }

        private static void TestVehicleWheelDetection()
        {
            var p = new List<float>(); var n = new List<float>(); var uv = new List<float>();
            SoupBox(p, n, uv, 0f, 1.3f, 0f, 1.6f, 0.6f, 3.2f);          // hull
            SoupBox(p, n, uv, 0f, 2.2f, -0.5f, 0.3f, 0.3f, 0.3f);         // box above hull: never a wheel
            float[] zs = { 2.3f, 0.8f, -0.8f, -2.3f };
            foreach (float z in zs)
            {
                SoupWheel(p, n, uv, -1.48f, 0.52f, z, 0.52f, 0.16f, 32);
                SoupWheel(p, n, uv, 1.48f, 0.52f, z, 0.52f, 0.16f, 32);
                SoupWheel(p, n, uv, 1.48f, 0.52f, z, 0.2f, 0.18f, 16);   // hub inside the tyre
            }
            var m = WeldLists(p, n, uv);
            var wheels = VehicleMeshOptimizer.FindWheels(m, 0.2f, 0.8f, 1.0f);
            Assert(wheels.Count == 8, "Eight wheels expected, got " + wheels.Count);
            int wheelTris = 0;
            foreach (var w in wheels)
            {
                Assert(Math.Abs(w.Radius - 0.52f) < 0.03f && Math.Abs(w.CenterY - 0.52f) < 0.03f, "Wheel centre/radius off");
                Assert(Math.Abs(Math.Abs(w.CenterX) - 1.48f) < 0.05f, "Wheel side off: " + w.CenterX);
                wheelTris += w.Triangles.Count;
            }
            Assert(wheelTris == 8 * 32 * 4 + 4 * 16 * 4, "Tyres and hubs belong to wheels: " + wheelTris);
            var hull = VehicleMeshOptimizer.Without(m, CollectWheelTris(wheels));
            Assert(hull.TriangleCount == 24, "Only hull and roof box stay in the hull: " + hull.TriangleCount);
            var w0 = wheels[0];
            var local = VehicleMeshOptimizer.Subset(m, w0.Triangles, w0.CenterX, w0.CenterY, w0.CenterZ);
            local.GetBounds(out float x0, out float y0, out float z0, out float x1, out float y1, out float z1);
            Assert(Math.Abs(y0 + y1) < 0.02f && Math.Abs(z0 + z1) < 0.02f, "Wheel mesh pivot must be the axle centre");
            Assert(VehicleMeshOptimizer.SameShape(local, VehicleMeshOptimizer.Subset(m, wheels[1].Triangles, wheels[1].CenterX, wheels[1].CenterY, wheels[1].CenterZ)),
                "Identical road wheels share one mesh");
            Assert(!VehicleMeshOptimizer.SameShape(local, hull), "Different shapes are not shared");
            var parts = VehicleMeshOptimizer.SplitByVertexLimit(m, 200);
            int pt = 0; foreach (var part in parts) { Assert(part.VertexCount <= 200, "Split respects the vertex limit"); pt += part.TriangleCount; }
            Assert(parts.Count > 1 && pt == m.TriangleCount, "Split keeps every triangle");
            // sorted: left side (x<0) first, front to back
            Assert(wheels[0].CenterX < 0f && wheels[0].CenterZ > wheels[1].CenterZ, "Wheels sorted left-first, front-to-back");
        }

        private static void TestVehicleProceduralParts()
        {
            var kord = VehicleProceduralParts.KordGun(1.45f);
            var mount = VehicleProceduralParts.TigrRoofMount();
            foreach (var m in new[] { kord, mount })
            {
                Assert(m.TriangleCount > 200 && m.VertexCount < 65000, "Procedural part has real detail: " + m.TriangleCount);
                foreach (int i in m.Indices) Assert(i >= 0 && i < m.VertexCount, "Procedural index out of range");
                for (int v = 0; v < m.VertexCount; v++)
                {
                    float x = m.Normals[v * 3], y = m.Normals[v * 3 + 1], z = m.Normals[v * 3 + 2];
                    Assert(Math.Abs(x * x + y * y + z * z - 1f) < 1e-3f, "Procedural normals unit length");
                }
            }
            // Unity front faces: cross(b - a, c - a) points along the outward normal (see Unity's quad example)
            foreach (var m in new[] { kord, mount })
                for (int t = 0; t < m.TriangleCount; t++)
                {
                    int ia = m.Indices[t * 3] * 3, ib = m.Indices[t * 3 + 1] * 3, ic = m.Indices[t * 3 + 2] * 3;
                    float ux = m.Positions[ib] - m.Positions[ia], uy = m.Positions[ib + 1] - m.Positions[ia + 1], uz = m.Positions[ib + 2] - m.Positions[ia + 2];
                    float vx = m.Positions[ic] - m.Positions[ia], vy = m.Positions[ic + 1] - m.Positions[ia + 1], vz = m.Positions[ic + 2] - m.Positions[ia + 2];
                    float cx = uy * vz - uz * vy, cy = uz * vx - ux * vz, cz = ux * vy - uy * vx;
                    float dot = cx * m.Normals[ia] + cy * m.Normals[ia + 1] + cz * m.Normals[ia + 2];
                    Assert(dot > 0f, "Procedural triangle faces inward: " + t);
                }
            kord.GetBounds(out float x0, out float y0, out float z0, out float x1, out float y1, out float z1);
            Assert(Math.Abs(z1 - 1.45f) < 0.01f && z0 < -0.3f, "Kord reaches the muzzle point and has a receiver behind the trunnion");
            // every box face points outward: normal agrees with the face centre offset from the part centre
            mount.GetBounds(out float a0, out float b0, out float c0, out float a1, out float b1, out float c1);
            Assert(a1 - a0 > 0.7f && b1 > 0.4f, "Roof mount covers the ring and the shield");

            // Ural-4320 + ZU-23-2 procedural meshes
            var uralBody = VehicleProceduralParts.UralBodyArmor();
            var uralChassis = VehicleProceduralParts.UralChassisMetal();
            var uralGlass = VehicleProceduralParts.UralGlass();
            var uralWheel = VehicleProceduralParts.UralWheel();
            var zuMount = VehicleProceduralParts.Zu23Mount();
            var zuBarrels = VehicleProceduralParts.Zu23Barrels(1.9f);
            foreach (var m in new[] { uralBody, uralChassis, uralGlass, uralWheel, zuMount, zuBarrels })
            {
                Assert(m.TriangleCount >= 24 && m.VertexCount < 65000, "Ural/ZU-23 mesh triangle budget: " + m.TriangleCount);
                foreach (int i in m.Indices) Assert(i >= 0 && i < m.VertexCount, "Ural/ZU-23 index out of range");
                for (int v = 0; v < m.VertexCount; v++)
                {
                    float x = m.Normals[v * 3], y = m.Normals[v * 3 + 1], z = m.Normals[v * 3 + 2];
                    Assert(Math.Abs(x * x + y * y + z * z - 1f) < 1e-3f, "Ural/ZU-23 normals unit length");
                }
                for (int t = 0; t < m.TriangleCount; t++)
                {
                    int ia = m.Indices[t * 3] * 3, ib = m.Indices[t * 3 + 1] * 3, ic = m.Indices[t * 3 + 2] * 3;
                    float ux = m.Positions[ib] - m.Positions[ia], uy = m.Positions[ib + 1] - m.Positions[ia + 1], uz = m.Positions[ib + 2] - m.Positions[ia + 2];
                    float vx = m.Positions[ic] - m.Positions[ia], vy = m.Positions[ic + 1] - m.Positions[ia + 1], vz = m.Positions[ic + 2] - m.Positions[ia + 2];
                    float cx = uy * vz - uz * vy, cy = uz * vx - ux * vz, cz = ux * vy - uy * vx;
                    float dot = cx * m.Normals[ia] + cy * m.Normals[ia + 1] + cz * m.Normals[ia + 2];
                    Assert(dot > 0f, "Ural/ZU-23 triangle faces inward: " + t);
                }
            }
            uralWheel.GetBounds(out float wx0, out float wy0, out float wz0, out float wx1, out float wy1, out float wz1);
            Assert(Math.Abs(wy0 + wy1) < 0.02f && Math.Abs(wz0 + wz1) < 0.02f && wy1 > 0.50f && wy1 < 0.58f, "Ural wheel pivoted on axle with ~0.54m radius");
            zuBarrels.GetBounds(out float zx0, out float zy0, out float zz0, out float zx1, out float zy1, out float zz1);
            Assert(Math.Abs(zz1 - 1.9f) < 0.02f, "ZU-23 barrels reach muzzle length");
        }

        private static void TestVehicleSteerAndSeams()
        {
            // ExtractSteerDegrees: invariant to wheel spin, clamps to +-55, NaN-safe
            Assert(Math.Abs(VehicleRunningGearModel.ExtractSteerDegrees(1f, 0f)) < 1e-3f, "Straight wheel is 0 deg");
            float c30 = (float)Math.Cos(30.0 * Math.PI / 180.0), s30 = (float)Math.Sin(30.0 * Math.PI / 180.0);
            Assert(Math.Abs(VehicleRunningGearModel.ExtractSteerDegrees(c30, -s30) - 30f) < 0.1f, "Right steer +30 deg");
            Assert(Math.Abs(VehicleRunningGearModel.ExtractSteerDegrees(c30, s30) + 30f) < 0.1f, "Left steer -30 deg");
            Assert(Math.Abs(VehicleRunningGearModel.ExtractSteerDegrees(0f, -1f) - 55f) < 0.01f, "Clamps to +55 deg");
            Assert(VehicleRunningGearModel.ExtractSteerDegrees(float.NaN, 0f) == 0f, "NaN safe");
            Assert(VehicleRunningGearModel.ExtractSteerDegrees(0f, 0f) == 0f, "Zero vector safe");

            // ComputeImpactHullKick: light hits ignored, heavy hits inversely scaled by mass
            VehicleRunningGearModel.ComputeImpactHullKick(0f, 1f, 5f, 10f, out float lp, out float lr);
            Assert(lp == 0f && lr == 0f, "Light bullet produces no hull kick");
            VehicleRunningGearModel.ComputeImpactHullKick(0f, 1f, 200f, 45f, out float tp, out float tr);
            VehicleRunningGearModel.ComputeImpactHullKick(0f, 1f, 200f, 7f, out float cp, out float cr);
            Assert(tp > 0f && cp > tp && Math.Abs(cp) <= 2.4f, $"Heavy kick scales with mass: tank={tp}, car={cp}");

            // Wheel detection fallback across 5 mm seams (simulating BTR-82A tyre segments)
            var p = new List<float>(); var n = new List<float>(); var uv = new List<float>();
            SoupBox(p, n, uv, 0f, 1.3f, 0f, 1.2f, 0.5f, 3.0f);
            float[] zs = { 2.5f, 1.0f, -0.7f, -2.1f };
            foreach (float z in zs)
                for (int side = -1; side <= 1; side += 2)
                {
                    float cx = side * 1.2f, cy = 0.55f, r = 0.55f, hw = 0.16f;
                    const int seg = 24;
                    for (int i = 0; i < seg; i++)
                    {
                        double a0 = 2 * Math.PI * i / seg + 0.004, a1 = 2 * Math.PI * (i + 1) / seg - 0.004;
                        float y0 = (float)Math.Sin(a0), z0 = (float)Math.Cos(a0), y1 = (float)Math.Sin(a1), z1 = (float)Math.Cos(a1);
                        void V(float x, float yy, float zz, float nx, float ny, float nz)
                        { p.Add(cx + x); p.Add(cy + yy * r); p.Add(z + zz * r); n.Add(nx); n.Add(ny); n.Add(nz); uv.Add(0f); uv.Add(0f); }
                        V(-hw, y0, z0, 0, y0, z0); V(hw, y0, z0, 0, y0, z0); V(hw, y1, z1, 0, y1, z1);
                        V(-hw, y0, z0, 0, y0, z0); V(hw, y1, z1, 0, y1, z1); V(-hw, y1, z1, 0, y1, z1);
                    }
                }
            var mesh = WeldLists(p, n, uv);
            var wheels = VehicleMeshOptimizer.FindWheels(mesh, 0.18f, 0.75f, 1.25f);
            Assert(wheels.Count == 8, "Seamed 8x8 wheels found via neighbor fallback: " + wheels.Count);
        }

        private static HashSet<int> CollectWheelTris(List<WheelCluster> wheels)
        {
            var set = new HashSet<int>();
            foreach (var w in wheels) foreach (int t in w.Triangles) set.Add(t);
            return set;
        }

        private static void TestVehicleRunningGear()
        {
            float deg = VehicleRunningGearModel.SpinDegrees((float)(2 * Math.PI * 0.4), 0.4f);
            Assert(Math.Abs(deg - 360f) < 0.05f, "One circumference turns the wheel once: " + deg);
            Assert(VehicleRunningGearModel.SpinDegrees(-1f, 0.5f) < 0f, "Reverse spins backwards");
            Assert(Math.Abs(VehicleRunningGearModel.WrapDegrees(-30f) - 330f) < 1e-3f && VehicleRunningGearModel.WrapDegrees(725f) < 6f, "Angle wrap");
            float[] sz = { 2.3f, 0.8f, -0.8f, -2.3f };
            float[] so = { 0.10f, 0.0f, -0.05f, 0.2f };
            Assert(Math.Abs(VehicleRunningGearModel.StationOffset(1.55f, sz, so, 4, 0.3f) - 0.05f) < 1e-4f, "Road wheel between stations interpolates");
            Assert(Math.Abs(VehicleRunningGearModel.StationOffset(3.0f, sz, so, 4, 0.3f) - 0.10f) < 1e-4f, "Beyond the front station clamps");
            Assert(Math.Abs(VehicleRunningGearModel.StationOffset(-3.0f, sz, so, 4, 0.15f) - 0.15f) < 1e-4f, "Travel limit respected");
            float s = 0f;
            for (int i = 0; i < 60; i++) s = VehicleRunningGearModel.Smooth(s, 1f, 1f / 60f);
            Assert(s > 0.99f && s <= 1f, "Suspension smoothing settles without overshoot: " + s);
            float a = 0f, b = 0f;
            for (int i = 0; i < 30; i++) a = VehicleRunningGearModel.Smooth(a, 1f, 1f / 30f);
            for (int i = 0; i < 120; i++) b = VehicleRunningGearModel.Smooth(b, 1f, 1f / 120f);
            Assert(Math.Abs(a - b) < 1e-3f, "Smoothing is frame-rate independent");
            float t = VehicleRunningGearModel.TrackScroll(0.9f, 0.5f, 0.4f);
            Assert(Math.Abs(t - 0.1f) < 1e-4f, "Track scroll wraps: " + t);
            Assert(VehicleRunningGearModel.TrackScroll(0.1f, -0.5f, 0.4f) >= 0f, "Reverse scroll stays in range");
        }

        private static void TestVehicleDamageLook()
        {
            Assert(VehicleRunningGearModel.DamageStage(1f) == 0 && VehicleRunningGearModel.DamageStage(0.6f) == 1
                && VehicleRunningGearModel.DamageStage(0.3f) == 2 && VehicleRunningGearModel.DamageStage(0.05f) == 3, "Damage stages");
            Assert(VehicleRunningGearModel.NextDamageStage(1, 0.77f) == 1, "Stage must not flicker back on small repair");
            Assert(VehicleRunningGearModel.NextDamageStage(1, 0.95f) == 0, "Full repair clears soot");
            Assert(VehicleRunningGearModel.NextDamageStage(0, 0.3f) == 2, "Big hit jumps stages");
            for (int st = 1; st < 4; st++)
                Assert(VehicleRunningGearModel.DamageTint(st) < VehicleRunningGearModel.DamageTint(st - 1)
                    && VehicleRunningGearModel.DamageGloss(st) < VehicleRunningGearModel.DamageGloss(st - 1), "Each stage looks worse");
            float[] cover = new float[4];
            for (int st = 0; st < 4; st++)
            {
                int dark = 0;
                for (int y = 0; y < 64; y++) for (int x = 0; x < 64; x++)
                {
                    float v = VehicleRunningGearModel.SootValue(st, x, y, 64);
                    Assert(v > 0f && v <= 0.5f, "Soot only darkens");
                    if (v < 0.45f) dark++;
                }
                cover[st] = dark / 4096f;
                Assert(Math.Abs(VehicleRunningGearModel.SootValue(st, 0, 5, 64) - VehicleRunningGearModel.SootValue(st, 64, 5, 64)) < 1e-4f, "Soot tile wraps");
            }
            Assert(cover[0] == 0f && cover[1] > 0.1f && cover[2] > cover[1] && cover[3] > cover[2] && cover[3] < 0.95f, $"Soot coverage grows: {cover[1]} {cover[2]} {cover[3]}");
            var heavy = VehicleRunningGearModel.LodTransitions(90000);
            var light = VehicleRunningGearModel.LodTransitions(3000);
            Assert(heavy[0] > light[0] && heavy[0] > heavy[1] && heavy[1] > heavy[2] && heavy[2] > 0f, "LOD bands ordered");
            float d = VehicleRunningGearModel.DistanceForScreenHeight(7f, heavy[2], 60f);
            Assert(d > 300f, "A tank is never culled inside normal combat range: " + d);
            // LOD selection: near = 0, far = 2, scope zoom restores detail, hysteresis holds the level
            Assert(VehicleRunningGearModel.LodLevel(10f, 7f, 60f, 1f, 90000, 0) == 0, "Close tank is LOD0");
            Assert(VehicleRunningGearModel.LodLevel(200f, 7f, 60f, 1f, 90000, 0) == 2, "Far tank is LOD2");
            Assert(VehicleRunningGearModel.LodLevel(200f, 7f, 6f, 1f, 90000, 2) == 0, "Scoped view gets full detail");
            int lv = 0; float switchAt = 0f;
            for (float dist = 10f; dist < 120f; dist += 0.5f) { int nl = VehicleRunningGearModel.LodLevel(dist, 7f, 60f, 1f, 90000, lv); if (nl != lv && switchAt == 0f) switchAt = dist; lv = nl; }
            Assert(switchAt > 0f, "LOD must switch while driving away");
            Assert(VehicleRunningGearModel.LodLevel(switchAt - 0.5f, 7f, 60f, 1f, 90000, 1) == 1, "Hysteresis keeps LOD1 just inside the boundary");
        }
    }
}
