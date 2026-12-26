using System;
using System.Collections.Generic;

namespace DummyWarMod.Simulation
{
    /// <summary>Indexed triangle mesh in flat arrays (xyz positions/normals, uv pairs). No UnityEngine types.</summary>
    public sealed class IndexedMesh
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
            for (int i = 0; i + 2 < Positions.Length; i += 3)
            {
                float x = Positions[i], y = Positions[i + 1], z = Positions[i + 2];
                if (x < minX) minX = x; if (x > maxX) maxX = x;
                if (y < minY) minY = y; if (y > maxY) maxY = y;
                if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
            }
            if (Positions.Length < 3) minX = minY = minZ = maxX = maxY = maxZ = 0f;
        }
    }

    /// <summary>A round running-gear part (road wheel, tyre, sprocket) found in a baked hull mesh.</summary>
    public sealed class WheelCluster
    {
        public float CenterX, CenterY, CenterZ;
        public float Radius;
        public float HalfWidth;
        /// <summary>Triangle indices (into the source mesh) that belong to this wheel.</summary>
        public List<int> Triangles = new List<int>();
    }

    /// <summary>
    /// Load-time geometry work for the DWM2 vehicle models: welds the non-indexed triangle soup,
    /// builds cheaper LOD meshes by vertex clustering and finds wheels so they can be animated.
    /// Everything here runs once per vehicle type, never per frame.
    /// </summary>
    public static class VehicleMeshOptimizer
    {
        private struct WeldKey : IEquatable<WeldKey>
        {
            public int X, Y, Z, Nx, Ny, Nz, U, V;
            public bool Equals(WeldKey o) => X == o.X && Y == o.Y && Z == o.Z && Nx == o.Nx && Ny == o.Ny && Nz == o.Nz && U == o.U && V == o.V;
            public override bool Equals(object obj) => obj is WeldKey k && Equals(k);
            public override int GetHashCode()
            {
                unchecked
                {
                    int h = X * 73856093 ^ Y * 19349663 ^ Z * 83492791;
                    h = h * 31 + Nx * 7 + Ny * 131 + Nz * 1031;
                    return h * 31 + U * 2654435 ^ V * 40503;
                }
            }
        }

        private const float UvChartCell = 0.0625f;

        private static int Q(float v, float step) => (int)Math.Floor(v / step + 0.5f);

        /// <summary>Merges identical corners of a triangle soup (vertexCount = 3 * triangles) into an indexed mesh.
        /// Hard edges survive because the normal is part of the key.</summary>
        public static IndexedMesh Weld(float[] positions, float[] normals, float[] uvs, int vertexCount,
            float positionTolerance = 0.00002f, float uvTolerance = 0.00002f)
        {
            if (positions == null || positions.Length < vertexCount * 3) throw new ArgumentException("positions");
            var map = new Dictionary<WeldKey, int>(vertexCount / 3 + 16);
            var remap = new int[vertexCount];
            int unique = 0;
            for (int i = 0; i < vertexCount; i++)
            {
                var k = new WeldKey
                {
                    X = Q(positions[i * 3], positionTolerance), Y = Q(positions[i * 3 + 1], positionTolerance), Z = Q(positions[i * 3 + 2], positionTolerance),
                    Nx = normals == null ? 0 : Q(normals[i * 3], 0.02f), Ny = normals == null ? 0 : Q(normals[i * 3 + 1], 0.02f), Nz = normals == null ? 0 : Q(normals[i * 3 + 2], 0.02f),
                    U = uvs == null ? 0 : Q(uvs[i * 2], uvTolerance), V = uvs == null ? 0 : Q(uvs[i * 2 + 1], uvTolerance)
                };
                if (!map.TryGetValue(k, out int idx)) { idx = i; map.Add(k, idx); unique++; }
                remap[i] = idx;
            }

            var newIndex = new int[vertexCount];
            for (int i = 0; i < vertexCount; i++) newIndex[i] = -1;
            var m = new IndexedMesh { Positions = new float[unique * 3], Normals = new float[unique * 3], Uvs = new float[unique * 2] };
            int n = 0;
            var tris = new List<int>(vertexCount);
            for (int t = 0; t + 2 < vertexCount; t += 3)
            {
                int a = remap[t], b = remap[t + 1], c = remap[t + 2];
                if (a == b || b == c || a == c) continue; // zero-area after weld
                for (int j = 0; j < 3; j++)
                {
                    int src = j == 0 ? a : (j == 1 ? b : c);
                    if (newIndex[src] < 0)
                    {
                        newIndex[src] = n;
                        Array.Copy(positions, src * 3, m.Positions, n * 3, 3);
                        if (normals != null) Array.Copy(normals, src * 3, m.Normals, n * 3, 3);
                        if (uvs != null) Array.Copy(uvs, src * 2, m.Uvs, n * 2, 2);
                        n++;
                    }
                    tris.Add(newIndex[src]);
                }
            }
            if (n != unique) Trim(m, n);
            m.Indices = tris.ToArray();
            return m;
        }

        private static void Trim(IndexedMesh m, int n)
        {
            Array.Resize(ref m.Positions, n * 3);
            Array.Resize(ref m.Normals, n * 3);
            Array.Resize(ref m.Uvs, n * 2);
        }

        /// <summary>
        /// Vertex-clustering simplification. Corners in the same grid cell whose normals point into
        /// the same octant collapse into one averaged vertex; triangles that become degenerate or
        /// duplicate are dropped. Silhouette and hard edges are kept at the chosen cell size.
        /// </summary>
        public static IndexedMesh Simplify(IndexedMesh src, float cellSize)
        {
            if (src == null || src.TriangleCount == 0 || cellSize <= 0f) return src;
            int vc = src.VertexCount;
            var cellOf = new int[vc];
            var map = new Dictionary<WeldKey, int>(vc / 2 + 16);
            var sum = new List<float>(vc);
            var nsum = new List<float>(vc);
            var uv = new List<float>(vc);
            var count = new List<int>(vc / 2);
            float[] p = src.Positions, nr = src.Normals;
            for (int i = 0; i < vc; i++)
            {
                float nx = nr[i * 3], ny = nr[i * 3 + 1], nz = nr[i * 3 + 2];
                var k = new WeldKey
                {
                    X = Q(p[i * 3], cellSize), Y = Q(p[i * 3 + 1], cellSize), Z = Q(p[i * 3 + 2], cellSize),
                    Nx = Dominant(nx, ny, nz), Ny = 0, Nz = 0,
                    // corners from different texture islands never merge, so the camo atlas stays mapped
                    U = Q(src.Uvs[i * 2], UvChartCell), V = Q(src.Uvs[i * 2 + 1], UvChartCell)
                };
                if (!map.TryGetValue(k, out int c))
                {
                    c = count.Count;
                    map.Add(k, c);
                    count.Add(0);
                    sum.Add(0f); sum.Add(0f); sum.Add(0f);
                    nsum.Add(0f); nsum.Add(0f); nsum.Add(0f);
                    uv.Add(0f); uv.Add(0f);
                }
                count[c]++;
                uv[c * 2] += src.Uvs[i * 2]; uv[c * 2 + 1] += src.Uvs[i * 2 + 1];
                sum[c * 3] += p[i * 3]; sum[c * 3 + 1] += p[i * 3 + 1]; sum[c * 3 + 2] += p[i * 3 + 2];
                nsum[c * 3] += nx; nsum[c * 3 + 1] += ny; nsum[c * 3 + 2] += nz;
                cellOf[i] = c;
            }

            int cc = count.Count;
            var m = new IndexedMesh { Positions = new float[cc * 3], Normals = new float[cc * 3], Uvs = uv.ToArray() };
            for (int c = 0; c < cc; c++)
            {
                float inv = 1f / count[c];
                m.Uvs[c * 2] *= inv; m.Uvs[c * 2 + 1] *= inv;
                m.Positions[c * 3] = sum[c * 3] * inv; m.Positions[c * 3 + 1] = sum[c * 3 + 1] * inv; m.Positions[c * 3 + 2] = sum[c * 3 + 2] * inv;
                float x = nsum[c * 3], y = nsum[c * 3 + 1], z = nsum[c * 3 + 2];
                float len = (float)Math.Sqrt(x * x + y * y + z * z);
                if (len < 1e-6f) { x = 0f; y = 1f; z = 0f; len = 1f; }
                m.Normals[c * 3] = x / len; m.Normals[c * 3 + 1] = y / len; m.Normals[c * 3 + 2] = z / len;
            }

            var seen = new HashSet<long>();
            var tris = new List<int>(src.Indices.Length / 2);
            int[] si = src.Indices;
            for (int t = 0; t + 2 < si.Length; t += 3)
            {
                int a = cellOf[si[t]], b = cellOf[si[t + 1]], c = cellOf[si[t + 2]];
                if (a == b || b == c || a == c) continue;
                // order-independent but winding-preserving key: rotate so the smallest index is first
                int r0 = a, r1 = b, r2 = c;
                if (b < r0 && b < c) { r0 = b; r1 = c; r2 = a; }
                else if (c < r0 && c < b) { r0 = c; r1 = a; r2 = b; }
                long key = ((long)r0 * 2097152L + r1) * 2097152L + r2;
                if (!seen.Add(key)) continue;
                tris.Add(a); tris.Add(b); tris.Add(c);
            }
            m.Indices = tris.ToArray();
            return Compact(m);
        }

        private static int Dominant(float x, float y, float z)
        {
            float ax = Math.Abs(x), ay = Math.Abs(y), az = Math.Abs(z);
            if (ax >= ay && ax >= az) return x >= 0f ? 1 : 2;
            if (ay >= az) return y >= 0f ? 3 : 4;
            return z >= 0f ? 5 : 6;
        }

        /// <summary>
        /// Simplifies until the triangle count is at or below targetRatio of the source (binary search on
        /// cell size, at most 9 passes). Results that lose part of the silhouette (bounds shrink by more than
        /// 4% of the size on any axis, e.g. a thin barrel collapsing) count as too coarse. Parts under
        /// minTriangles, or that cannot be reduced safely, are returned unchanged.
        /// </summary>
        public static IndexedMesh SimplifyToRatio(IndexedMesh src, float targetRatio, int minTriangles = 64)
        {
            if (src == null || src.TriangleCount <= minTriangles || targetRatio >= 1f) return src;
            src.GetBounds(out float x0, out float y0, out float z0, out float x1, out float y1, out float z1);
            float size = Math.Max(x1 - x0, Math.Max(y1 - y0, z1 - z0));
            if (size <= 0f) return src;
            int target = Math.Max(minTriangles / 2, (int)(src.TriangleCount * targetRatio));
            float lo = size / 4000f, hi = size / 6f, tol = size * 0.04f;
            IndexedMesh best = null, smallestOk = null;
            for (int i = 0; i < 10; i++)
            {
                float mid = (float)Math.Sqrt(lo * hi);
                IndexedMesh s = Simplify(src, mid);
                bool keepsShape = s.TriangleCount > 0 && KeepsBounds(s, x0, y0, z0, x1, y1, z1, tol);
                if (keepsShape && (smallestOk == null || s.TriangleCount < smallestOk.TriangleCount)) smallestOk = s;
                if (keepsShape && s.TriangleCount <= target) { best = s; hi = mid; }
                else if (!keepsShape) hi = mid;
                else lo = mid;
                if (best != null && best.TriangleCount >= target * 0.85f) break;
            }
            // could not reach the target without losing the outline: use the coarsest version that kept it
            return best ?? (smallestOk != null && smallestOk.TriangleCount < src.TriangleCount ? smallestOk : src);
        }

        // Outline check. Thin masts on the roof (antennas) may fade out at range, so the top may drop up to 30%
        // of the height; the footprint, ground line and sides must stay within tol.
        private static bool KeepsBounds(IndexedMesh m, float x0, float y0, float z0, float x1, float y1, float z1, float tol)
        {
            m.GetBounds(out float a0, out float b0, out float c0, out float a1, out float b1, out float c1);
            return Math.Abs(a0 - x0) <= tol && Math.Abs(b0 - y0) <= tol && Math.Abs(c0 - z0) <= tol
                && Math.Abs(a1 - x1) <= tol && Math.Abs(b1 - y1) <= Math.Max(tol, (y1 - y0) * 0.30f) && Math.Abs(c1 - z1) <= tol;
        }

        /// <summary>Copies only the given triangles into a new mesh; positions are shifted by -origin.</summary>
        public static IndexedMesh Subset(IndexedMesh src, IList<int> triangles, float ox = 0f, float oy = 0f, float oz = 0f)
        {
            var m = new IndexedMesh { Indices = new int[triangles.Count * 3] };
            for (int i = 0; i < triangles.Count; i++)
            {
                int t = triangles[i] * 3;
                m.Indices[i * 3] = src.Indices[t]; m.Indices[i * 3 + 1] = src.Indices[t + 1]; m.Indices[i * 3 + 2] = src.Indices[t + 2];
            }
            m.Positions = src.Positions; m.Normals = src.Normals; m.Uvs = src.Uvs;
            m = Compact(m);
            for (int i = 0; i < m.Positions.Length; i += 3)
            {
                m.Positions[i] -= ox; m.Positions[i + 1] -= oy; m.Positions[i + 2] -= oz;
            }
            return m;
        }

        /// <summary>Removes the given triangles (e.g. wheels moved into their own meshes).</summary>
        public static IndexedMesh Without(IndexedMesh src, ICollection<int> removedTriangles)
        {
            var keep = new List<int>(src.TriangleCount);
            var removed = removedTriangles as HashSet<int> ?? new HashSet<int>(removedTriangles);
            for (int t = 0; t < src.TriangleCount; t++) if (!removed.Contains(t)) keep.Add(t);
            return Subset(src, keep);
        }

        /// <summary>Drops unreferenced vertices (always returns fresh arrays).</summary>
        public static IndexedMesh Compact(IndexedMesh m)
        {
            int vc = m.VertexCount;
            var map = new int[vc];
            for (int i = 0; i < vc; i++) map[i] = -1;
            int n = 0;
            for (int i = 0; i < m.Indices.Length; i++) if (map[m.Indices[i]] < 0) map[m.Indices[i]] = n++;
            var r = new IndexedMesh { Positions = new float[n * 3], Normals = new float[n * 3], Uvs = new float[n * 2], Indices = new int[m.Indices.Length] };
            for (int v = 0; v < vc; v++)
            {
                int d = map[v];
                if (d < 0) continue;
                Array.Copy(m.Positions, v * 3, r.Positions, d * 3, 3);
                Array.Copy(m.Normals, v * 3, r.Normals, d * 3, 3);
                Array.Copy(m.Uvs, v * 2, r.Uvs, d * 2, 2);
            }
            for (int i = 0; i < m.Indices.Length; i++) r.Indices[i] = map[m.Indices[i]];
            return r;
        }

        /// <summary>Appends b to a (both untouched); used to merge submeshes that share one material.</summary>
        public static IndexedMesh Append(IndexedMesh a, IndexedMesh b)
        {
            if (a == null) return b;
            if (b == null) return a;
            int av = a.VertexCount;
            var r = new IndexedMesh
            {
                Positions = new float[a.Positions.Length + b.Positions.Length],
                Normals = new float[a.Normals.Length + b.Normals.Length],
                Uvs = new float[a.Uvs.Length + b.Uvs.Length],
                Indices = new int[a.Indices.Length + b.Indices.Length]
            };
            a.Positions.CopyTo(r.Positions, 0); b.Positions.CopyTo(r.Positions, a.Positions.Length);
            a.Normals.CopyTo(r.Normals, 0); b.Normals.CopyTo(r.Normals, a.Normals.Length);
            a.Uvs.CopyTo(r.Uvs, 0); b.Uvs.CopyTo(r.Uvs, a.Uvs.Length);
            a.Indices.CopyTo(r.Indices, 0);
            for (int i = 0; i < b.Indices.Length; i++) r.Indices[a.Indices.Length + i] = b.Indices[i] + av;
            return r;
        }

        /// <summary>
        /// Finds round parts that turn about the vehicle's X axis (road wheels, tyres, sprockets, idlers):
        /// position-connected pieces whose side view is a disc, then gathers every other piece that
        /// sits inside that disc (hubs, bolts, rims). Wheels must lie below maxCenterY.
        /// </summary>
        public static List<WheelCluster> FindWheels(IndexedMesh m, float minRadius, float maxRadius, float maxCenterY)
        {
            var result = FindWheelsPass(m, minRadius, maxRadius, maxCenterY, 0.001f, false, 12);
            if (result.Count == 0)
            {
                // Fallback for low-poly 8-sided exports with 3-8 mm seams (e.g. BTR-82A).
                result = FindWheelsPass(m, minRadius, maxRadius, maxCenterY, 0.008f, true, 8);
            }
            return result;
        }

        private static List<WheelCluster> FindWheelsPass(IndexedMesh m, float minRadius, float maxRadius, float maxCenterY,
            float weldStep, bool checkNeighbors, int roundSectors)
        {
            var result = new List<WheelCluster>();
            if (m == null || m.TriangleCount == 0) return result;
            int vc = m.VertexCount;
            // connectivity through shared positions (welded normals split hard edges into separate vertices)
            var parent = new int[vc];
            for (int i = 0; i < vc; i++) parent[i] = i;
            var posMap = new Dictionary<WeldKey, int>(vc);
            for (int i = 0; i < vc; i++)
            {
                int qx = Q(m.Positions[i * 3], weldStep);
                int qy = Q(m.Positions[i * 3 + 1], weldStep);
                int qz = Q(m.Positions[i * 3 + 2], weldStep);
                var k = new WeldKey { X = qx, Y = qy, Z = qz };
                if (posMap.TryGetValue(k, out int o)) Union(parent, i, o);
                else posMap.Add(k, i);
                if (checkNeighbors)
                {
                    for (int dx = -1; dx <= 1; dx++)
                        for (int dy = -1; dy <= 1; dy++)
                            for (int dz = -1; dz <= 1; dz++)
                            {
                                if (dx == 0 && dy == 0 && dz == 0) continue;
                                var nk = new WeldKey { X = qx + dx, Y = qy + dy, Z = qz + dz };
                                if (posMap.TryGetValue(nk, out int no)) Union(parent, i, no);
                            }
                }
            }
            for (int t = 0; t + 2 < m.Indices.Length; t += 3)
            {
                Union(parent, m.Indices[t], m.Indices[t + 1]);
                Union(parent, m.Indices[t], m.Indices[t + 2]);
            }

            var compOf = new Dictionary<int, int>();
            var boxes = new List<float[]>(); // minx,miny,minz,maxx,maxy,maxz
            var compTris = new List<List<int>>();
            for (int t = 0; t < m.TriangleCount; t++)
            {
                int root = Find(parent, m.Indices[t * 3]);
                if (!compOf.TryGetValue(root, out int c))
                {
                    c = boxes.Count;
                    compOf.Add(root, c);
                    boxes.Add(new[] { float.MaxValue, float.MaxValue, float.MaxValue, float.MinValue, float.MinValue, float.MinValue });
                    compTris.Add(new List<int>());
                }
                compTris[c].Add(t);
                float[] b = boxes[c];
                for (int j = 0; j < 3; j++)
                {
                    int v = m.Indices[t * 3 + j] * 3;
                    for (int a = 0; a < 3; a++)
                    {
                        float val = m.Positions[v + a];
                        if (val < b[a]) b[a] = val;
                        if (val > b[a + 3]) b[a + 3] = val;
                    }
                }
            }

            var used = new bool[boxes.Count];
            for (int c = 0; c < boxes.Count; c++)
            {
                float[] b = boxes[c];
                float dy = b[4] - b[1], dz = b[5] - b[2], dx = b[3] - b[0];
                float r = (dy + dz) * 0.25f;
                if (r < minRadius || r > maxRadius) continue;
                if (dy <= 0f || dz <= 0f || Math.Abs(dy - dz) > 0.12f * Math.Max(dy, dz)) continue;
                if (dx > r * 1.6f) continue;
                float cy = (b[1] + b[4]) * 0.5f;
                if (cy > maxCenterY) continue;
                if (!IsRoundAboutX(m, compTris[c], (b[0] + b[3]) * 0.5f, cy, (b[2] + b[5]) * 0.5f, r, roundSectors)) continue;
                var w = new WheelCluster { CenterX = (b[0] + b[3]) * 0.5f, CenterY = cy, CenterZ = (b[2] + b[5]) * 0.5f, Radius = r, HalfWidth = dx * 0.5f };
                // merge with an existing wheel on the same axle station (tyre + rim exported apart)
                WheelCluster same = null;
                foreach (var e in result)
                    if (Math.Abs(e.CenterZ - w.CenterZ) < 0.25f * r && Math.Abs(e.CenterY - w.CenterY) < 0.25f * r
                        && Math.Abs(e.CenterX - w.CenterX) < e.HalfWidth + w.HalfWidth + 0.08f) { same = e; break; }
                if (same != null)
                {
                    float x0 = Math.Min(same.CenterX - same.HalfWidth, b[0]), x1 = Math.Max(same.CenterX + same.HalfWidth, b[3]);
                    same.CenterX = (x0 + x1) * 0.5f; same.HalfWidth = (x1 - x0) * 0.5f;
                    if (r > same.Radius) { same.Radius = r; same.CenterY = w.CenterY; same.CenterZ = w.CenterZ; }
                    same.Triangles.AddRange(compTris[c]);
                }
                else
                {
                    w.Triangles.AddRange(compTris[c]);
                    result.Add(w);
                }
                used[c] = true;
            }

            // small pieces fully inside a wheel disc (hub caps, bolts) travel with it
            for (int c = 0; c < boxes.Count; c++)
            {
                if (used[c]) continue;
                float[] b = boxes[c];
                foreach (var w in result)
                {
                    if (b[0] < w.CenterX - w.HalfWidth - 0.06f || b[3] > w.CenterX + w.HalfWidth + 0.06f) continue;
                    float ry = Math.Max(Math.Abs(b[1] - w.CenterY), Math.Abs(b[4] - w.CenterY));
                    float rz = Math.Max(Math.Abs(b[2] - w.CenterZ), Math.Abs(b[5] - w.CenterZ));
                    if (ry * ry + rz * rz > w.Radius * w.Radius * 1.02f) continue;
                    w.Triangles.AddRange(compTris[c]);
                    used[c] = true;
                    break;
                }
            }
            result.Sort((a, b) => a.CenterX < 0f == b.CenterX < 0f ? b.CenterZ.CompareTo(a.CenterZ) : a.CenterX.CompareTo(b.CenterX));
            return result;
        }

        // Outer rim of a wheel: the farthest vertices from the axle in each angular sector are all near r.
        private static bool IsRoundAboutX(IndexedMesh m, List<int> tris, float cx, float cy, float cz, float r, int sectors)
        {
            var far = new float[sectors];
            foreach (int t in tris)
                for (int j = 0; j < 3; j++)
                {
                    int v = m.Indices[t * 3 + j] * 3;
                    float dy = m.Positions[v + 1] - cy, dz = m.Positions[v + 2] - cz;
                    float d = (float)Math.Sqrt(dy * dy + dz * dz);
                    double ang = Math.Atan2(dy, dz);
                    int s = (int)((ang + Math.PI) / (2.0 * Math.PI) * sectors) % sectors;
                    if (d > far[s]) far[s] = d;
                }
            for (int s = 0; s < sectors; s++) if (far[s] < r * 0.85f || far[s] > r * 1.15f) return false;
            return true;
        }

        /// <summary>True when b is the same wheel shape as a (same topology, every vertex within tolerance):
        /// identical road wheels then share one Mesh so the GPU can instance them.</summary>
        public static bool SameShape(IndexedMesh a, IndexedMesh b, float tolerance = 0.002f)
        {
            if (a == null || b == null || a.VertexCount != b.VertexCount || a.TriangleCount != b.TriangleCount) return false;
            for (int i = 0; i < a.Indices.Length; i++) if (a.Indices[i] != b.Indices[i]) return false;
            for (int i = 0; i < a.Positions.Length; i++) if (Math.Abs(a.Positions[i] - b.Positions[i]) > tolerance) return false;
            return true;
        }

        /// <summary>Splits a mesh into pieces of at most maxVertices vertices (16-bit index buffers), keeping whole triangles.</summary>
        public static List<IndexedMesh> SplitByVertexLimit(IndexedMesh m, int maxVertices = 65000)
        {
            var result = new List<IndexedMesh>();
            if (m == null) return result;
            if (m.VertexCount <= maxVertices) { result.Add(m); return result; }
            var tris = new List<int>();
            var seen = new HashSet<int>();
            for (int t = 0; t < m.TriangleCount; t++)
            {
                int added = 0;
                for (int j = 0; j < 3; j++) if (!seen.Contains(m.Indices[t * 3 + j])) added++;
                if (seen.Count + added > maxVertices)
                {
                    result.Add(Subset(m, tris));
                    tris = new List<int>();
                    seen.Clear();
                }
                for (int j = 0; j < 3; j++) seen.Add(m.Indices[t * 3 + j]);
                tris.Add(t);
            }
            if (tris.Count > 0) result.Add(Subset(m, tris));
            return result;
        }

        private static int Find(int[] p, int i)
        {
            while (p[i] != i) { p[i] = p[p[i]]; i = p[i]; }
            return i;
        }

        private static void Union(int[] p, int a, int b)
        {
            a = Find(p, a); b = Find(p, b);
            if (a != b) p[a] = b;
        }
    }
}
