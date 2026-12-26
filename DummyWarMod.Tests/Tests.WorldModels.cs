using System;
using System.Collections.Generic;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void CheckProceduralMesh(string name, ProceduralMeshData m, int maxTris, float minExtent = 0.01f, float maxExtent = 30f)
        {
            Assert(m != null && m.TriangleCount > 0 && m.VertexCount > 0, $"{name}: empty mesh");
            Assert(m.TriangleCount <= maxTris, $"{name}: triangle budget exceeded ({m.TriangleCount} > {maxTris})");
            Assert(m.VertexCount <= 65000, $"{name}: exceeds 16-bit vertex limit ({m.VertexCount})");
            Assert(m.Indices.Length % 3 == 0, $"{name}: index count not multiple of 3");
            for (int i = 0; i < m.Positions.Length; i++)
                Assert(!float.IsNaN(m.Positions[i]) && !float.IsInfinity(m.Positions[i]), $"{name}: non-finite position");
            for (int i = 0; i < m.Uvs.Length; i++)
                Assert(!float.IsNaN(m.Uvs[i]) && !float.IsInfinity(m.Uvs[i]), $"{name}: non-finite uv");
            for (int v = 0; v < m.VertexCount; v++)
            {
                float x = m.Normals[v * 3], y = m.Normals[v * 3 + 1], z = m.Normals[v * 3 + 2];
                float lenSq = x * x + y * y + z * z;
                Assert(!float.IsNaN(lenSq) && Math.Abs(lenSq - 1f) < 0.01f, $"{name}: non-unit normal at v={v} lenSq={lenSq}");
            }
            for (int t = 0; t < m.TriangleCount; t++)
            {
                int i0 = m.Indices[t * 3], i1 = m.Indices[t * 3 + 1], i2 = m.Indices[t * 3 + 2];
                Assert(i0 >= 0 && i0 < m.VertexCount && i1 >= 0 && i1 < m.VertexCount && i2 >= 0 && i2 < m.VertexCount,
                    $"{name}: index out of range at tri={t}");
                int ia = i0 * 3, ib = i1 * 3, ic = i2 * 3;
                float ux = m.Positions[ib] - m.Positions[ia], uy = m.Positions[ib + 1] - m.Positions[ia + 1], uz = m.Positions[ib + 2] - m.Positions[ia + 2];
                float vx = m.Positions[ic] - m.Positions[ia], vy = m.Positions[ic + 1] - m.Positions[ia + 1], vz = m.Positions[ic + 2] - m.Positions[ia + 2];
                float cx = uy * vz - uz * vy, cy = uz * vx - ux * vz, cz = ux * vy - uy * vx;
                float areaSq = cx * cx + cy * cy + cz * cz;
                if (areaSq > 1e-12f)
                {
                    float dot = cx * m.Normals[ia] + cy * m.Normals[ia + 1] + cz * m.Normals[ia + 2];
                    Assert(dot >= -1e-6f, $"{name}: inward triangle winding at tri={t} dot={dot}");
                }
            }
            m.GetBounds(out float x0, out float y0, out float z0, out float x1, out float y1, out float z1);
            float maxDim = Math.Max(x1 - x0, Math.Max(y1 - y0, z1 - z0));
            Assert(maxDim >= minExtent && maxDim <= maxExtent, $"{name}: unrealistic bounds extent={maxDim}");
        }

        private static void TestWorldModelsOperatorGear()
        {
            CheckProceduralMesh("FastHelmetShell", WorldModelBuilder.FastHelmetShell(), 800, 0.15f, 0.40f);
            CheckProceduralMesh("FastHelmetHardware", WorldModelBuilder.FastHelmetHardware(), 800, 0.15f, 0.40f);
            CheckProceduralMesh("OpsVisor", WorldModelBuilder.OpsVisor(), 300, 0.10f, 0.40f);
            CheckProceduralMesh("AltynDome", WorldModelBuilder.AltynDome(), 800, 0.18f, 0.45f);
            CheckProceduralMesh("AltynShield", WorldModelBuilder.AltynShield(), 600, 0.12f, 0.40f);
            CheckProceduralMesh("AltynSlit", WorldModelBuilder.AltynSlit(), 200, 0.08f, 0.30f);
            CheckProceduralMesh("TacticalCap", WorldModelBuilder.TacticalCap(), 600, 0.15f, 0.40f);
            for (int st = 0; st < 3; st++)
            {
                CheckProceduralMesh("EyewearFrame" + st, WorldModelBuilder.EyewearFrame(st), 400, 0.08f, 0.30f);
                CheckProceduralMesh("EyewearLens" + st, WorldModelBuilder.EyewearLens(st), 200, 0.08f, 0.30f);
                CheckProceduralMesh("FaceGear" + st, WorldModelBuilder.FaceGear(st), 400, 0.08f, 0.30f);
            }
            CheckProceduralMesh("EarproNoBand", WorldModelBuilder.EarproHeadset(false), 600, 0.15f, 0.40f);
            CheckProceduralMesh("EarproBand", WorldModelBuilder.EarproHeadset(true), 900, 0.15f, 0.40f);
            for (int v = 0; v < 4; v++)
            {
                CheckProceduralMesh("VestBody" + v, WorldModelBuilder.VestBody(v, 0.14f), 1200, 0.25f, 0.70f);
                CheckProceduralMesh("VestStraps" + v, WorldModelBuilder.VestShoulderStraps(v, 0.14f), 400, 0.20f, 0.60f);
                CheckProceduralMesh("VestPouches" + v, WorldModelBuilder.VestPouches(v, 0.14f), 600, 0.10f, 0.50f);
            }
            CheckProceduralMesh("ChestRadio", WorldModelBuilder.ChestRadio(0.14f), 400, 0.15f, 0.50f);
            CheckProceduralMesh("BackpackShell0", WorldModelBuilder.BackpackShell(1, 0.14f), 500, 0.25f, 0.60f);
            CheckProceduralMesh("BackpackShellEW", WorldModelBuilder.BackpackShell(3, 0.14f), 600, 0.30f, 0.80f);
            CheckProceduralMesh("BackpackPocket", WorldModelBuilder.BackpackPocket(0.14f), 400, 0.15f, 0.50f);
            CheckProceduralMesh("WarBelt0", WorldModelBuilder.WarBelt(0), 400, 0.25f, 0.60f);
            CheckProceduralMesh("WarBelt1", WorldModelBuilder.WarBelt(1), 400, 0.25f, 0.60f);
            CheckProceduralMesh("BeltHolster", WorldModelBuilder.BeltHolster(), 300, 0.08f, 0.30f);
            CheckProceduralMesh("BeltGrenBody4", WorldModelBuilder.BeltGrenadeBodies(4), 1000, 0.15f, 0.50f);
            CheckProceduralMesh("BeltGrenFuze4", WorldModelBuilder.BeltGrenadeFuzes(4), 600, 0.15f, 0.50f);
        }

        private static void TestWorldModelsPropsAndVehicles()
        {
            CheckProceduralMesh("MapTruckBody", WorldModelBuilder.MapTruckBody(), 1200, 4.5f, 7.0f);
            CheckProceduralMesh("MapTruckDarkMetal", WorldModelBuilder.MapTruckDarkMetal(), 2000, 4.5f, 7.0f);
            CheckProceduralMesh("MapTruckGlass", WorldModelBuilder.MapTruckGlass(), 200, 1.5f, 3.0f);
            CheckProceduralMesh("MapTruckCanopy", WorldModelBuilder.MapTruckCanopy(), 600, 2.5f, 4.5f);
            CheckProceduralMesh("MapPickupBody", WorldModelBuilder.MapPickupBody(), 800, 3.5f, 5.5f);
            CheckProceduralMesh("MapPickupDarkMetal", WorldModelBuilder.MapPickupDarkMetal(), 1400, 3.5f, 5.5f);
            CheckProceduralMesh("MapPickupGlass", WorldModelBuilder.MapPickupGlass(), 200, 1.2f, 2.5f);
            CheckProceduralMesh("UnitContainerBody", WorldModelBuilder.UnitContainerBody(), 600, 0.9f, 1.2f);
            CheckProceduralMesh("UnitContainerTrim", WorldModelBuilder.UnitContainerTrim(), 400, 0.9f, 1.2f);
            CheckProceduralMesh("MapTreeTrunk", WorldModelBuilder.MapTreeTrunk(), 400, 2.0f, 4.5f);
            CheckProceduralMesh("MapTreeCanopy", WorldModelBuilder.MapTreeCanopy(), 800, 2.0f, 5.0f);
            CheckProceduralMesh("MapBushPrimary", WorldModelBuilder.MapBushPrimary(), 400, 1.0f, 3.0f);
            CheckProceduralMesh("MapBushAccent", WorldModelBuilder.MapBushAccent(), 200, 0.5f, 2.0f);
            CheckProceduralMesh("UnitJerseyBarrier", WorldModelBuilder.UnitJerseyBarrier(), 200, 0.9f, 1.2f);
            CheckProceduralMesh("UnitSandbagWall", WorldModelBuilder.UnitSandbagWall(), 800, 0.9f, 1.5f);
            CheckProceduralMesh("MapStreetLampPole", WorldModelBuilder.MapStreetLampPole(), 600, 4.0f, 6.5f);
            CheckProceduralMesh("MapStreetLampGlow", WorldModelBuilder.MapStreetLampGlow(), 100, 0.1f, 2.0f);
            CheckProceduralMesh("LooseCrate", WorldModelBuilder.LooseCrate(), 400, 0.8f, 1.2f);
            CheckProceduralMesh("LooseCanister", WorldModelBuilder.LooseCanister(), 400, 0.8f, 1.2f);
            CheckProceduralMesh("LooseBarrel", WorldModelBuilder.LooseBarrel(), 800, 1.8f, 2.3f);
        }

        private static void TestWorldModelsAirMinesAndEquip()
        {
            CheckProceduralMesh("Mi24Hull", WorldModelBuilder.Mi24Hull(), 1400, 8.0f, 18.0f);
            CheckProceduralMesh("Mi24Canopy", WorldModelBuilder.Mi24Canopy(), 600, 1.5f, 5.0f);
            CheckProceduralMesh("Mi24DarkParts", WorldModelBuilder.Mi24DarkParts(), 1000, 8.0f, 16.0f);
            CheckProceduralMesh("Mi24Pods", WorldModelBuilder.Mi24Pods(), 800, 4.0f, 8.0f);
            CheckProceduralMesh("Mi24MainRotor", WorldModelBuilder.Mi24MainRotor(), 400, 9.0f, 14.0f);
            CheckProceduralMesh("Mi24TailRotor", WorldModelBuilder.Mi24TailRotor(), 300, 1.5f, 3.0f);
            CheckProceduralMesh("MissileBody", WorldModelBuilder.MissileBody(), 400, 1.0f, 3.0f);
            CheckProceduralMesh("MissileFins", WorldModelBuilder.MissileFins(), 400, 1.0f, 3.0f);
            CheckProceduralMesh("AirdropCrate", WorldModelBuilder.AirdropCrate(), 400, 0.9f, 1.8f);
            CheckProceduralMesh("ParachuteCanopy", WorldModelBuilder.ParachuteCanopy(), 1200, 3.0f, 6.0f);
            CheckProceduralMesh("VantShieldBody", WorldModelBuilder.VantShieldBody(), 600, 0.6f, 1.2f);
            CheckProceduralMesh("MineTm62Body", WorldModelBuilder.MineTm62Body(), 400, 0.25f, 0.60f);
            CheckProceduralMesh("MineTm62Fuze", WorldModelBuilder.MineTm62Fuze(), 300, 0.08f, 0.25f);
            CheckProceduralMesh("MineMon50Body", WorldModelBuilder.MineMon50Body(), 400, 0.15f, 0.45f);
            CheckProceduralMesh("MineMon50Legs", WorldModelBuilder.MineMon50Legs(), 400, 0.15f, 0.45f);
            CheckProceduralMesh("MinePmn2Body", WorldModelBuilder.MinePmn2Body(), 300, 0.10f, 0.30f);
            CheckProceduralMesh("MinePmn2Cap", WorldModelBuilder.MinePmn2Cap(), 200, 0.08f, 0.25f);
            CheckProceduralMesh("EquipBarbedWire", WorldModelBuilder.EquipBarbedWire(), 1800, 1.5f, 3.0f);
            CheckProceduralMesh("EquipAmmoCrate", WorldModelBuilder.EquipAmmoCrate(), 400, 0.6f, 1.2f);
            CheckProceduralMesh("EquipMedkitCase", WorldModelBuilder.EquipMedkitCase(), 400, 0.5f, 1.1f);
            CheckProceduralMesh("EquipFloodlightStand", WorldModelBuilder.EquipFloodlightStand(), 600, 1.8f, 2.8f);
            CheckProceduralMesh("EquipEwJammerBody", WorldModelBuilder.EquipEwJammerBody(), 500, 0.5f, 1.2f);
            CheckProceduralMesh("EquipEwAntennas", WorldModelBuilder.EquipEwAntennas(), 400, 1.0f, 2.2f);
            CheckProceduralMesh("EquipTripodStand", WorldModelBuilder.EquipTripodStand(), 400, 0.9f, 1.8f);
            CheckProceduralMesh("EquipRadarHead", WorldModelBuilder.EquipRadarHead(), 400, 0.5f, 1.2f);
            CheckProceduralMesh("EquipSentryHead", WorldModelBuilder.EquipSentryHead(), 400, 0.3f, 1.0f);
            CheckProceduralMesh("EquipSentryBarrel", WorldModelBuilder.EquipSentryBarrel(), 400, 0.6f, 1.4f);
        }
    }
}
