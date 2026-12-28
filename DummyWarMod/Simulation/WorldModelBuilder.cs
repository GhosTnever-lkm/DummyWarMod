using System;
using System.Collections.Generic;

namespace DummyWarMod.Simulation
{
    /// <summary>
    /// Pure-C# indexed triangle mesh container for procedural world, operator gear, air-support,
    /// missile, mine and field-equipment 3D models. Zero UnityEngine dependencies.
    /// Named ProceduralMeshData to avoid collision with VehicleMeshOptimizer.IndexedMesh.
    /// </summary>
    public sealed class ProceduralMeshData
    {
        public float[] Positions;
        public float[] Normals;
        public float[] Uvs;
        public int[] Indices;

        public int VertexCount => Positions == null ? 0 : Positions.Length / 3;
        public int TriangleCount => Indices == null ? 0 : Indices.Length / 3;

        public void GetBounds(out float minX, out float minY, out float minZ, out float maxX, out float maxY, out float maxZ)
        {
            minX = minY = minZ = float.MaxValue;
            maxX = maxY = maxZ = float.MinValue;
            if (Positions == null || Positions.Length < 3)
            {
                minX = minY = minZ = maxX = maxY = maxZ = 0f;
                return;
            }
            for (int i = 0; i + 2 < Positions.Length; i += 3)
            {
                float x = Positions[i], y = Positions[i + 1], z = Positions[i + 2];
                if (x < minX) minX = x; if (x > maxX) maxX = x;
                if (y < minY) minY = y; if (y > maxY) maxY = y;
                if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
            }
        }
    }

    /// <summary>
    /// Builds sculpted, combined per-material 3D meshes for:
    ///   - Operator tactical gear (helmets, eyewear, earpro, facewear, plate carriers, pouches, backpacks, war belts)
    ///   - Map props (trucks, pickups, shipping containers, trees, bushes, jersey barriers, sandbags, street lamps)
    ///   - Loose dynamic physics props (wooden crate, jerrycan, steel drum)
    ///   - Air support (Mi-24P Hind gunship, Igla-S MANPADS missile)
    ///   - Airdrop supply crate + ribbed parachute canopy with shroud lines
    ///   - ATGM missile, Vant-VM ballistic shield, PMN-2 / MON-50 / TM-62M mines
    ///   - 8 deployable tactical field-equipment items
    ///
    /// Every triangle uses Unity left-handed outward clockwise winding: dot(cross(b - a, c - a), n) > 0.
    /// Combining parts per material cuts draw calls by 3-6x vs GameObject.CreatePrimitive clusters!
    /// </summary>
    public static class WorldModelBuilder
    {
        private const float Pi = 3.14159265f;
        private const float TwoPi = 6.28318531f;

        private sealed class Builder
        {
            private readonly List<float> p = new List<float>(256);
            private readonly List<float> n = new List<float>(256);
            private readonly List<float> u = new List<float>(172);
            private readonly List<int> idx = new List<int>(384);

            private int V(float x, float y, float z, float nx, float ny, float nz, float uvx, float uvy)
            {
                float len = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
                if (len < 1e-6f) { nx = 0f; ny = 1f; nz = 0f; }
                else { float inv = 1f / len; nx *= inv; ny *= inv; nz *= inv; }
                p.Add(x); p.Add(y); p.Add(z);
                n.Add(nx); n.Add(ny); n.Add(nz);
                u.Add(uvx); u.Add(uvy);
                return p.Count / 3 - 1;
            }

            /// <summary>Adds a quad oriented so its Unity front normal agrees with (nx, ny, nz).</summary>
            private void Quad(int a, int b, int c, int d, float nx, float ny, float nz)
            {
                Tri(a, b, c, nx, ny, nz);
                Tri(a, c, d, nx, ny, nz);
            }

            private void Tri(int a, int b, int c, float nx, float ny, float nz)
            {
                int ia = a * 3, ib = b * 3, ic = c * 3;
                float ux = p[ib] - p[ia], uy = p[ib + 1] - p[ia + 1], uz = p[ib + 2] - p[ia + 2];
                float vx = p[ic] - p[ia], vy = p[ic + 1] - p[ia + 1], vz = p[ic + 2] - p[ia + 2];
                float cx = uy * vz - uz * vy, cy = uz * vx - ux * vz, cz = ux * vy - uy * vx;
                idx.Add(a);
                if (cx * nx + cy * ny + cz * nz >= 0f) { idx.Add(b); idx.Add(c); }
                else { idx.Add(c); idx.Add(b); }
            }

            /// <summary>Adds an oriented box with center (cx,cy,cz), half-extents (hx,hy,hz), yaw about Y, pitch about X, roll about Z.</summary>
            public void Box(float cx, float cy, float cz, float hx, float hy, float hz, float yaw = 0f, float pitch = 0f, float roll = 0f)
            {
                float cyw = (float)Math.Cos(yaw), syw = (float)Math.Sin(yaw);
                float cp = (float)Math.Cos(pitch), sp = (float)Math.Sin(pitch);
                float cr = (float)Math.Cos(roll), sr = (float)Math.Sin(roll);

                void Rot(ref float x, ref float y, ref float z)
                {
                    float x0 = x * cr - y * sr, y0 = x * sr + y * cr, z0 = z;
                    float y1 = y0 * cp - z0 * sp, z1 = y0 * sp + z0 * cp;
                    float x2 = x0 * cyw + z1 * syw, z2 = -x0 * syw + z1 * cyw;
                    x = x2; y = y1; z = z2;
                }

                for (int axis = 0; axis < 3; axis++)
                {
                    for (int sgn = -1; sgn <= 1; sgn += 2)
                    {
                        float nx = axis == 0 ? sgn : 0f, ny = axis == 1 ? sgn : 0f, nz = axis == 2 ? sgn : 0f;
                        float rnx = nx, rny = ny, rnz = nz;
                        Rot(ref rnx, ref rny, ref rnz);
                        int[] q = new int[4];
                        for (int k = 0; k < 4; k++)
                        {
                            float a = (k == 1 || k == 2) ? 1f : -1f;
                            float c = k >= 2 ? 1f : -1f;
                            float x, y, z;
                            if (axis == 0) { x = sgn * hx; y = a * hy; z = c * hz; }
                            else if (axis == 1) { x = c * hx; y = sgn * hy; z = a * hz; }
                            else { x = a * hx; y = c * hy; z = sgn * hz; }
                            Rot(ref x, ref y, ref z);
                            q[k] = V(cx + x, cy + y, cz + z, rnx, rny, rnz, (a + 1f) * 0.5f, (c + 1f) * 0.5f);
                        }
                        Quad(q[0], q[1], q[2], q[3], rnx, rny, rnz);
                    }
                }
            }

            /// <summary>Adds a beveled (chamfered) box for richer silhouettes on armor plates, packs, crates and shields.</summary>
            public void BevelBox(float cx, float cy, float cz, float hx, float hy, float hz, float bevel, float yaw = 0f, float pitch = 0f, float roll = 0f)
            {
                float b = Math.Min(bevel, Math.Min(hx, Math.Min(hy, hz)) * 0.35f);
                if (b <= 1e-4f) { Box(cx, cy, cz, hx, hy, hz, yaw, pitch, roll); return; }
                // 3-slab chamfered core (keeps exact outer bounds hx, hy, hz with softened edges in 36 tris)
                Box(cx, cy, cz, hx - b, hy, hz - b, yaw, pitch, roll);
                Box(cx, cy, cz, hx, hy - b, hz - b, yaw, pitch, roll);
                Box(cx, cy, cz, hx - b, hy - b, hz, yaw, pitch, roll);
            }

            /// <summary>Tapered capped cylinder (frustum) along axis 'x', 'y' or 'z'.</summary>
            public void Frustum(char axis, float cx, float cy, float cz, float a, float b, float ra, float rb, int seg,
                float yaw = 0f, float pitch = 0f, bool capA = true, bool capB = true)
            {
                float cyw = (float)Math.Cos(yaw), syw = (float)Math.Sin(yaw);
                float cp = (float)Math.Cos(pitch), sp = (float)Math.Sin(pitch);
                void Rot(ref float x, ref float y, ref float z)
                {
                    float y1 = y * cp - z * sp, z1 = y * sp + z * cp;
                    float x2 = x * cyw + z1 * syw, z2 = -x * syw + z1 * cyw;
                    x = x2; y = y1; z = z2;
                }
                void ToWorld(float t, float ca, float sa, float r, out float wx, out float wy, out float wz)
                {
                    float lx, ly, lz;
                    if (axis == 'x') { lx = t; ly = ca * r; lz = sa * r; }
                    else if (axis == 'y') { lx = ca * r; ly = t; lz = sa * r; }
                    else { lx = ca * r; ly = sa * r; lz = t; }
                    Rot(ref lx, ref ly, ref lz);
                    wx = cx + lx; wy = cy + ly; wz = cz + lz;
                }
                void NormalDir(float ca, float sa, float slope, out float nx, out float ny, out float nz)
                {
                    if (axis == 'x') { nx = slope; ny = ca; nz = sa; }
                    else if (axis == 'y') { nx = ca; ny = slope; nz = sa; }
                    else { nx = ca; ny = sa; nz = slope; }
                    Rot(ref nx, ref ny, ref nz);
                }

                float len = Math.Abs(b - a);
                float slope = len > 1e-5f ? (ra - rb) / (b - a) : 0f;
                int[] v0 = new int[seg + 1];
                int[] v1 = new int[seg + 1];
                for (int s = 0; s <= seg; s++)
                {
                    double ang = TwoPi * s / seg;
                    float ca = (float)Math.Cos(ang), sa = (float)Math.Sin(ang);
                    NormalDir(ca, sa, slope, out float nx, out float ny, out float nz);
                    ToWorld(a, ca, sa, ra, out float x0, out float y0, out float z0);
                    ToWorld(b, ca, sa, rb, out float x1, out float y1, out float z1);
                    v0[s] = V(x0, y0, z0, nx, ny, nz, s / (float)seg, 0f);
                    v1[s] = V(x1, y1, z1, nx, ny, nz, s / (float)seg, 1f);
                }
                for (int s = 0; s < seg; s++)
                {
                    double ang = TwoPi * (s + 0.5) / seg;
                    NormalDir((float)Math.Cos(ang), (float)Math.Sin(ang), slope, out float nx, out float ny, out float nz);
                    Quad(v0[s], v1[s], v1[s + 1], v0[s + 1], nx, ny, nz);
                }
                if (capA && ra > 1e-4f)
                {
                    float sg = b >= a ? -1f : 1f;
                    float nx = axis == 'x' ? sg : 0f, ny = axis == 'y' ? sg : 0f, nz = axis == 'z' ? sg : 0f;
                    Rot(ref nx, ref ny, ref nz);
                    ToWorld(a, 0f, 0f, 0f, out float ox, out float oy, out float oz);
                    int center = V(ox, oy, oz, nx, ny, nz, 0.5f, 0.5f);
                    int[] ring = new int[seg + 1];
                    for (int s = 0; s <= seg; s++)
                    {
                        double ang = TwoPi * s / seg;
                        float ca = (float)Math.Cos(ang), sa = (float)Math.Sin(ang);
                        ToWorld(a, ca, sa, ra, out float wx, out float wy, out float wz);
                        ring[s] = V(wx, wy, wz, nx, ny, nz, 0.5f + ca * 0.5f, 0.5f + sa * 0.5f);
                    }
                    for (int s = 0; s < seg; s++) Tri(center, ring[s], ring[s + 1], nx, ny, nz);
                }
                if (capB && rb > 1e-4f)
                {
                    float sg = b >= a ? 1f : -1f;
                    float nx = axis == 'x' ? sg : 0f, ny = axis == 'y' ? sg : 0f, nz = axis == 'z' ? sg : 0f;
                    Rot(ref nx, ref ny, ref nz);
                    ToWorld(b, 0f, 0f, 0f, out float ox, out float oy, out float oz);
                    int center = V(ox, oy, oz, nx, ny, nz, 0.5f, 0.5f);
                    int[] ring = new int[seg + 1];
                    for (int s = 0; s <= seg; s++)
                    {
                        double ang = TwoPi * s / seg;
                        float ca = (float)Math.Cos(ang), sa = (float)Math.Sin(ang);
                        ToWorld(b, ca, sa, rb, out float wx, out float wy, out float wz);
                        ring[s] = V(wx, wy, wz, nx, ny, nz, 0.5f + ca * 0.5f, 0.5f + sa * 0.5f);
                    }
                    for (int s = 0; s < seg; s++) Tri(center, ring[s], ring[s + 1], nx, ny, nz);
                }
            }

            public void Cylinder(char axis, float cx, float cy, float cz, float a, float b, float r, int seg,
                float yaw = 0f, float pitch = 0f)
                => Frustum(axis, cx, cy, cz, a, b, r, r, seg, yaw, pitch);

            /// <summary>Revolved elliptical dome/shell from polar angle theta0..theta1 (0=top, PI/2=equator, PI=bottom).</summary>
            public void EllipsoidDome(float cx, float cy, float cz, float rx, float ry, float rz,
                float theta0, float theta1, int rings, int seg, float phiStart = 0f, float phiSpan = TwoPi,
                bool doubleSided = false, bool capBottom = false)
            {
                int[,] grid = new int[rings + 1, seg + 1];
                for (int r = 0; r <= rings; r++)
                {
                    float vt = r / (float)rings;
                    float th = theta0 + (theta1 - theta0) * vt;
                    float sth = (float)Math.Sin(th), cth = (float)Math.Cos(th);
                    for (int s = 0; s <= seg; s++)
                    {
                        float ut = s / (float)seg;
                        float ph = phiStart + phiSpan * ut;
                        float cph = (float)Math.Cos(ph), sph = (float)Math.Sin(ph);
                        float lx = rx * sth * cph;
                        float ly = ry * cth;
                        float lz = rz * sth * sph;
                        float nx = sth * cph / Math.Max(0.001f, rx);
                        float ny = cth / Math.Max(0.001f, ry);
                        float nz = sth * sph / Math.Max(0.001f, rz);
                        grid[r, s] = V(cx + lx, cy + ly, cz + lz, nx, ny, nz, ut, vt);
                    }
                }
                for (int r = 0; r < rings; r++)
                {
                    float th = theta0 + (theta1 - theta0) * ((r + 0.5f) / rings);
                    float sth = (float)Math.Sin(th), cth = (float)Math.Cos(th);
                    for (int s = 0; s < seg; s++)
                    {
                        float ph = phiStart + phiSpan * ((s + 0.5f) / seg);
                        float nx = sth * (float)Math.Cos(ph) / Math.Max(0.001f, rx);
                        float ny = cth / Math.Max(0.001f, ry);
                        float nz = sth * (float)Math.Sin(ph) / Math.Max(0.001f, rz);
                        Quad(grid[r, s], grid[r, s + 1], grid[r + 1, s + 1], grid[r + 1, s], nx, ny, nz);
                    }
                }
                if (doubleSided)
                {
                    int[,] ig = new int[rings + 1, seg + 1];
                    for (int r = 0; r <= rings; r++)
                    {
                        float th = theta0 + (theta1 - theta0) * (r / (float)rings);
                        float sth = (float)Math.Sin(th), cth = (float)Math.Cos(th);
                        for (int s = 0; s <= seg; s++)
                        {
                            float ph = phiStart + phiSpan * (s / (float)seg);
                            float cph = (float)Math.Cos(ph), sph = (float)Math.Sin(ph);
                            ig[r, s] = V(cx + rx * 0.96f * sth * cph, cy + ry * 0.96f * cth, cz + rz * 0.96f * sth * sph,
                                -sth * cph / Math.Max(0.001f, rx), -cth / Math.Max(0.001f, ry), -sth * sph / Math.Max(0.001f, rz),
                                s / (float)seg, r / (float)rings);
                        }
                    }
                    for (int r = 0; r < rings; r++)
                    {
                        float th = theta0 + (theta1 - theta0) * ((r + 0.5f) / rings);
                        float sth = (float)Math.Sin(th), cth = (float)Math.Cos(th);
                        for (int s = 0; s < seg; s++)
                        {
                            float ph = phiStart + phiSpan * ((s + 0.5f) / seg);
                            Quad(ig[r, s], ig[r + 1, s], ig[r + 1, s + 1], ig[r, s + 1],
                                -sth * (float)Math.Cos(ph) / Math.Max(0.001f, rx),
                                -cth / Math.Max(0.001f, ry),
                                -sth * (float)Math.Sin(ph) / Math.Max(0.001f, rz));
                        }
                    }
                }
                if (capBottom)
                {
                    float yBot = cy + ry * (float)Math.Cos(theta1);
                    float sBot = (float)Math.Sin(theta1);
                    int ctr = V(cx, yBot, cz, 0f, -1f, 0f, 0.5f, 0.5f);
                    int[] ring = new int[seg + 1];
                    for (int s = 0; s <= seg; s++)
                    {
                        float ph = phiStart + phiSpan * (s / (float)seg);
                        ring[s] = V(cx + rx * sBot * (float)Math.Cos(ph), yBot, cz + rz * sBot * (float)Math.Sin(ph), 0f, -1f, 0f, 0.5f, 0.5f);
                    }
                    for (int s = 0; s < seg; s++) Tri(ctr, ring[s], ring[s + 1], 0f, -1f, 0f);
                }
            }

            /// <summary>Extrudes a closed 2D (z, y) convex profile along X from -halfX to +halfX.</summary>
            public void ProfileX(float cx, float cy, float cz, float[] pz, float[] py, float halfX)
            {
                int m = pz.Length;
                float czAvg = 0f, cyAvg = 0f;
                for (int i = 0; i < m; i++) { czAvg += pz[i]; cyAvg += py[i]; }
                czAvg /= m; cyAvg /= m;
                // Side walls
                for (int i = 0; i < m; i++)
                {
                    int j = (i + 1) % m;
                    float dz = pz[j] - pz[i], dy = py[j] - py[i];
                    float nz = -dy, ny = dz;
                    float midZ = (pz[i] + pz[j]) * 0.5f - czAvg, midY = (py[i] + py[j]) * 0.5f - cyAvg;
                    if (nz * midZ + ny * midY < 0f) { nz = -nz; ny = -ny; }
                    int a = V(cx - halfX, cy + py[i], cz + pz[i], 0f, ny, nz, 0f, 0f);
                    int b = V(cx + halfX, cy + py[i], cz + pz[i], 0f, ny, nz, 1f, 0f);
                    int c = V(cx + halfX, cy + py[j], cz + pz[j], 0f, ny, nz, 1f, 1f);
                    int d = V(cx - halfX, cy + py[j], cz + pz[j], 0f, ny, nz, 0f, 1f);
                    Quad(a, b, c, d, 0f, ny, nz);
                }
                // End caps
                for (int side = -1; side <= 1; side += 2)
                {
                    float x = cx + side * halfX;
                    int ctr = V(x, cy + cyAvg, cz + czAvg, side, 0f, 0f, 0.5f, 0.5f);
                    int[] ring = new int[m];
                    for (int i = 0; i < m; i++) ring[i] = V(x, cy + py[i], cz + pz[i], side, 0f, 0f, pz[i], py[i]);
                    for (int i = 0; i < m; i++) Tri(ctr, ring[i], ring[(i + 1) % m], side, 0f, 0f);
                }
            }

            /// <summary>Extrudes a closed 2D (x, z) convex profile along Y from y0 to y1.</summary>
            public void ProfileY(float cx, float y0, float y1, float cz, float[] px, float[] pz)
            {
                int m = px.Length;
                float ax = 0f, az = 0f;
                for (int i = 0; i < m; i++) { ax += px[i]; az += pz[i]; }
                ax /= m; az /= m;
                for (int i = 0; i < m; i++)
                {
                    int j = (i + 1) % m;
                    float dx = px[j] - px[i], dz = pz[j] - pz[i];
                    float nx = -dz, nz = dx;
                    float mx = (px[i] + px[j]) * 0.5f - ax, mz = (pz[i] + pz[j]) * 0.5f - az;
                    if (nx * mx + nz * mz < 0f) { nx = -nx; nz = -nz; }
                    int a = V(cx + px[i], y0, cz + pz[i], nx, 0f, nz, 0f, 0f);
                    int b = V(cx + px[j], y0, cz + pz[j], nx, 0f, nz, 1f, 0f);
                    int c = V(cx + px[j], y1, cz + pz[j], nx, 0f, nz, 1f, 1f);
                    int d = V(cx + px[i], y1, cz + pz[i], nx, 0f, nz, 0f, 1f);
                    Quad(a, b, c, d, nx, 0f, nz);
                }
                int cb = V(cx + ax, y0, cz + az, 0f, -1f, 0f, 0.5f, 0.5f);
                int ct = V(cx + ax, y1, cz + az, 0f, 1f, 0f, 0.5f, 0.5f);
                int[] rb = new int[m], rt = new int[m];
                for (int i = 0; i < m; i++)
                {
                    rb[i] = V(cx + px[i], y0, cz + pz[i], 0f, -1f, 0f, px[i], pz[i]);
                    rt[i] = V(cx + px[i], y1, cz + pz[i], 0f, 1f, 0f, px[i], pz[i]);
                }
                for (int i = 0; i < m; i++)
                {
                    Tri(cb, rb[i], rb[(i + 1) % m], 0f, -1f, 0f);
                    Tri(ct, rt[i], rt[(i + 1) % m], 0f, 1f, 0f);
                }
            }

            /// <summary>Organic faceted foliage blob (low-poly sphere with deterministic vertex displacement).</summary>
            public void FoliageBlob(float cx, float cy, float cz, float rx, float ry, float rz, int rings, int seg, int seed)
            {
                int[,] g = new int[rings + 1, seg + 1];
                for (int r = 0; r <= rings; r++)
                {
                    float th = Pi * r / rings;
                    float sth = (float)Math.Sin(th), cth = (float)Math.Cos(th);
                    for (int s = 0; s <= seg; s++)
                    {
                        int sw = s % seg;
                        float ph = TwoPi * sw / seg;
                        float wob = 1f;
                        if (r > 0 && r < rings)
                        {
                            uint h = (uint)(seed * 374761393 + r * 668265263 + sw * 2246822519u);
                            h = (h ^ (h >> 13)) * 1274126177u;
                            wob = 0.84f + ((h & 255) / 255f) * 0.28f;
                        }
                        float cph = (float)Math.Cos(ph), sph = (float)Math.Sin(ph);
                        float x = rx * wob * sth * cph, y = ry * wob * cth, z = rz * wob * sth * sph;
                        g[r, s] = V(cx + x, cy + y, cz + z, x / (rx * rx), y / (ry * ry), z / (rz * rz), s / (float)seg, r / (float)rings);
                    }
                }
                for (int r = 0; r < rings; r++)
                {
                    float th = Pi * (r + 0.5f) / rings;
                    float sth = (float)Math.Sin(th), cth = (float)Math.Cos(th);
                    for (int s = 0; s < seg; s++)
                    {
                        float ph = TwoPi * (s + 0.5f) / seg;
                        float nx = sth * (float)Math.Cos(ph) / rx, ny = cth / ry, nz = sth * (float)Math.Sin(ph) / rz;
                        if (r == 0) Tri(g[0, s], g[1, s + 1], g[1, s], nx, ny, nz);
                        else if (r == rings - 1) Tri(g[r, s], g[r, s + 1], g[r + 1, s], nx, ny, nz);
                        else Quad(g[r, s], g[r, s + 1], g[r + 1, s + 1], g[r + 1, s], nx, ny, nz);
                    }
                }
            }

            /// <summary>Thin angled strut/line between two 3D points with square cross-section of half-thickness r.</summary>
            public void Strut(float x0, float y0, float z0, float x1, float y1, float z1, float r)
            {
                float dx = x1 - x0, dy = y1 - y0, dz = z1 - z0;
                float len = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
                if (len < 1e-4f) return;
                float fx = dx / len, fy = dy / len, fz = dz / len;
                float yaw = (float)Math.Atan2(fx, fz);
                float horiz = (float)Math.Sqrt(fx * fx + fz * fz);
                float pitch = -(float)Math.Atan2(fy, horiz);
                Box((x0 + x1) * 0.5f, (y0 + y1) * 0.5f, (z0 + z1) * 0.5f, r, r, len * 0.5f, yaw, pitch);
            }

            public ProceduralMeshData Build() => new ProceduralMeshData
            {
                Positions = p.ToArray(),
                Normals = n.ToArray(),
                Uvs = u.ToArray(),
                Indices = idx.ToArray()
            };
        }

        // ==================== 1. OPERATOR TACTICAL GEAR ====================

        public static ProceduralMeshData FastHelmetShell()
        {
            var b = new Builder();
            // High-cut ballistic shell with gentle rear flare (covers crown down to brow/nape without hiding eyes)
            b.EllipsoidDome(0f, 0.038f, -0.006f, 0.112f, 0.092f, 0.122f, 0f, Pi * 0.57f, 6, 16, 0f, TwoPi, false, true);
            // Rear skirt flare
            b.Box(0f, 0.018f, -0.106f, 0.072f, 0.018f, 0.022f, 0f, 0.24f);
            return b.Build();
        }

        public static ProceduralMeshData FastHelmetHardware()
        {
            var b = new Builder();
            for (int side = -1; side <= 1; side += 2)
            {
                // Stepped ARC accessory rails
                b.BevelBox(side * 0.108f, 0.030f, 0.006f, 0.007f, 0.012f, 0.056f, 0.002f, -side * 0.12f, side * 0.10f);
                b.Box(side * 0.113f, 0.030f, -0.022f, 0.004f, 0.016f, 0.012f, -side * 0.12f);
                // Side bungee clips
                b.Box(side * 0.102f, 0.056f, 0.048f, 0.005f, 0.007f, 0.010f);
            }
            // Front 3-hole Wilcox NVG shroud
            b.BevelBox(0f, 0.058f, 0.109f, 0.026f, 0.023f, 0.008f, 0.002f, 0f, -0.28f);
            b.Box(0f, 0.058f, 0.116f, 0.013f, 0.014f, 0.004f, 0f, -0.28f);
            // Rear counterweight battery pack
            b.BevelBox(0f, 0.028f, -0.118f, 0.036f, 0.018f, 0.011f, 0.003f, 0f, 0.20f);
            // Top strobe / IR beacon puck
            b.Cylinder('y', 0f, 0.126f, -0.015f, -0.004f, 0.008f, 0.018f, 8);
            return b.Build();
        }

        public static ProceduralMeshData OpsVisor()
        {
            var b = new Builder();
            // Curved multi-segment ballistic polycarbonate visor
            const int segs = 7;
            for (int i = 0; i < segs; i++)
            {
                float t = (i + 0.5f) / segs - 0.5f;
                float ang = t * 1.15f;
                float x = (float)Math.Sin(ang) * 0.118f;
                float z = (float)Math.Cos(ang) * 0.118f;
                b.Box(x, 0.006f, z, 0.016f, 0.030f, 0.004f, ang, 0.12f);
            }
            return b.Build();
        }

        public static ProceduralMeshData AltynDome()
        {
            var b = new Builder();
            // Heavy Russian Altyn / 6B47 titanium dome
            b.EllipsoidDome(0f, 0.040f, -0.008f, 0.120f, 0.096f, 0.128f, 0f, Pi * 0.60f, 6, 16, 0f, TwoPi, false, true);
            b.Cylinder('x', 0f, 0.016f, 0.068f, -0.124f, 0.124f, 0.010f, 8); // visor hinge axle
            return b.Build();
        }

        public static ProceduralMeshData AltynShield()
        {
            var b = new Builder();
            // Curved wraparound armored face shield leaving horizontal eye slit open
            for (int i = 0; i < 5; i++)
            {
                float ang = ((i + 0.5f) / 5f - 0.5f) * 1.10f;
                float x = (float)Math.Sin(ang) * 0.122f;
                float z = (float)Math.Cos(ang) * 0.122f;
                b.Box(x, 0.038f, z, 0.018f, 0.018f, 0.009f, ang, 0.06f);  // upper brow bar
                b.Box(x, -0.032f, z, 0.018f, 0.028f, 0.009f, ang, 0.08f); // lower chin armor
            }
            // Side vertical cheeks
            b.Box(-0.084f, 0.006f, 0.092f, 0.014f, 0.036f, 0.010f, -0.55f);
            b.Box(0.084f, 0.006f, 0.092f, 0.014f, 0.036f, 0.010f, 0.55f);
            return b.Build();
        }

        public static ProceduralMeshData AltynSlit()
        {
            var b = new Builder();
            for (int i = 0; i < 3; i++)
            {
                float ang = (i - 1) * 0.30f;
                b.Box((float)Math.Sin(ang) * 0.121f, 0.008f, (float)Math.Cos(ang) * 0.121f, 0.024f, 0.013f, 0.004f, ang, 0.07f);
            }
            return b.Build();
        }

        public static ProceduralMeshData TacticalCap()
        {
            var b = new Builder();
            b.EllipsoidDome(0f, 0.044f, -0.006f, 0.104f, 0.065f, 0.112f, 0f, Pi * 0.52f, 5, 14, 0f, TwoPi, false, true);
            // Curved 3-segment bill/brim
            b.Box(0f, 0.033f, 0.108f, 0.050f, 0.005f, 0.042f, 0f, 0.14f);
            b.Box(-0.056f, 0.029f, 0.098f, 0.024f, 0.005f, 0.036f, -0.25f, 0.14f, 0.16f);
            b.Box(0.056f, 0.029f, 0.098f, 0.024f, 0.005f, 0.036f, 0.25f, 0.14f, -0.16f);
            // Button on crown
            b.Cylinder('y', 0f, 0.110f, -0.006f, -0.002f, 0.005f, 0.009f, 8);
            return b.Build();
        }

        public static ProceduralMeshData EyewearFrame(int style)
        {
            var b = new Builder();
            if (style == 2)
            {
                // Panoramic ballistic goggles frame
                b.BevelBox(0f, 0.028f, 0.108f, 0.082f, 0.008f, 0.017f, 0.002f);
                b.BevelBox(0f, -0.020f, 0.108f, 0.082f, 0.008f, 0.017f, 0.002f);
                b.Box(-0.078f, 0.004f, 0.106f, 0.010f, 0.028f, 0.018f, -0.20f);
                b.Box(0.078f, 0.004f, 0.106f, 0.010f, 0.028f, 0.018f, 0.20f);
            }
            else
            {
                // Wraparound ballistic glasses brow bar + temples
                b.Box(0f, 0.018f, 0.108f, 0.078f, 0.005f, 0.012f);
                b.Box(-0.074f, 0.012f, 0.068f, 0.004f, 0.005f, 0.044f, -0.08f);
                b.Box(0.074f, 0.012f, 0.068f, 0.004f, 0.005f, 0.044f, 0.08f);
            }
            return b.Build();
        }

        public static ProceduralMeshData EyewearLens(int style)
        {
            var b = new Builder();
            float hy = style == 2 ? 0.020f : (style == 0 ? 0.016f : 0.013f);
            float z = style == 2 ? 0.120f : 0.111f;
            b.Box(-0.036f, 0.004f, z, 0.034f, hy, 0.004f, -0.10f);
            b.Box(0.036f, 0.004f, z, 0.034f, hy, 0.004f, 0.10f);
            b.Box(0f, 0.009f, z + 0.002f, 0.012f, 0.006f, 0.004f);
            return b.Build();
        }

        public static ProceduralMeshData EarproHeadset(bool withHeadband)
        {
            var b = new Builder();
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * 0.108f;
                // Contoured Peltor ComTac earcup
                b.Cylinder('x', x, -0.004f, -0.004f, -0.013f, 0.013f, 0.036f, 12);
                b.Frustum('x', x + side * 0.013f, -0.004f, -0.004f, 0f, side * 0.008f, 0.032f, 0.022f, 10);
                // Side mount wire
                b.Cylinder('y', x + side * 0.006f, 0.040f, -0.004f, -0.012f, 0.020f, 0.004f, 6);
            }
            // Curved boom microphone on left side
            b.Strut(-0.114f, -0.020f, 0.016f, -0.072f, -0.044f, 0.088f, 0.0035f);
            b.Cylinder('z', -0.068f, -0.046f, 0.094f, -0.008f, 0.010f, 0.008f, 8);
            if (withHeadband)
            {
                const int segs = 9;
                for (int i = 0; i < segs; i++)
                {
                    float a0 = Pi * i / segs, a1 = Pi * (i + 1) / segs;
                    b.Strut((float)Math.Cos(a0) * 0.110f, 0.010f + (float)Math.Sin(a0) * 0.106f, -0.004f,
                            (float)Math.Cos(a1) * 0.110f, 0.010f + (float)Math.Sin(a1) * 0.106f, -0.004f, 0.007f);
                }
            }
            return b.Build();
        }

        public static ProceduralMeshData FaceGear(int style)
        {
            var b = new Builder();
            if (style == 0)
            {
                // Balaclava wrapping lower face & neck
                b.BevelBox(0f, -0.056f, 0.034f, 0.074f, 0.032f, 0.062f, 0.012f);
            }
            else if (style == 1)
            {
                // Contoured mesh half-mask
                b.BevelBox(0f, -0.052f, 0.076f, 0.064f, 0.030f, 0.028f, 0.010f, 0f, 0.14f);
                b.Box(-0.066f, -0.048f, 0.052f, 0.010f, 0.022f, 0.028f, -0.45f);
                b.Box(0.066f, -0.048f, 0.052f, 0.010f, 0.022f, 0.028f, 0.45f);
            }
            else
            {
                // Tactical respirator + twin angled filter canisters
                b.BevelBox(0f, -0.048f, 0.088f, 0.052f, 0.032f, 0.026f, 0.009f, 0f, 0.10f);
                b.Cylinder('z', -0.052f, -0.056f, 0.108f, -0.014f, 0.020f, 0.024f, 12, -0.35f);
                b.Cylinder('z', 0.052f, -0.056f, 0.108f, -0.014f, 0.020f, 0.024f, 12, 0.35f);
            }
            return b.Build();
        }

        /// <summary>Plate carrier / vest body (styles 0..3) centered at (0, 0.01, 0) with front face around +fz.</summary>
        public static ProceduralMeshData VestBody(int style, float fz)
        {
            var b = new Builder();
            float w = 0.158f + style * 0.014f;
            float h = style == 0 ? 0.095f : (0.155f + style * 0.012f);
            if (style == 0)
            {
                b.BevelBox(0f, -0.04f, fz - 0.008f, 0.152f, 0.075f, 0.022f, 0.006f);
            }
            else
            {
                // Sculpted SAPI swimmer-cut front and back plates
                float[] px = { -w, w, w, w * 0.62f, -w * 0.62f, -w };
                float[] py = { -h, -h, h * 0.38f, h, h, h * 0.38f };
                // Extrude along Z by rotating ProfileX-style via horizontal slabs + beveled face
                b.BevelBox(0f, 0.005f, fz - 0.014f, w, h * 0.88f, 0.024f, 0.008f);
                b.BevelBox(0f, h * 0.68f, fz - 0.014f, w * 0.72f, h * 0.32f, 0.022f, 0.007f);
                b.BevelBox(0f, 0.005f, -(fz - 0.014f), w, h * 0.88f, 0.022f, 0.008f);
                b.BevelBox(0f, h * 0.68f, -(fz - 0.014f), w * 0.72f, h * 0.32f, 0.020f, 0.007f);
                // Side cummerbunds with MOLLE ribs
                for (int side = -1; side <= 1; side += 2)
                {
                    b.BevelBox(side * (w + 0.006f), -0.03f, 0f, 0.017f, 0.080f, fz * 0.86f, 0.005f);
                    for (int row = -1; row <= 1; row++)
                        b.Box(side * (w + 0.022f), -0.03f + row * 0.042f, 0f, 0.004f, 0.008f, fz * 0.80f);
                }
            }
            if (style >= 2)
            {
                b.BevelBox(0f, -0.20f, fz + 0.006f, 0.092f, 0.068f, 0.014f, 0.006f, 0f, 0.14f);
            }
            if (style >= 3)
            {
                for (int side = -1; side <= 1; side += 2)
                    b.BevelBox(side * 0.225f, 0.12f, 0f, 0.048f, 0.068f, 0.078f, 0.010f, 0f, 0f);
                // Armored neck collar
                b.Frustum('y', 0f, 0.185f, 0f, 0f, 0.048f, 0.116f, 0.104f, 14);
            }
            return b.Build();
        }

        public static ProceduralMeshData VestShoulderStraps(int style, float fz)
        {
            var b = new Builder();
            float h = 0.155f + style * 0.012f;
            for (int side = -1; side <= 1; side += 2)
            {
                b.BevelBox(side * 0.115f, h + 0.012f, 0f, 0.035f, 0.013f, fz * 0.78f, 0.004f);
                // Quick-release shoulder pad loop
                b.Box(side * 0.115f, h + 0.024f, fz * 0.35f, 0.022f, 0.005f, 0.024f);
            }
            return b.Build();
        }

        public static ProceduralMeshData VestPouches(int preset, float fz)
        {
            var b = new Builder();
            if (preset == 3)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    b.BevelBox(side * 0.088f, -0.080f, fz + 0.034f, 0.059f, 0.062f, 0.035f, 0.007f);
                    b.Box(side * 0.088f, -0.032f, fz + 0.040f, 0.054f, 0.016f, 0.032f); // flap lid
                }
            }
            else
            {
                int count = preset == 1 ? 4 : (preset == 2 ? 2 : 3);
                float spacing = count == 4 ? 0.064f : 0.074f;
                float startX = -(count - 1) * spacing * 0.5f;
                float hw = preset == 2 ? 0.031f : 0.026f;
                float hh = preset == 1 ? 0.066f : 0.058f;
                float hd = preset == 1 ? 0.024f : 0.018f;
                for (int m = 0; m < count; m++)
                {
                    float mx = startX + m * spacing;
                    b.BevelBox(mx, -0.082f, fz + 0.024f, hw, hh, hd, 0.004f);
                    b.Box(mx, -0.082f + hh * 0.72f, fz + 0.028f + hd, hw * 0.85f, 0.011f, 0.005f); // retention tab
                }
            }
            return b.Build();
        }

        public static ProceduralMeshData ChestRadio(float fz)
        {
            var b = new Builder();
            b.BevelBox(-0.138f, 0.045f, fz + 0.026f, 0.027f, 0.064f, 0.019f, 0.004f);
            // Rotary knobs on top
            b.Cylinder('y', -0.148f, 0.112f, fz + 0.026f, 0f, 0.016f, 0.007f, 8);
            b.Cylinder('y', -0.128f, 0.112f, fz + 0.026f, 0f, 0.012f, 0.006f, 8);
            // Tapered whip antenna
            b.Frustum('y', -0.146f, 0.112f, fz + 0.024f, 0f, 0.215f, 0.0055f, 0.0025f, 8, 0f, 0f);
            return b.Build();
        }

        public static ProceduralMeshData BackpackShell(int style, float fz)
        {
            var b = new Builder();
            float bz = -(fz + 0.068f);
            // Contoured main rucksack body with bevels & top flap
            b.BevelBox(0f, 0.005f, bz, 0.142f, 0.172f, 0.068f, 0.018f);
            b.BevelBox(0f, 0.155f, bz - 0.006f, 0.132f, 0.032f, 0.064f, 0.010f);
            if (style == 3)
            {
                // Twin EW whip antennas
                b.Frustum('y', -0.085f, 0.175f, bz, 0f, 0.30f, 0.007f, 0.003f, 8);
                b.Frustum('y', 0.085f, 0.175f, bz, 0f, 0.26f, 0.007f, 0.003f, 8);
            }
            return b.Build();
        }

        public static ProceduralMeshData BackpackPocket(float fz)
        {
            var b = new Builder();
            float bz = -(fz + 0.068f);
            b.BevelBox(0f, -0.060f, bz - 0.074f, 0.110f, 0.085f, 0.022f, 0.009f);
            // Compression straps
            b.Box(-0.075f, 0.015f, bz - 0.072f, 0.010f, 0.155f, 0.006f);
            b.Box(0.075f, 0.015f, bz - 0.072f, 0.010f, 0.155f, 0.006f);
            return b.Build();
        }

        public static ProceduralMeshData WarBelt(int style)
        {
            var b = new Builder();
            float hw = style == 0 ? 0.188f : 0.178f;
            float hh = style == 0 ? 0.032f : 0.023f;
            b.BevelBox(0f, 0.055f, 0f, hw, hh, 0.123f, 0.006f);
            // Front quick-release Cobra buckle
            b.BevelBox(0f, 0.055f, 0.128f, 0.028f, hh * 0.85f, 0.008f, 0.002f);
            return b.Build();
        }

        public static ProceduralMeshData BeltHolster()
        {
            var b = new Builder();
            b.BevelBox(0.198f, -0.025f, 0.015f, 0.027f, 0.074f, 0.044f, 0.006f, 0f, 0.07f, -0.10f);
            b.Box(0.196f, 0.052f, 0.010f, 0.022f, 0.016f, 0.012f); // thumb strap
            return b.Build();
        }

        public static ProceduralMeshData BeltGrenadeBodies(int count)
        {
            var b = new Builder();
            int n = Math.Max(0, Math.Min(4, count));
            for (int g = 0; g < n; g++)
            {
                float gx = -0.135f + g * 0.09f;
                b.EllipsoidDome(gx, 0.048f, 0.138f, 0.025f, 0.033f, 0.025f, 0f, Pi, 5, 10);
            }
            return b.Build();
        }

        public static ProceduralMeshData BeltGrenadeFuzes(int count)
        {
            var b = new Builder();
            int n = Math.Max(0, Math.Min(4, count));
            for (int g = 0; g < n; g++)
            {
                float gx = -0.135f + g * 0.09f;
                b.Cylinder('y', gx, 0.088f, 0.138f, -0.010f, 0.012f, 0.008f, 8);
                b.Box(gx + 0.012f, 0.072f, 0.138f, 0.003f, 0.022f, 0.006f, 0f, 0f, -0.22f); // safety spoon
            }
            return b.Build();
        }

        // ==================== 2. MAP PROPS (LOCAL +X FRONT, MATCHING TestRoomBuilder.MapProps) ====================

        public static ProceduralMeshData MapTruckBody()
        {
            var b = new Builder();
            // Hood, cab, side doors & flatbed cargo walls (local +X front, footprint 5.6 x 2.28m)
            b.BevelBox(2.15f, 1.08f, 0f, 0.64f, 0.39f, 0.94f, 0.06f);
            b.BevelBox(1.05f, 1.40f, 0f, 0.68f, 0.74f, 1.08f, 0.07f);
            b.Box(1.74f, 2.12f, 0f, 0.14f, 0.04f, 1.04f); // cab visor
            for (int s = -1; s <= 1; s += 2)
            {
                b.BevelBox(2.05f, 1.02f, s * 0.98f, 0.52f, 0.06f, 0.18f, 0.02f); // flared fenders
                b.Box(-1.18f, 1.04f, s * 1.10f, 1.58f, 0.34f, 0.06f);           // sideboards
                for (int r = 0; r < 5; r++)
                    b.Box(-2.55f + r * 0.68f, 1.04f, s * 1.17f, 0.04f, 0.34f, 0.025f);
            }
            b.Box(-1.18f, 0.90f, 0f, 1.58f, 0.16f, 1.12f); // bed floor
            b.Box(-2.72f, 1.04f, 0f, 0.06f, 0.34f, 1.12f); // tailgate
            return b.Build();
        }

        public static ProceduralMeshData MapTruckDarkMetal()
        {
            var b = new Builder();
            b.Box(0f, 0.56f, 0f, 2.75f, 0.12f, 0.96f);     // chassis
            b.BevelBox(2.80f, 0.56f, 0f, 0.10f, 0.14f, 1.14f, 0.02f); // front bumper
            b.Box(-2.78f, 0.54f, 0f, 0.09f, 0.12f, 1.10f); // rear bumper
            b.Box(2.79f, 1.08f, 0f, 0.03f, 0.24f, 0.62f);  // grille
            for (int i = -2; i <= 2; i++) b.Box(2.83f, 1.08f, i * 0.12f, 0.02f, 0.22f, 0.02f);
            // 6 round off-road wheels (axle along Z)
            float[] wx = { 1.85f, -0.85f, -2.05f };
            for (int i = 0; i < wx.Length; i++)
                for (int s = -1; s <= 1; s += 2)
                {
                    b.Cylinder('z', wx[i], 0.44f, s * 1.02f, -0.17f, 0.17f, 0.44f, 14);
                    b.Cylinder('z', wx[i], 0.44f, s * 1.02f, -0.20f, 0.20f, 0.22f, 10);
                }
            return b.Build();
        }

        public static ProceduralMeshData MapTruckGlass()
        {
            var b = new Builder();
            b.Box(1.74f, 1.66f, 0f, 0.04f, 0.28f, 0.96f);
            b.Box(1.10f, 1.66f, 1.09f, 0.47f, 0.26f, 0.03f);
            b.Box(1.10f, 1.66f, -1.09f, 0.47f, 0.26f, 0.03f);
            return b.Build();
        }

        public static ProceduralMeshData MapTruckCanopy()
        {
            var b = new Builder();
            // Arched canvas troop canopy with 5 hoop ribs
            b.BevelBox(-1.18f, 1.80f, 0f, 1.56f, 0.54f, 1.11f, 0.18f);
            for (int i = 0; i < 5; i++)
                b.BevelBox(-2.50f + i * 0.66f, 1.82f, 0f, 0.05f, 0.56f, 1.13f, 0.18f);
            return b.Build();
        }

        public static ProceduralMeshData MapPickupBody()
        {
            var b = new Builder();
            b.BevelBox(0f, 0.70f, 0f, 2.24f, 0.31f, 0.96f, 0.06f);
            b.BevelBox(0.24f, 1.32f, 0f, 0.84f, 0.37f, 0.90f, 0.08f);
            b.Box(-2.22f, 0.68f, 0f, 0.05f, 0.28f, 0.94f);
            return b.Build();
        }

        public static ProceduralMeshData MapPickupDarkMetal()
        {
            var b = new Builder();
            b.Box(-1.40f, 0.80f, 0f, 0.78f, 0.07f, 0.86f); // bed liner
            b.BevelBox(2.26f, 0.46f, 0f, 0.09f, 0.12f, 0.98f, 0.02f); // front bumper
            b.Box(-2.26f, 0.46f, 0f, 0.08f, 0.10f, 0.96f); // rear bumper
            b.Box(2.25f, 0.76f, 0f, 0.03f, 0.16f, 0.52f);  // grille
            float[] wx = { 1.35f, -1.35f };
            for (int i = 0; i < wx.Length; i++)
                for (int s = -1; s <= 1; s += 2)
                {
                    b.Cylinder('z', wx[i], 0.36f, s * 0.90f, -0.14f, 0.14f, 0.36f, 12);
                    b.Cylinder('z', wx[i], 0.36f, s * 0.90f, -0.16f, 0.16f, 0.19f, 8);
                }
            return b.Build();
        }

        public static ProceduralMeshData MapPickupGlass()
        {
            var b = new Builder();
            b.Box(1.08f, 1.34f, 0f, 0.04f, 0.25f, 0.81f, 0f, 0f, 0.16f);
            b.Box(-0.59f, 1.34f, 0f, 0.04f, 0.24f, 0.81f);
            b.Box(0.24f, 1.34f, 0.91f, 0.62f, 0.23f, 0.03f);
            b.Box(0.24f, 1.34f, -0.91f, 0.62f, 0.23f, 0.03f);
            return b.Build();
        }

        /// <summary>Unit-sized corrugated shipping container (1x1x1 centered at origin with y in [0,1]).</summary>
        public static ProceduralMeshData UnitContainerBody()
        {
            var b = new Builder();
            b.Box(0f, 0.5f, 0f, 0.495f, 0.485f, 0.485f);
            // Vertical corrugation ribs on both long Z-facing sides
            for (int i = 0; i < 11; i++)
            {
                float x = -0.42f + i * 0.084f;
                b.Box(x, 0.5f, 0.496f, 0.018f, 0.44f, 0.010f);
                b.Box(x, 0.5f, -0.496f, 0.018f, 0.44f, 0.010f);
            }
            return b.Build();
        }

        public static ProceduralMeshData UnitContainerTrim()
        {
            var b = new Builder();
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    b.Box(sx * 0.488f, 0.5f, sz * 0.488f, 0.018f, 0.505f, 0.022f);
            b.Box(0f, 0.99f, 0f, 0.508f, 0.018f, 0.508f);
            b.Box(0f, 0.015f, 0f, 0.508f, 0.018f, 0.508f);
            // Door seam + 2 vertical locking rods on +X face
            b.Box(0.504f, 0.5f, 0f, 0.008f, 0.46f, 0.012f);
            b.Box(0.508f, 0.5f, -0.14f, 0.009f, 0.42f, 0.010f);
            b.Box(0.508f, 0.5f, 0.14f, 0.009f, 0.42f, 0.010f);
            return b.Build();
        }

        public static ProceduralMeshData MapTreeTrunk()
        {
            var b = new Builder();
            // Tapered 8-sided trunk with root flare + 2 upper angled boughs
            b.Frustum('y', 0f, 0f, 0f, 0f, 0.55f, 0.28f, 0.18f, 8);
            b.Frustum('y', 0f, 0.55f, 0f, 0f, 2.35f, 0.18f, 0.11f, 8);
            b.Strut(0f, 1.95f, 0f, 0.65f, 2.75f, 0.35f, 0.07f);
            b.Strut(0f, 2.15f, 0f, -0.58f, 2.95f, -0.40f, 0.065f);
            return b.Build();
        }

        public static ProceduralMeshData MapTreeCanopy()
        {
            var b = new Builder();
            b.FoliageBlob(0f, 2.85f, 0f, 1.38f, 0.85f, 1.32f, 4, 9, 11);
            b.FoliageBlob(0.45f, 3.45f, -0.25f, 1.05f, 0.72f, 1.00f, 4, 8, 29);
            b.FoliageBlob(-0.42f, 3.30f, 0.35f, 0.92f, 0.65f, 0.92f, 4, 8, 47);
            b.FoliageBlob(-0.08f, 4.18f, 0.05f, 0.82f, 0.64f, 0.80f, 3, 7, 73);
            return b.Build();
        }

        public static ProceduralMeshData MapBushPrimary()
        {
            var b = new Builder();
            b.FoliageBlob(0f, 0.42f, 0f, 0.72f, 0.48f, 0.66f, 3, 8, 17);
            b.FoliageBlob(-0.42f, 0.30f, -0.24f, 0.46f, 0.35f, 0.48f, 3, 7, 31);
            return b.Build();
        }

        public static ProceduralMeshData MapBushAccent()
        {
            var b = new Builder();
            b.FoliageBlob(0.44f, 0.34f, 0.28f, 0.48f, 0.36f, 0.46f, 3, 7, 53);
            return b.Build();
        }

        /// <summary>Unit-scaled New Jersey concrete barrier (1x1x1, base at y=0, profile extruded along X).</summary>
        public static ProceduralMeshData UnitJerseyBarrier()
        {
            var b = new Builder();
            float[] pz = { -0.50f, 0.50f, 0.50f, 0.26f, 0.17f, -0.17f, -0.26f, -0.50f };
            float[] py = { 0f, 0f, 0.14f, 0.34f, 1.0f, 1.0f, 0.34f, 0.14f };
            b.ProfileX(0f, 0f, 0f, pz, py, 0.50f);
            return b.Build();
        }

        /// <summary>Unit-scaled staggered 4-course sandbag wall (1x1x1, base at y=0).</summary>
        public static ProceduralMeshData UnitSandbagWall()
        {
            var b = new Builder();
            const int rows = 4;
            for (int r = 0; r < rows; r++)
            {
                float y = (r + 0.5f) / rows;
                int bags = (r & 1) == 0 ? 3 : 2;
                float bw = 1f / (bags + 0.15f);
                float startX = -0.5f + bw * 0.55f;
                float scaleZ = 0.48f - r * 0.04f;
                for (int i = 0; i < bags; i++)
                {
                    float x = bags == 1 ? 0f : (startX + i * ((1f - bw * 1.1f) / Math.Max(1, bags - 1)));
                    b.BevelBox(x, y, 0f, bw * 0.54f, 0.135f, scaleZ, 0.055f);
                }
            }
            return b.Build();
        }

        public static ProceduralMeshData MapStreetLampPole()
        {
            var b = new Builder();
            b.Frustum('y', 0f, 0f, 0f, 0f, 0.44f, 0.24f, 0.17f, 8);
            b.Frustum('y', 0f, 0.44f, 0f, 0f, 4.95f, 0.10f, 0.065f, 10);
            // Curved gooseneck arm extending along +X
            b.Strut(0f, 4.90f, 0f, 0.72f, 5.18f, 0f, 0.055f);
            b.Strut(0.72f, 5.18f, 0f, 1.32f, 5.06f, 0f, 0.050f);
            b.BevelBox(1.36f, 5.02f, 0f, 0.24f, 0.07f, 0.16f, 0.02f);
            return b.Build();
        }

        public static ProceduralMeshData MapStreetLampGlow()
        {
            var b = new Builder();
            b.Box(1.36f, 4.94f, 0f, 0.18f, 0.025f, 0.12f);
            return b.Build();
        }

        // ==================== 3. LOOSE DYNAMIC PROPS (UNIT 1x1x1 CENTERED AT ORIGIN) ====================

        public static ProceduralMeshData LooseCrate()
        {
            var b = new Builder();
            // Recessed wooden core shows through narrow seams between face boards.
            b.Box(0f, 0f, 0f, 0.405f, 0.405f, 0.405f);
            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = -1; i <= 1; i++)
                {
                    float u = i * 0.244f;
                    float face = side * 0.421f;
                    b.Box(u, 0f, face, 0.116f, 0.36f, 0.018f);
                    b.Box(face, 0f, u, 0.018f, 0.36f, 0.116f);
                    b.Box(u, face, 0f, 0.116f, 0.018f, 0.36f);
                }
            }

            // Four continuous rails include the corners. The other rails
            // terminate against their inner faces instead of overlapping.
            for (int sy = -1; sy <= 1; sy += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    b.Box(0f, sy * 0.44f, sz * 0.44f, 0.50f, 0.06f, 0.06f);
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    b.Box(sx * 0.44f, 0f, sz * 0.44f, 0.06f, 0.38f, 0.06f);
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                    b.Box(sx * 0.44f, sy * 0.44f, 0f, 0.06f, 0.06f, 0.38f);
            return b.Build();
        }

        public static ProceduralMeshData LooseCanister()
        {
            var b = new Builder();
            // Shallow cosmetic side relief retains the original +/-0.40 face envelope.
            b.BevelBox(0f, -0.04f, 0f, 0.44f, 0.42f, 0.39f, 0.07f);
            for (int side = -1; side <= 1; side += 2)
                b.Box(0f, -0.065f, side * 0.394f, 0.29f, 0.25f, 0.006f);

            // Three distinct carry-handle rails; narrower supports prevent
            // coplanar side faces at the connections and expose clean silhouettes.
            for (int i = -1; i <= 1; i++)
            {
                float z = 0.14f + i * 0.12f;
                b.Box(0f, 0.447f, z, 0.34f, 0.043f, 0.042f);
                b.Box(-0.28f, 0.38f, z, 0.048f, 0.04f, 0.034f);
                b.Box(0.28f, 0.38f, z, 0.048f, 0.04f, 0.034f);
            }
            // Retain the existing spout artwork and silhouette.
            b.Cylinder('y', 0.22f, 0.42f, -0.18f, -0.06f, 0.12f, 0.10f, 8, 0f, -0.35f);
            return b.Build();
        }

        public static ProceduralMeshData LooseBarrel()
        {
            var b = new Builder();
            // Continuous 24-sided exterior: rims and hoops are part of the
            // profile instead of overlapping capped cylinders. Only the two
            // outer end caps are drawn; sloping shoulders catch light cleanly.
            var profile = new (float y, float radius)[]
            {
                (-1.00f, 0.50f), (-0.96f, 0.50f), (-0.90f, 0.47f),
                (-0.34f, 0.47f), (-0.32f, 0.505f), (-0.26f, 0.505f), (-0.24f, 0.47f),
                ( 0.24f, 0.47f), ( 0.26f, 0.505f), ( 0.32f, 0.505f), ( 0.34f, 0.47f),
                ( 0.90f, 0.47f), ( 0.96f, 0.50f), ( 1.00f, 0.50f)
            };
            for (int i = 0; i < profile.Length - 1; i++)
            {
                b.Frustum('y', 0f, 0f, 0f, profile[i].y, profile[i + 1].y,
                    profile[i].radius, profile[i + 1].radius, 24,
                    capA: i == 0, capB: i == profile.Length - 2);
            }

            // Embed the existing decorative caps very slightly to avoid
            // coplanar contact with the top disc; top extents stay unchanged.
            b.Cylinder('y', -0.22f, 1.0f, 0f, -0.002f, 0.07f, 0.065f, 8);
            b.Cylinder('y', 0.22f, 1.0f, 0f, -0.002f, 0.045f, 0.04f, 8);
            return b.Build();
        }

        // ==================== 4. AIR SUPPORT (MI-24P HIND + MISSILES) ====================

        public static ProceduralMeshData Mi24Hull()
        {
            var b = new Builder();
            // Main armored fuselage with tapered nose
            b.BevelBox(0f, 0f, 0.1f, 0.95f, 0.90f, 3.65f, 0.22f);
            b.Frustum('z', 0f, -0.15f, 3.70f, 0f, 1.95f, 0.85f, 0.38f, 10);
            // Twin TV3-117 engine nacelles on upper deck
            for (int side = -1; side <= 1; side += 2)
                b.BevelBox(side * 0.68f, 0.72f, 0.85f, 0.36f, 0.42f, 1.95f, 0.12f);
            // Tapered tail boom
            b.Frustum('z', 0f, 0.25f, -3.50f, 0f, -5.20f, 0.56f, 0.24f, 10);
            // Swept vertical tail fin
            b.Box(0f, 1.15f, -8.35f, 0.16f, 1.10f, 0.68f, 0f, -0.30f);
            // Horizontal tailplane stabilizers
            b.Box(0f, 0.16f, -7.65f, 1.55f, 0.09f, 0.36f);
            // Stub wings with characteristic anhedral droop
            for (int side = -1; side <= 1; side += 2)
            {
                b.BevelBox(side * 1.95f, -0.12f, 0.40f, 1.25f, 0.14f, 0.70f, 0.05f, -side * 0.08f, 0f);
                b.Box(side * 3.15f, -0.26f, 0.30f, 0.35f, 0.08f, 0.52f, -side * 0.12f, 0f, -side * 0.30f);
            }
            return b.Build();
        }

        public static ProceduralMeshData Mi24Canopy()
        {
            var b = new Builder();
            // Stepped double-bubble tandem cockpit canopies (gunner front + pilot rear elevated)
            b.EllipsoidDome(0f, 0.30f, 3.65f, 0.54f, 0.44f, 0.92f, 0f, Pi * 0.52f, 4, 10);
            b.EllipsoidDome(0f, 0.68f, 2.35f, 0.58f, 0.52f, 1.05f, 0f, Pi * 0.52f, 4, 10);
            return b.Build();
        }

        public static ProceduralMeshData Mi24DarkParts()
        {
            var b = new Builder();
            // Engine intakes & exhaust nozzles
            for (int side = -1; side <= 1; side += 2)
            {
                b.Cylinder('z', side * 0.68f, 0.76f, 2.75f, 0f, 0.30f, 0.28f, 10);
                b.Cylinder('z', side * 0.92f, 0.68f, -0.78f, 0f, 0.45f, 0.22f, 10);
                // Wing weapon pylons
                b.Box(side * 2.15f, -0.45f, 0.45f, 0.09f, 0.24f, 0.52f);
                b.Box(side * 2.85f, -0.45f, 0.38f, 0.08f, 0.22f, 0.46f);
            }
            // Chin EO sensor pod + side-mounted twin 30mm GSh-30K cannon pack
            b.Cylinder('z', 0f, -0.58f, 4.10f, -0.35f, 0.35f, 0.24f, 10);
            b.Cylinder('z', 0.88f, -0.35f, 2.15f, -0.95f, 1.35f, 0.07f, 8);
            b.Cylinder('z', 0.88f, -0.48f, 2.15f, -0.95f, 1.35f, 0.07f, 8);
            // Main & tail rotor mast shafts
            b.Cylinder('y', 0f, 0.88f, 0.40f, 0f, 0.50f, 0.16f, 10);
            b.Cylinder('x', 0.32f, 0.45f, -8.2f, -0.14f, 0.14f, 0.11f, 8);
            return b.Build();
        }

        public static ProceduralMeshData Mi24Pods()
        {
            var b = new Builder();
            for (int side = -1; side <= 1; side += 2)
            {
                // UB-32 rocket pods on inner pylons + ATGM rails on outer pylons
                b.Cylinder('z', side * 2.15f, -0.78f, 0.48f, -0.72f, 0.72f, 0.24f, 12);
                b.Frustum('z', side * 2.15f, -0.78f, 1.20f, 0f, 0.24f, 0.24f, 0.06f, 10);
                b.Cylinder('z', side * 2.85f, -0.72f, 0.38f, -0.68f, 0.68f, 0.09f, 8);
            }
            return b.Build();
        }

        public static ProceduralMeshData Mi24MainRotor()
        {
            var b = new Builder();
            b.Cylinder('y', 0f, 0f, 0f, -0.10f, 0.14f, 0.36f, 12);
            // 5-blade swept rotor (authentic Mi-24 Hind silhouette)
            for (int i = 0; i < 5; i++)
            {
                float ang = TwoPi * i / 5f;
                float bx = (float)Math.Sin(ang) * 3.10f;
                float bz = (float)Math.Cos(ang) * 3.10f;
                b.Box(bx, 0.02f, bz, 0.16f, 0.035f, 2.95f, ang);
            }
            return b.Build();
        }

        public static ProceduralMeshData Mi24TailRotor()
        {
            var b = new Builder();
            b.Cylinder('x', 0f, 0f, 0f, -0.06f, 0.06f, 0.14f, 10);
            for (int i = 0; i < 3; i++)
            {
                float ang = TwoPi * i / 3f;
                b.Box(0f, (float)Math.Cos(ang) * 0.62f, (float)Math.Sin(ang) * 0.62f, 0.03f, 0.58f, 0.10f, 0f, -ang);
            }
            return b.Build();
        }

        /// <summary>Sculpted MANPADS / ATGM missile body along +Z.</summary>
        public static ProceduralMeshData MissileBody(float length = 1.65f, float radius = 0.072f)
        {
            var b = new Builder();
            float half = length * 0.5f;
            b.Cylinder('z', 0f, 0f, 0f, -half, half * 0.72f, radius, 12);
            b.Frustum('z', 0f, 0f, half * 0.72f, 0f, half * 0.28f, radius, radius * 0.25f, 12);
            b.Frustum('z', 0f, 0f, -half, -0.08f, 0f, radius * 0.72f, radius, 10);
            return b.Build();
        }

        public static ProceduralMeshData MissileFins(float length = 1.65f, float radius = 0.072f)
        {
            var b = new Builder();
            float half = length * 0.5f;
            // Seeker dome + 4 front control fins + 4 rear stabilizer fins
            b.EllipsoidDome(0f, 0f, half, radius * 0.45f, radius * 0.45f, radius * 0.60f, 0f, Pi, 4, 8);
            float fz = half * 0.42f, rz = -half * 0.78f;
            float fs = radius * 2.1f, rs = radius * 3.1f;
            b.Box(0f, 0f, fz, fs, 0.012f, 0.08f);
            b.Box(0f, 0f, fz, 0.012f, fs, 0.08f);
            b.Box(0f, 0f, rz, rs, 0.014f, 0.14f);
            b.Box(0f, 0f, rz, 0.014f, rs, 0.14f);
            return b.Build();
        }

        // ==================== 5. AIRDROP SUPPLY CRATE & PARACHUTE ====================

        public static ProceduralMeshData AirdropCrate()
        {
            var b = new Builder();
            b.BevelBox(0f, 0f, 0f, 0.58f, 0.42f, 0.48f, 0.04f);
            // Pallet runners underneath
            b.Box(0f, -0.45f, -0.34f, 0.58f, 0.04f, 0.08f);
            b.Box(0f, -0.45f, 0f, 0.58f, 0.04f, 0.08f);
            b.Box(0f, -0.45f, 0.34f, 0.58f, 0.04f, 0.08f);
            // Cargo hold-down straps across top
            b.Box(-0.34f, 0.02f, 0f, 0.04f, 0.44f, 0.50f);
            b.Box(0.34f, 0.02f, 0f, 0.04f, 0.44f, 0.50f);
            return b.Build();
        }

        public static ProceduralMeshData ParachuteCanopy()
        {
            var b = new Builder();
            // Ribbed hemispherical canopy with apex vent + 8 shroud lines reaching down to crate (-3.1m)
            b.EllipsoidDome(0f, 0f, 0f, 1.95f, 1.10f, 1.95f, Pi * 0.09f, Pi * 0.52f, 5, 14, 0f, TwoPi, true, false);
            for (int i = 0; i < 8; i++)
            {
                float ang = TwoPi * i / 8f;
                float rx = (float)Math.Cos(ang) * 1.88f;
                float rz = (float)Math.Sin(ang) * 1.88f;
                float cx = (float)Math.Cos(ang) * 0.42f;
                float cz = (float)Math.Sin(ang) * 0.42f;
                b.Strut(rx, -0.04f, rz, cx, -3.05f, cz, 0.016f);
            }
            return b.Build();
        }

        // ==================== 6. BALLISTIC SHIELD VANT-VM ====================

        public static ProceduralMeshData VantShieldBody()
        {
            var b = new Builder();
            // Lower armored plate + side bevels + bottom apron (viewport slit at y=[-0.03, +0.13] stays open!)
            b.BevelBox(0f, -0.34f, 0f, 0.34f, 0.31f, 0.024f, 0.010f);
            b.BevelBox(0f, 0.24f, 0f, 0.34f, 0.11f, 0.024f, 0.010f);
            b.Box(-0.27f, 0.05f, 0f, 0.07f, 0.09f, 0.024f);
            b.Box(0.27f, 0.05f, 0f, 0.07f, 0.09f, 0.024f);
            // Viewport reinforced frame lip
            b.Box(0f, -0.035f, 0.020f, 0.22f, 0.018f, 0.014f);
            b.Box(0f, 0.135f, 0.020f, 0.22f, 0.018f, 0.014f);
            // Tactical strobe housing + handle bar
            b.Cylinder('z', 0.22f, 0.24f, 0.04f, -0.02f, 0.05f, 0.032f, 10);
            b.Box(0f, -0.22f, -0.08f, 0.22f, 0.018f, 0.018f);
            return b.Build();
        }

        // ==================== 7. MINES (TM-62M, MON-50, PMN-2) ====================

        public static ProceduralMeshData MineTm62Body()
        {
            var b = new Builder();
            b.Cylinder('y', 0f, 0f, 0f, 0f, 0.098f, 0.185f, 16);
            b.Frustum('y', 0f, 0.098f, 0f, 0f, 0.020f, 0.185f, 0.155f, 16);
            b.Box(0.18f, 0.05f, 0f, 0.025f, 0.018f, 0.055f); // carry handle
            return b.Build();
        }

        public static ProceduralMeshData MineTm62Fuze()
        {
            var b = new Builder();
            b.Cylinder('y', 0f, 0.118f, 0f, 0f, 0.026f, 0.058f, 12);
            b.Cylinder('y', 0f, 0.144f, 0f, 0f, 0.016f, 0.030f, 10);
            return b.Build();
        }

        public static ProceduralMeshData MineMon50Body()
        {
            var b = new Builder();
            // Curved convex directional casing (3 angled segments)
            b.BevelBox(0f, 0.16f, 0.012f, 0.055f, 0.072f, 0.030f, 0.008f);
            b.BevelBox(-0.085f, 0.16f, 0.002f, 0.050f, 0.072f, 0.028f, 0.008f, -0.20f);
            b.BevelBox(0.085f, 0.16f, 0.002f, 0.050f, 0.072f, 0.028f, 0.008f, 0.20f);
            // Peep sight on top
            b.Box(0f, 0.242f, 0.012f, 0.018f, 0.012f, 0.012f);
            return b.Build();
        }

        public static ProceduralMeshData MineMon50Legs()
        {
            var b = new Builder();
            // Twin scissor legs
            b.Strut(-0.09f, 0.10f, 0f, -0.11f, 0f, 0.06f, 0.010f);
            b.Strut(-0.09f, 0.10f, 0f, -0.07f, 0f, -0.06f, 0.010f);
            b.Strut(0.09f, 0.10f, 0f, 0.11f, 0f, 0.06f, 0.010f);
            b.Strut(0.09f, 0.10f, 0f, 0.07f, 0f, -0.06f, 0.010f);
            // Twin fuze wells on top
            b.Cylinder('y', -0.065f, 0.232f, 0.005f, 0f, 0.024f, 0.014f, 8);
            b.Cylinder('y', 0.065f, 0.232f, 0.005f, 0f, 0.024f, 0.014f, 8);
            return b.Build();
        }

        public static ProceduralMeshData MinePmn2Body()
        {
            var b = new Builder();
            b.Cylinder('y', 0f, 0f, 0f, 0f, 0.058f, 0.076f, 12);
            b.Box(0.076f, 0.030f, 0f, 0.018f, 0.016f, 0.022f); // fuze arm lug
            return b.Build();
        }

        public static ProceduralMeshData MinePmn2Cap()
        {
            var b = new Builder();
            // Cruciform X pressure spider cap
            b.Box(0f, 0.066f, 0f, 0.060f, 0.009f, 0.016f, 0.785f);
            b.Box(0f, 0.066f, 0f, 0.060f, 0.009f, 0.016f, -0.785f);
            return b.Build();
        }

        // ==================== 8. FIELD EQUIPMENT (8 DEPLOYABLES) ====================

        public static ProceduralMeshData EquipBarbedWire()
        {
            var b = new Builder();
            // Concertina coil rings along X with X-frame steel pickets
            for (int r = 0; r < 7; r++)
            {
                float x = -0.85f + r * 0.28f;
                for (int s = 0; s < 8; s++)
                {
                    float a0 = TwoPi * s / 8f, a1 = TwoPi * (s + 1) / 8f;
                    b.Strut(x, 0.34f + (float)Math.Cos(a0) * 0.30f, (float)Math.Sin(a0) * 0.30f,
                            x + 0.04f, 0.34f + (float)Math.Cos(a1) * 0.30f, (float)Math.Sin(a1) * 0.30f, 0.014f);
                }
            }
            for (int pIdx = -1; pIdx <= 1; pIdx += 2)
            {
                float px = pIdx * 0.72f;
                b.Strut(px, 0f, -0.34f, px, 0.68f, 0.34f, 0.022f);
                b.Strut(px, 0f, 0.34f, px, 0.68f, -0.34f, 0.022f);
            }
            return b.Build();
        }

        public static ProceduralMeshData EquipAmmoCrate()
        {
            var b = new Builder();
            b.BevelBox(0f, 0.24f, 0f, 0.44f, 0.23f, 0.27f, 0.028f);
            b.Box(0f, 0.48f, 0f, 0.46f, 0.028f, 0.29f); // lid rim
            b.Box(-0.24f, 0.38f, 0.28f, 0.03f, 0.06f, 0.02f); // latches
            b.Box(0.24f, 0.38f, 0.28f, 0.03f, 0.06f, 0.02f);
            b.Box(-0.46f, 0.26f, 0f, 0.025f, 0.03f, 0.11f);   // rope/metal handles
            b.Box(0.46f, 0.26f, 0f, 0.025f, 0.03f, 0.11f);
            return b.Build();
        }

        public static ProceduralMeshData EquipMedkitCase()
        {
            var b = new Builder();
            b.BevelBox(0f, 0.21f, 0f, 0.38f, 0.21f, 0.25f, 0.030f);
            b.Box(0f, 0.44f, 0f, 0.12f, 0.03f, 0.035f); // top carry handle
            b.Box(-0.10f, 0.41f, 0f, 0.02f, 0.03f, 0.03f);
            b.Box(0.10f, 0.41f, 0f, 0.02f, 0.03f, 0.03f);
            return b.Build();
        }

        public static ProceduralMeshData EquipFloodlightStand()
        {
            var b = new Builder();
            // Heavy tripod + telescoping mast + floodlight hood
            for (int i = 0; i < 3; i++)
            {
                float ang = TwoPi * i / 3f;
                b.Strut(0f, 0.55f, 0f, (float)Math.Cos(ang) * 0.52f, 0f, (float)Math.Sin(ang) * 0.52f, 0.026f);
            }
            b.Frustum('y', 0f, 0.42f, 0f, 0f, 1.56f, 0.055f, 0.042f, 10);
            b.BevelBox(0f, 2.04f, 0.06f, 0.24f, 0.16f, 0.12f, 0.025f, 0f, 0.18f);
            return b.Build();
        }

        public static ProceduralMeshData EquipEwJammerBody()
        {
            var b = new Builder();
            b.BevelBox(0f, 0.35f, 0f, 0.34f, 0.35f, 0.28f, 0.03f);
            // Side cooling fins
            for (int i = 0; i < 4; i++)
            {
                float z = -0.18f + i * 0.12f;
                b.Box(-0.36f, 0.35f, z, 0.025f, 0.26f, 0.018f);
                b.Box(0.36f, 0.35f, z, 0.025f, 0.26f, 0.018f);
            }
            return b.Build();
        }

        public static ProceduralMeshData EquipEwAntennas()
        {
            var b = new Builder();
            // 3 omni-directional drone-jamming antennas
            b.Frustum('y', 0f, 0.70f, 0f, 0f, 1.55f, 0.045f, 0.022f, 10);
            b.Frustum('y', -0.20f, 0.70f, -0.10f, 0f, 1.15f, 0.032f, 0.016f, 8);
            b.Frustum('y', 0.20f, 0.70f, -0.10f, 0f, 1.15f, 0.032f, 0.016f, 8);
            return b.Build();
        }

        public static ProceduralMeshData EquipTripodStand(float height = 1.25f)
        {
            var b = new Builder();
            for (int i = 0; i < 3; i++)
            {
                float ang = TwoPi * i / 3f;
                b.Strut(0f, height * 0.52f, 0f, (float)Math.Cos(ang) * 0.54f, 0f, (float)Math.Sin(ang) * 0.54f, 0.030f);
            }
            b.Cylinder('y', 0f, height * 0.48f, 0f, 0f, height * 0.52f, 0.075f, 10);
            return b.Build();
        }

        public static ProceduralMeshData EquipRadarHead()
        {
            var b = new Builder();
            b.BevelBox(0f, 0f, 0f, 0.36f, 0.22f, 0.08f, 0.02f);
            // Phased-array front grid ribs
            b.Box(0f, 0f, 0.086f, 0.31f, 0.014f, 0.010f);
            b.Box(0f, 0.10f, 0.086f, 0.31f, 0.014f, 0.010f);
            b.Box(0f, -0.10f, 0.086f, 0.31f, 0.014f, 0.010f);
            return b.Build();
        }

        public static ProceduralMeshData EquipSentryHead()
        {
            var b = new Builder();
            b.BevelBox(0f, 0f, -0.02f, 0.18f, 0.14f, 0.28f, 0.025f);
            b.BevelBox(-0.22f, -0.02f, -0.02f, 0.08f, 0.12f, 0.15f, 0.018f); // ammo drum box
            b.Box(0.10f, 0.18f, 0.08f, 0.055f, 0.050f, 0.12f);              // optic pod
            return b.Build();
        }

        public static ProceduralMeshData EquipSentryBarrel()
        {
            var b = new Builder();
            b.Cylinder('z', 0f, 0f, 0.22f, 0f, 0.72f, 0.026f, 10);
            b.Cylinder('z', 0f, 0f, 0.22f, 0.02f, 0.34f, 0.038f, 10); // barrel jacket
            b.Cylinder('z', 0f, 0f, 0.94f, 0f, 0.10f, 0.034f, 10);    // flash hider
            return b.Build();
        }
    }
}
