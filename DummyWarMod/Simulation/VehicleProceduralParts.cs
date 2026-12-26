using System;
using System.Collections.Generic;

namespace DummyWarMod.Simulation
{
    /// <summary>
    /// Procedural detail meshes for vehicle parts that ship without a model (GAZ Tigr-M roof mount and
    /// 12.7 mm Kord). Built once and shared by every vehicle, so the extra detail costs no extra draw calls:
    /// one mesh per material instead of several stretched Unity primitives.
    /// Coordinates are Unity-style: +Z forward (barrel), +Y up, metres.
    /// </summary>
    public static class VehicleProceduralParts
    {
        private sealed class Builder
        {
            public readonly List<float> P = new List<float>(), N = new List<float>(), U = new List<float>();
            public readonly List<int> I = new List<int>();

            private int V(float x, float y, float z, float nx, float ny, float nz, float u, float v)
            {
                P.Add(x); P.Add(y); P.Add(z); N.Add(nx); N.Add(ny); N.Add(nz); U.Add(u); U.Add(v);
                return P.Count / 3 - 1;
            }

            /// <summary>Box with half sizes (hx, hy, hz), turned by yaw (radians) about Y, then by pitch about X.</summary>
            public void Box(float cx, float cy, float cz, float hx, float hy, float hz, float yaw = 0f, float pitch = 0f)
            {
                float cyw = (float)Math.Cos(yaw), syw = (float)Math.Sin(yaw), cp = (float)Math.Cos(pitch), sp = (float)Math.Sin(pitch);
                void R(ref float x, ref float y, ref float z)
                {
                    float y1 = y * cp - z * sp, z1 = y * sp + z * cp;
                    float x2 = x * cyw + z1 * syw, z2 = -x * syw + z1 * cyw;
                    x = x2; y = y1; z = z2;
                }
                for (int axis = 0; axis < 3; axis++)
                    for (int sgn = -1; sgn <= 1; sgn += 2)
                    {
                        float nx = axis == 0 ? sgn : 0f, ny = axis == 1 ? sgn : 0f, nz = axis == 2 ? sgn : 0f;
                        int b = P.Count / 3;
                        for (int k = 0; k < 4; k++)
                        {
                            float a = (k == 1 || k == 2) ? 1f : -1f, c = k >= 2 ? 1f : -1f;
                            float x, y, z;
                            if (axis == 0) { x = sgn * hx; y = a * hy; z = c * hz; }
                            else if (axis == 1) { x = c * hx; y = sgn * hy; z = a * hz; }
                            else { x = a * hx; y = c * hy; z = sgn * hz; }
                            float rnx = nx, rny = ny, rnz = nz;
                            R(ref x, ref y, ref z); R(ref rnx, ref rny, ref rnz);
                            V(cx + x, cy + y, cz + z, rnx, rny, rnz, (a + 1f) * 0.5f, (c + 1f) * 0.5f);
                        }
                        // wind so the face is front-facing for Unity (clockwise seen from outside)
                        if (sgn < 0) { I.Add(b); I.Add(b + 2); I.Add(b + 1); I.Add(b); I.Add(b + 3); I.Add(b + 2); }
                        else { I.Add(b); I.Add(b + 1); I.Add(b + 2); I.Add(b); I.Add(b + 2); I.Add(b + 3); }
                    }
            }

            /// <summary>Capped cylinder along Z (axis 'z') or Y (axis 'y'), from a to b, radius r.</summary>
            public void Cylinder(char axis, float cx, float cy, float cz, float a, float b, float r, int seg)
            {
                int ring0 = P.Count / 3;
                for (int s = 0; s <= seg; s++)
                {
                    double ang = 2.0 * Math.PI * s / seg;
                    float ca = (float)Math.Cos(ang), sa = (float)Math.Sin(ang);
                    for (int e = 0; e < 2; e++)
                    {
                        float t = e == 0 ? a : b;
                        if (axis == 'z') V(cx + ca * r, cy + sa * r, cz + t, ca, sa, 0f, s / (float)seg, e);
                        else V(cx + ca * r, cy + t, cz + sa * r, ca, 0f, sa, s / (float)seg, e);
                    }
                }
                for (int s = 0; s < seg; s++)
                {
                    int i0 = ring0 + s * 2, i1 = i0 + 2;
                    if (axis == 'y') { I.Add(i0); I.Add(i0 + 1); I.Add(i1); I.Add(i1); I.Add(i0 + 1); I.Add(i1 + 1); }
                    else { I.Add(i0); I.Add(i1); I.Add(i0 + 1); I.Add(i1); I.Add(i1 + 1); I.Add(i0 + 1); }
                }
                for (int e = 0; e < 2; e++)
                {
                    float t = e == 0 ? a : b, sg = e == 0 ? -1f : 1f;
                    int c = axis == 'z' ? V(cx, cy, cz + t, 0f, 0f, sg, 0.5f, 0.5f) : V(cx, cy + t, cz, 0f, sg, 0f, 0.5f, 0.5f);
                    int first = P.Count / 3;
                    for (int s = 0; s <= seg; s++)
                    {
                        double ang = 2.0 * Math.PI * s / seg;
                        float ca = (float)Math.Cos(ang), sa = (float)Math.Sin(ang);
                        if (axis == 'z') V(cx + ca * r, cy + sa * r, cz + t, 0f, 0f, sg, 0.5f + ca * 0.5f, 0.5f + sa * 0.5f);
                        else V(cx + ca * r, cy + t, cz + sa * r, 0f, sg, 0f, 0.5f + ca * 0.5f, 0.5f + sa * 0.5f);
                    }
                    for (int s = 0; s < seg; s++)
                    {
                        bool flip = (axis == 'z') != (e == 0);
                        I.Add(c);
                        if (flip) { I.Add(first + s); I.Add(first + s + 1); }
                        else { I.Add(first + s + 1); I.Add(first + s); }
                    }
                }
            }

            public IndexedMesh Build() => new IndexedMesh { Positions = P.ToArray(), Normals = N.ToArray(), Uvs = U.ToArray(), Indices = I.ToArray() };
        }

        /// <summary>12.7 mm Kord on its cradle, origin at the trunnion (gun pivot), muzzle at z = muzzleZ.</summary>
        public static IndexedMesh KordGun(float muzzleZ = 1.45f)
        {
            var b = new Builder();
            b.Box(0f, 0.005f, -0.12f, 0.055f, 0.065f, 0.26f);          // receiver
            b.Box(0f, 0.078f, -0.08f, 0.045f, 0.010f, 0.20f);          // feed cover
            b.Box(0f, 0.045f, -0.40f, 0.035f, 0.035f, 0.035f);         // back plate
            b.Cylinder('y', -0.05f, -0.02f, -0.43f, -0.07f, 0.0f, 0.016f, 8); // spade grips
            b.Cylinder('y', 0.05f, -0.02f, -0.43f, -0.07f, 0.0f, 0.016f, 8);
            b.Box(0f, 0.115f, 0.02f, 0.012f, 0.03f, 0.06f);            // rear sight block
            b.Box(0f, 0.105f, 0.30f, 0.025f, 0.008f, 0.04f);           // carrying handle bridge
            b.Box(0f, 0.08f, 0.30f, 0.008f, 0.03f, 0.008f);
            float brake = muzzleZ - 0.14f;
            b.Cylinder('z', 0f, 0.0f, 0f, 0.12f, brake, 0.024f, 12);     // barrel
            b.Cylinder('z', 0f, 0.0f, 0f, 0.14f, 0.62f, 0.034f, 12);     // thick chamber section
            b.Cylinder('z', 0f, -0.046f, 0f, 0.14f, 0.92f, 0.011f, 8);   // gas tube
            b.Box(0f, -0.046f, 0.92f, 0.016f, 0.016f, 0.02f);           // gas block
            b.Cylinder('z', 0f, 0.0f, 0f, brake, muzzleZ, 0.040f, 12);   // muzzle brake
            b.Box(0f, 0.045f, muzzleZ - 0.25f, 0.006f, 0.022f, 0.008f); // front sight
            b.Box(-0.15f, -0.05f, -0.12f, 0.085f, 0.105f, 0.13f);       // ammo box
            b.Box(-0.075f, 0.02f, -0.10f, 0.025f, 0.02f, 0.05f);        // feed chute
            b.Box(0f, -0.085f, -0.10f, 0.05f, 0.025f, 0.16f);           // cradle
            return b.Build();
        }

        /// <summary>Tigr-M roof ring, pintle and bent gun shield, origin at the turret pivot.</summary>
        public static IndexedMesh TigrRoofMount()
        {
            var b = new Builder();
            b.Cylinder('y', 0f, 0f, 0f, 0.0f, 0.07f, 0.40f, 24);       // roof ring
            b.Cylinder('y', 0f, 0f, 0f, 0.07f, 0.11f, 0.34f, 24);      // traverse race
            b.Cylinder('y', 0f, 0f, 0.18f, 0.11f, 0.19f, 0.045f, 10);  // pintle post
            b.Box(0f, 0.31f, 0.31f, 0.26f, 0.19f, 0.018f, 0f, -0.18f); // front shield, raked back
            b.Box(-0.36f, 0.29f, 0.22f, 0.12f, 0.17f, 0.016f, -0.75f, -0.12f); // side wings
            b.Box(0.36f, 0.29f, 0.22f, 0.12f, 0.17f, 0.016f, 0.75f, -0.12f);
            b.Box(0f, 0.47f, 0.33f, 0.10f, 0.03f, 0.016f, 0f, -0.18f); // sight cut-out lip
            b.Box(-0.20f, 0.14f, -0.22f, 0.06f, 0.06f, 0.10f);         // spare ammo can
            return b.Build();
        }

        // ---- Ural-4320 ZU-23-2 Guntruck (shared cached meshes per material + 1 instanced wheel mesh x6) ----

        /// <summary>Capped cylinder along X (wheel axle), from a to bb, radius r.</summary>
        private static void CylinderX(Builder b, float cy, float cz, float a, float bb, float r, int seg)
        {
            int ring0 = b.P.Count / 3;
            for (int s = 0; s <= seg; s++)
            {
                double ang = 2.0 * Math.PI * s / seg;
                float ca = (float)Math.Cos(ang), sa = (float)Math.Sin(ang);
                for (int e = 0; e < 2; e++)
                {
                    float t = e == 0 ? a : bb;
                    b.P.Add(t); b.P.Add(cy + ca * r); b.P.Add(cz + sa * r);
                    b.N.Add(0f); b.N.Add(ca); b.N.Add(sa);
                    b.U.Add(s / (float)seg); b.U.Add(e);
                }
            }
            for (int s = 0; s < seg; s++)
            {
                int i0 = ring0 + s * 2, i1 = i0 + 2;
                b.I.Add(i0); b.I.Add(i1); b.I.Add(i0 + 1);
                b.I.Add(i1); b.I.Add(i1 + 1); b.I.Add(i0 + 1);
            }
            for (int e = 0; e < 2; e++)
            {
                float t = e == 0 ? a : bb, sg = e == 0 ? -1f : 1f;
                int c = b.P.Count / 3;
                b.P.Add(t); b.P.Add(cy); b.P.Add(cz);
                b.N.Add(sg); b.N.Add(0f); b.N.Add(0f);
                b.U.Add(0.5f); b.U.Add(0.5f);
                int first = b.P.Count / 3;
                for (int s = 0; s <= seg; s++)
                {
                    double ang = 2.0 * Math.PI * s / seg;
                    float ca = (float)Math.Cos(ang), sa = (float)Math.Sin(ang);
                    b.P.Add(t); b.P.Add(cy + ca * r); b.P.Add(cz + sa * r);
                    b.N.Add(sg); b.N.Add(0f); b.N.Add(0f);
                    b.U.Add(0.5f + ca * 0.5f); b.U.Add(0.5f + sa * 0.5f);
                }
                for (int s = 0; s < seg; s++)
                {
                    b.I.Add(c);
                    if (e == 0) { b.I.Add(first + s + 1); b.I.Add(first + s); }
                    else { b.I.Add(first + s); b.I.Add(first + s + 1); }
                }
            }
        }

        /// <summary>Ural-4320 painted body: sloped hood, flared fenders, armored cab, ribbed cargo bed and gun plinth.</summary>
        public static IndexedMesh UralBodyArmor()
        {
            var b = new Builder();
            // Sloped engine hood & cowl
            b.Box(0f, 1.32f, 2.55f, 0.78f, 0.36f, 0.68f, 0f, 0.05f);
            b.Box(0f, 1.66f, 2.52f, 0.72f, 0.06f, 0.64f, 0f, 0.06f); // raised hood dome
            // Flared front fenders / mudguards over steering axle
            for (int side = -1; side <= 1; side += 2)
            {
                b.Box(side * 0.98f, 1.24f, 2.38f, 0.24f, 0.06f, 0.64f);
                b.Box(side * 0.98f, 1.05f, 2.95f, 0.24f, 0.16f, 0.07f, 0f, -0.35f);
                b.Box(side * 0.98f, 1.02f, 1.80f, 0.24f, 0.20f, 0.07f, 0f, 0.30f);
                b.Box(side * 0.88f, 1.46f, 2.55f, 0.08f, 0.18f, 0.56f); // hood side cheek
                // Cab steps
                b.Box(side * 1.12f, 0.72f, 1.38f, 0.10f, 0.03f, 0.34f);
                // Side mirror brackets
                b.Box(side * 1.22f, 1.98f, 1.82f, 0.03f, 0.16f, 0.06f);
                b.Box(side * 1.14f, 2.08f, 1.82f, 0.09f, 0.02f, 0.02f);
            }
            // Cab main lower body, pillars, roof & sun visor
            b.Box(0f, 1.34f, 1.36f, 1.08f, 0.42f, 0.72f);
            b.Box(0f, 2.26f, 1.30f, 1.08f, 0.09f, 0.72f);             // cab roof
            b.Box(0f, 2.24f, 2.08f, 1.04f, 0.035f, 0.14f, 0f, 0.26f);  // sun visor
            b.Box(0f, 1.96f, 0.72f, 1.08f, 0.32f, 0.08f);              // cab rear bulkhead
            b.Box(0f, 1.98f, 1.98f, 0.06f, 0.28f, 0.06f, 0f, -0.18f);  // center windshield divider
            for (int side = -1; side <= 1; side += 2)
            {
                b.Box(side * 1.02f, 1.98f, 1.96f, 0.06f, 0.28f, 0.08f, 0f, -0.18f); // A-pillars
                b.Box(side * 1.02f, 1.98f, 0.76f, 0.06f, 0.28f, 0.09f);             // B-pillars
                // Cab door lower reinforcement strip
                b.Box(side * 1.10f, 1.36f, 1.36f, 0.025f, 0.26f, 0.50f);
            }
            // Open flatbed cargo deck & ribbed sideboards
            b.Box(0f, 1.14f, -1.25f, 1.18f, 0.12f, 2.06f);
            for (int side = -1; side <= 1; side += 2)
            {
                b.Box(side * 1.13f, 1.48f, -1.25f, 0.05f, 0.26f, 2.04f);
                // Vertical stiffening ribs on sideboard
                for (int r = 0; r < 5; r++)
                {
                    float rz = -3.05f + r * 0.90f;
                    b.Box(side * 1.19f, 1.48f, rz, 0.025f, 0.28f, 0.045f);
                }
            }
            b.Box(0f, 1.56f, 0.74f, 1.18f, 0.34f, 0.06f);  // front bulkhead behind cab
            b.Box(0f, 1.46f, -3.26f, 1.18f, 0.24f, 0.06f); // tailgate
            // Spare wheel carrier box under left front deck
            b.Box(-0.88f, 1.10f, 0.35f, 0.24f, 0.32f, 0.32f);
            // ZU-23 raised turret plinth in flatbed
            b.Cylinder('y', 0f, 0f, -1.40f, 1.24f, 1.66f, 0.42f, 16);
            b.Cylinder('y', 0f, 0f, -1.40f, 1.66f, 1.76f, 0.50f, 16);
            return b.Build();
        }

        /// <summary>Ural-4320 dark metal chassis rails, bumper, bullbar, grille slats, fuel tanks, exhaust & axles.</summary>
        public static IndexedMesh UralChassisMetal()
        {
            var b = new Builder();
            // Twin chassis C-rails
            b.Box(-0.46f, 0.80f, 0f, 0.11f, 0.16f, 3.22f);
            b.Box(0.46f, 0.80f, 0f, 0.11f, 0.16f, 3.22f);
            // Cross-members & front/rear axles
            b.Box(0f, 0.54f, 2.37f, 0.88f, 0.09f, 0.10f);
            b.Box(0f, 0.54f, -1.11f, 0.88f, 0.10f, 0.11f);
            b.Box(0f, 0.54f, -2.42f, 0.88f, 0.10f, 0.11f);
            b.Cylinder('z', 0f, 0.54f, 0f, -1.24f, -0.98f, 0.18f, 10); // diff pumpkins
            b.Cylinder('z', 0f, 0.54f, 0f, -2.55f, -2.29f, 0.18f, 10);
            // Heavy steel front bumper + tow hooks + bullbar
            b.Box(0f, 0.80f, 3.26f, 1.22f, 0.16f, 0.14f);
            b.Box(-0.56f, 0.80f, 3.43f, 0.06f, 0.08f, 0.07f);
            b.Box(0.56f, 0.80f, 3.43f, 0.06f, 0.08f, 0.07f);
            b.Box(0f, 1.16f, 3.30f, 0.72f, 0.035f, 0.035f);
            b.Box(0f, 1.38f, 3.28f, 0.72f, 0.035f, 0.035f);
            b.Box(-0.68f, 1.14f, 3.28f, 0.035f, 0.28f, 0.035f);
            b.Box(0.68f, 1.14f, 3.28f, 0.035f, 0.28f, 0.035f);
            // Radiator grille slats + round headlight bezels
            b.Box(0f, 1.30f, 3.22f, 0.62f, 0.26f, 0.04f);
            for (int i = -2; i <= 2; i++)
                b.Box(i * 0.11f, 1.30f, 3.265f, 0.02f, 0.24f, 0.02f);
            for (int side = -1; side <= 1; side += 2)
            {
                b.Cylinder('z', side * 0.86f, 1.06f, 0f, 2.98f, 3.12f, 0.11f, 10);
                // Side fuel tanks
                b.Box(side * 0.88f, 0.76f, -0.05f, 0.26f, 0.24f, 0.56f);
                // Rear mud flaps
                b.Box(side * 0.98f, 0.58f, -3.02f, 0.24f, 0.34f, 0.03f);
            }
            // Vertical exhaust stack behind cab right side
            b.Cylinder('y', 1.14f, 0f, 0.64f, 0.92f, 2.52f, 0.045f, 8);
            // Rear bumper & hitch
            b.Box(0f, 0.78f, -3.28f, 1.12f, 0.11f, 0.09f);
            return b.Build();
        }

        /// <summary>Ural-4320 cab glass panes (split windshield + side windows).</summary>
        public static IndexedMesh UralGlass()
        {
            var b = new Builder();
            b.Box(-0.50f, 1.97f, 1.97f, 0.44f, 0.24f, 0.022f, 0f, -0.18f);
            b.Box(0.50f, 1.97f, 1.97f, 0.44f, 0.24f, 0.022f, 0f, -0.18f);
            b.Box(-1.05f, 1.96f, 1.38f, 0.022f, 0.22f, 0.52f);
            b.Box(1.05f, 1.96f, 1.38f, 0.022f, 0.22f, 0.52f);
            return b.Build();
        }

        /// <summary>Single off-road wheel (radius 0.54 m, width 0.34 m) pivoted at (0,0,0) for GPU instancing x6.</summary>
        public static IndexedMesh UralWheel()
        {
            var b = new Builder();
            const float r = 0.515f;
            CylinderX(b, 0f, 0f, -0.17f, 0.17f, r, 20);
            // 16 rugged off-road tread lugs
            const int lugs = 16;
            for (int i = 0; i < lugs; i++)
            {
                float ang = 2f * 3.14159265f * i / lugs;
                float cy = (float)Math.Cos(ang) * (r + 0.012f);
                float cz = (float)Math.Sin(ang) * (r + 0.012f);
                float side = (i & 1) == 0 ? -0.075f : 0.075f;
                b.Box(side, cy, cz, 0.085f, 0.028f, 0.055f, 0f, -ang);
            }
            // Steel wheel rim & central hub boss on both sides
            CylinderX(b, 0f, 0f, -0.185f, 0.185f, 0.28f, 12);
            CylinderX(b, 0f, 0f, -0.21f, 0.21f, 0.13f, 8);
            return b.Build();
        }

        /// <summary>ZU-23-2 rotating twin-AA carriage, angled gun shield, side ammo boxes and gunner seat.</summary>
        public static IndexedMesh Zu23Mount()
        {
            var b = new Builder();
            // Lower traverse ring & chassis base
            b.Cylinder('y', 0f, 0f, 0f, 0.0f, 0.10f, 0.44f, 16);
            b.Box(0f, 0.15f, -0.05f, 0.36f, 0.07f, 0.40f);
            // Twin side trunnion cheeks
            b.Box(-0.26f, 0.32f, 0.02f, 0.05f, 0.22f, 0.20f);
            b.Box(0.26f, 0.32f, 0.02f, 0.05f, 0.22f, 0.20f);
            // Sloped armored gun shield with open sight notch
            b.Box(-0.28f, 0.44f, 0.30f, 0.19f, 0.28f, 0.022f, 0.14f, -0.22f);
            b.Box(0.28f, 0.44f, 0.30f, 0.19f, 0.28f, 0.022f, -0.14f, -0.22f);
            b.Box(0f, 0.27f, 0.32f, 0.14f, 0.11f, 0.022f, 0f, -0.22f);
            // Twin 50-round ammo boxes + feed chutes
            b.Box(-0.46f, 0.34f, -0.04f, 0.13f, 0.18f, 0.22f);
            b.Box(0.46f, 0.34f, -0.04f, 0.13f, 0.18f, 0.22f);
            b.Box(-0.34f, 0.36f, 0.02f, 0.06f, 0.06f, 0.08f);
            b.Box(0.34f, 0.36f, 0.02f, 0.06f, 0.06f, 0.08f);
            // Gunner seat behind breech & handwheel rim
            b.Box(0f, 0.18f, -0.46f, 0.18f, 0.04f, 0.16f);
            b.Box(0f, 0.32f, -0.60f, 0.17f, 0.16f, 0.03f);
            CylinderX(b, 0.32f, -0.24f, -0.36f, -0.32f, 0.12f, 10);
            return b.Build();
        }

        /// <summary>Twin 23 mm 2A14 autocannon barrels with recoil jackets, gas blocks and conical flash suppressors.</summary>
        public static IndexedMesh Zu23Barrels(float barrelLength = 1.90f)
        {
            var b = new Builder();
            float len = Math.Max(1.2f, barrelLength);
            float coneStart = len - 0.18f;
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * 0.14f;
                // Breech receiver housing
                b.Box(x, 0f, -0.14f, 0.065f, 0.095f, 0.28f);
                // Thick perforated barrel cooling jacket near breech
                b.Cylinder('z', x, 0f, 0f, 0.10f, 0.72f, 0.046f, 10);
                // Main barrel tube
                b.Cylinder('z', x, 0f, 0f, 0.10f, coneStart, 0.028f, 10);
                // Under-barrel gas tube & gas block
                b.Cylinder('z', x, -0.046f, 0f, 0.14f, 1.05f, 0.013f, 8);
                b.Box(x, -0.036f, 1.06f, 0.022f, 0.028f, 0.032f);
                // Conical flash suppressor at muzzle
                b.Cylinder('z', x, 0f, 0f, coneStart, len - 0.09f, 0.036f, 10);
                b.Cylinder('z', x, 0f, 0f, len - 0.09f, len, 0.052f, 10);
            }
            // Cross cradle yoke tying twin receivers
            b.Box(0f, -0.065f, 0.04f, 0.20f, 0.045f, 0.16f);
            // Optical reflector sight arm on left
            b.Box(-0.18f, 0.14f, 0.02f, 0.025f, 0.08f, 0.025f);
            b.Cylinder('z', -0.18f, 0.21f, 0.02f, -0.10f, 0.12f, 0.038f, 10);
            return b.Build();
        }
    }
}
