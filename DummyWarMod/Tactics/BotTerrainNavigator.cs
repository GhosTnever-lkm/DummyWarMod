using CombatSandbox.Demo;
using DummyWarMod.Simulation;
using UnityEngine;
using UnityEngine.AI;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Leads one bot over ground he does not know by heart. The NavMesh is used only as eyes (what can be walked in a straight
    /// line from here) and as feet (how to get around the nearest corner); the long route comes from his own memory.
    /// </summary>
    public sealed class BotTerrainNavigator
    {
        private const double FrameBudgetMs = 2.5;
        private static readonly double msPerTick = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        private static int budgetFrame = -1;
        private static double budgetSpent;
        public static int DeadEnds;

        /// <summary>Route planning of the whole army is spread over frames; those who still have a route wait their turn.</summary>
        public static bool FrameBusy => Time.frameCount == budgetFrame && budgetSpent > FrameBudgetMs;

        // Places he tried to reach and could not: he does not run into the same wall again for a while.
        private readonly Vector3[] deadGoal = new Vector3[5];
        private readonly float[] deadUntil = new float[5];
        private int nextDead;
        private Vector3 climbGoal;
        private float climbUntil = -100f;

        private const float SightM = 24f;
        private const float BriefedRadiusM = 25f;
        private const float LegM = 13f;
        private const int Rays = 13;

        public static int Plans, Legs, Learned, Guided;
        private static float nextLogAt;

        private static readonly float[] routeX = new float[192], routeZ = new float[192];
        private static NavMeshPath local;

        private readonly TerrainMemory memory = new TerrainMemory();
        private readonly int seed;
        private readonly float caution;
        private Vector3 briefedAt;
        private bool started;
        private float nextLook;
        private float nextDanger;
        private int failures;

        /// <summary>The current corner list ends before the goal: re-plan on arrival.</summary>
        public bool Partial { get; private set; }

        public BotTerrainNavigator(int seed, float caution)
        {
            this.seed = seed;
            this.caution = caution;
        }

        private static float Flat(Vector3 a, Vector3 b)
        {
            float x = a.x - b.x, z = a.z - b.z;
            return Mathf.Sqrt(x * x + z * z);
        }

        public void LookAround(CombatBrain brain, Vector3 here)
        {
            float now = Time.time;
            if (DummyWarMod.TestLab.TestLabConfig.IsHeadless) LogStats();
            if (!started) { started = true; briefedAt = here; }
            if (now < nextLook) return;
            nextLook = now + 0.4f + (seed & 7) * 0.012f;
            if (!NavMesh.SamplePosition(here, out NavMeshHit foot, 2.2f, -1)) return;
            Vector3 eye = foot.position;
            memory.Stand(eye.x, eye.z, eye.y);
            memory.ForgetFar(eye.x, eye.z);
            Vector3 facing = brain.Body != null && brain.Body.Body != null && brain.Body.Body.Chest != null
                ? brain.Body.Body.Chest.transform.forward : brain.transform.forward;
            float centre = Mathf.Atan2(facing.x, facing.z) * 57.29578f + UnityEngine.Random.Range(-8f, 8f);
            for (int i = 0; i < Rays; i++)
            {
                float a = (centre - 105f + 210f * i / (Rays - 1)) * 0.0174532925f;
                Vector3 dir = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                bool edge = NavMesh.Raycast(eye, eye + dir * SightM, out NavMeshHit hit, -1);
                Vector3 end = hit.position;
                if (float.IsNaN(end.x) || float.IsInfinity(end.x)) continue;
                memory.SeeOpen(eye.x, eye.z, end.x, end.z, eye.y, end.y);
                if (edge) memory.SeeEdge(end.x + dir.x * 0.5f, end.z + dir.z * 0.5f, end.y);
            }
            // Ground where he was pinned down is remembered as bad ground.
            if (brain.Suppression > 0.55f && now >= nextDanger)
            {
                nextDanger = now + 4f;
                memory.NoteDanger(here.x, here.z, now + 35f + 40f * caution);
            }
        }

        /// <summary>Whether he can be aware of a place at all: seen before, shown at the briefing, or in plain view now.</summary>
        public bool Knows(CombatBrain brain, Vector3 place)
        {
            Vector3 here = TacticalCombatManager.SafePos(brain);
            if (!started) return true;
            if (Flat(here, place) < 7f || Flat(briefedAt, place) < BriefedRadiusM) return true;
            if (memory.KnowsPlace(place.x, place.z, place.y)) return true;
            if (Flat(here, place) > 45f) return false;
            if (Physics.Linecast(here + Vector3.up * 0.65f, place + Vector3.up * 0.7f, -261, QueryTriggerInteraction.Ignore)) return false;
            memory.SeeOpen(place.x, place.z, place.x, place.z, place.y, place.y);
            return true;
        }

        public bool IsUnreachable(Vector3 goal)
        {
            for (int i = 0; i < deadGoal.Length; i++)
                if (deadUntil[i] > Time.time && Flat(deadGoal[i], goal) < 1.6f && Mathf.Abs(deadGoal[i].y - goal.y) < 2.5f) return true;
            return false;
        }

        // The walkable ground ends here. First he tries to get over the obstacle, then gives the place up.
        private int DeadEnd(Vector3 start, Vector3 goal, Vector3[] corners)
        {
            float now = Time.time;
            if (Flat(climbGoal, goal) > 2f || now > climbUntil + 25f)
            {
                climbGoal = goal;
                climbUntil = now + 3f;
            }
            if (now < climbUntil)
            {
                corners[0] = start;
                corners[1] = goal;
                return 2;
            }
            DeadEnds++;
            deadGoal[nextDead] = goal;
            deadUntil[nextDead] = now + 25f + (seed & 15);
            nextDead = (nextDead + 1) % deadGoal.Length;
            return 0;
        }

        // Keep half a shoulder away from the corners a path hugs.
        private static void EaseCorners(Vector3[] corners, int count)
        {
            for (int i = 1; i < count - 1; i++)
            {
                Vector3 c = corners[i], push = Vector3.zero;
                for (int d = 0; d < 4; d++)
                {
                    Vector3 dir = d == 0 ? Vector3.forward : d == 1 ? Vector3.back : d == 2 ? Vector3.right : Vector3.left;
                    if (NavMesh.Raycast(c, c + dir * 0.45f, out NavMeshHit hit, -1)) push -= dir * (0.45f - Mathf.Min(0.45f, Flat(c, hit.position)));
                }
                if (push.sqrMagnitude < 0.0004f) continue;
                NavMesh.Raycast(c, c + push, out NavMeshHit end, -1);
                if (!float.IsNaN(end.position.x) && !float.IsInfinity(end.position.x)) corners[i] = end.position;
            }
        }

        public int NextLeg(Vector3 here, Vector3 goal, Vector3[] corners, bool lost)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            int count = ChooseLeg(here, goal, corners, lost);
            EaseCorners(corners, count);
            if (Time.frameCount != budgetFrame) { budgetFrame = Time.frameCount; budgetSpent = 0.0; }
            budgetSpent += (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * msPerTick;
            return count;
        }

        /// <summary>He pushed against something and did not move: remember it as closed.</summary>
        public void Bumped(Vector3 here, Vector3 dir)
        {
            Learned++;
            memory.Bump(here.x + dir.x * 1.0f, here.z + dir.z * 1.0f, here.y - 0.9f);
        }

        private static float Length(Vector3[] corners, int count)
        {
            float sum = 0f;
            for (int i = 1; i < count; i++) sum += Vector3.Distance(corners[i - 1], corners[i]);
            return sum;
        }

        /// <summary>Fills corners with the next leg. Returns the corner count, 0 when the goal cannot be approached.</summary>
        private int ChooseLeg(Vector3 here, Vector3 goal, Vector3[] corners, bool lost)
        {
            Partial = false;
            bool gotStart = NavMesh.SamplePosition(here, out NavMeshHit start, 5f, -1);
            bool gotGoal = NavMesh.SamplePosition(goal, out NavMeshHit end, 5.5f, -1);
            if (!gotStart || !gotGoal) return 0;
            float direct = Flat(start.position, end.position);
            if (direct < SightM && !NavMesh.Raycast(start.position, end.position, out _, -1))
            {
                corners[0] = start.position;
                corners[1] = end.position;
                failures = 0;
                return 2;
            }
            if (local == null) local = new NavMeshPath();
            // Around the corner: anyone sees how to get there.
            if (direct < 11f)
            {
                int near = LocalPath(start.position, end.position, direct * 1.7f + 5f, corners);
                if (near > 0) { failures = 0; return near; }
            }

            for (int attempt = 0; attempt < 2; attempt++)
            {
                Plans++;
                int n = memory.Plan(start.position.x, start.position.z, start.position.y, end.position.x, end.position.z,
                    seed, caution, Time.time, 1100, routeX, routeZ, out bool reached);
                if (n == 0) break;
                float walked = 0f, px = start.position.x, pz = start.position.z;
                int stop = 0;
                while (stop < n - 1 && walked < LegM)
                {
                    walked += Mathf.Sqrt((routeX[stop] - px) * (routeX[stop] - px) + (routeZ[stop] - pz) * (routeZ[stop] - pz));
                    px = routeX[stop]; pz = routeZ[stop];
                    stop++;
                }
                // Height is guessed from both ends; sampling finds the real floor under the point.
                float t = Mathf.Clamp01(walked / Mathf.Max(1f, direct));
                Vector3 aim = new Vector3(routeX[stop], Mathf.Lerp(start.position.y, end.position.y, t), routeZ[stop]);
                bool last = stop == n - 1 && reached;
                if (last) aim = end.position;
                if (!NavMesh.SamplePosition(aim, out NavMeshHit leg, last ? 1.5f : 2.4f, -1))
                {
                    Learn(routeX[stop], routeZ[stop], start.position.y);
                    continue;
                }
                if (Flat(leg.position, start.position) < 0.9f) { Learn(routeX[Mathf.Min(1, n - 1)], routeZ[Mathf.Min(1, n - 1)], start.position.y); continue; }
                int count;
                if (!NavMesh.Raycast(start.position, leg.position, out NavMeshHit wall, -1))
                {
                    corners[0] = start.position;
                    corners[1] = leg.position;
                    count = 2;
                }
                else
                {
                    count = LocalPath(start.position, leg.position, walked * 1.7f + 5f, corners);
                    if (count == 0)
                    {
                        // The wall is longer than it looked: note it and think again.
                        Vector3 into = leg.position - start.position;
                        into.y = 0f;
                        into = into.sqrMagnitude > 0.01f ? into.normalized : Vector3.forward;
                        Vector3 side = new Vector3(into.z, 0f, -into.x);
                        for (int s = -1; s <= 1; s++)
                            Learn(wall.position.x + into.x * 0.6f + side.x * s, wall.position.z + into.z * 0.6f + side.z * s, wall.position.y);
                        Learn(routeX[stop], routeZ[stop], leg.position.y);
                        continue;
                    }
                }
                Legs++;
                failures = 0;
                if (!last) count = Append(corners, count, end.position);
                return count;
            }

            // Truly lost: he follows a comrade's gesture for a few metres, no further.
            failures++;
            if (!lost && failures < 3) { memory.Stand(start.position.x, start.position.z, start.position.y); }
            Guided++;
            if (!NavMesh.CalculatePath(start.position, end.position, -1, local) || local.status == NavMeshPathStatus.PathInvalid)
                return DeadEnd(start.position, end.position, corners);
            int all = local.GetCornersNonAlloc(corners);
            if (local.status != NavMeshPathStatus.PathComplete && (all < 2 || Flat(corners[all - 1], start.position) < 1.5f))
                return DeadEnd(start.position, end.position, corners);
            float run = 0f;
            for (int i = 1; i < all; i++)
            {
                float seg = Vector3.Distance(corners[i - 1], corners[i]);
                if (run + seg < 12f) { run += seg; continue; }
                if (i == all - 1 && run + seg < 14f) return all;
                corners[i] = Vector3.Lerp(corners[i - 1], corners[i], Mathf.Clamp01((12f - run) / Mathf.Max(0.1f, seg)));
                return Append(corners, i + 1, end.position);
            }
            return all;
        }

        private void Learn(float x, float z, float y)
        {
            Learned++;
            memory.Bump(x, z, y);
        }

        private int Append(Vector3[] corners, int count, Vector3 goal)
        {
            // The last corner stays the real goal: the game compares it with the cover it is heading for.
            Partial = true;
            if (count >= corners.Length) count = corners.Length - 1;
            corners[count] = goal;
            return count + 1;
        }

        private static int LocalPath(Vector3 from, Vector3 to, float maxLength, Vector3[] corners)
        {
            if (!NavMesh.CalculatePath(from, to, -1, local) || local.status != NavMeshPathStatus.PathComplete) return 0;
            int n = local.GetCornersNonAlloc(corners);
            return n > 1 && Length(corners, n) <= maxLength ? n : 0;
        }

        public static void LogStats()
        {
            if (Time.realtimeSinceStartup < nextLogAt) return;
            nextLogAt = Time.realtimeSinceStartup + 10f;
            Debug.Log($"[BotNav] plans={Plans} legs={Legs} walls learned={Learned} guided={Guided} dead ends={DeadEnds}");
        }
    }
}
