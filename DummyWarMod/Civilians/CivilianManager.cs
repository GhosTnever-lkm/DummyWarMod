using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Civilians
{
    /// <summary>
    /// Manages all live Civilians (Men, Women, Children, Elderly):
    /// - Spawning single civilians, families, or crowds cleanly on NavMesh
    /// - Broadcasting gunfire & explosions so civilians flee/cower/protect children
    /// - Triggering realistic soldier morale reactions if civilians are harmed
    /// </summary>
    public sealed class CivilianManager : MonoBehaviour
    {
        public static CivilianManager Instance { get; private set; }
        public static readonly List<CivilianAgent> All = new List<CivilianAgent>(64);

        private int spawnCounter;
        private readonly List<CombatBrain> soldierScratch = new List<CombatBrain>(32);
        private readonly List<CoverPoint> coverScratch = new List<CoverPoint>(32);
        private readonly CivilianCoverCandidate[] coverCandidatesScratch = new CivilianCoverCandidate[32];

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static bool IsFinite(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsInfinity(v.x)
                && !float.IsNaN(v.y) && !float.IsInfinity(v.y)
                && !float.IsNaN(v.z) && !float.IsInfinity(v.z);
        }

        private void ClearScratchCaches()
        {
            soldierScratch.Clear();
            coverScratch.Clear();
            Array.Clear(coverCandidatesScratch, 0, coverCandidatesScratch.Length);
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            ClearScratchCaches();
            if (Instance == this)
            {
                All.Clear();
                CivilianVisualBuilder.ClearCaches();
                Instance = null;
            }
        }

        private void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            if (m == LoadSceneMode.Single)
            {
                All.Clear();
                ClearScratchCaches();
                CivilianVisualBuilder.ClearCaches();
                spawnCounter = 0;
            }
            else
            {
                for (int i = All.Count - 1; i >= 0; i--)
                {
                    if (All[i] == null) All.RemoveAt(i);
                }
            }
        }

        public void BroadcastDanger(Vector3 origin, float intensity)
        {
            if (!IsFinite(origin) || float.IsNaN(intensity) || float.IsInfinity(intensity) || intensity <= 0f) return;
            for (int i = All.Count - 1; i >= 0; i--)
            {
                CivilianAgent c = All[i];
                if (c == null) { All.RemoveAt(i); continue; }
                c.NotifyGunshotOrBlast(origin, intensity);
            }
        }

        public bool TryFindBestSafeCover(Vector3 fromPos, Vector3 threatPos, float fear01, CivilianKind kind, float maxRadius, out Vector3 bestPos)
        {
            bestPos = fromPos;
            if (!IsFinite(fromPos) || !IsFinite(threatPos)) return false;
            TacticalCombatManager mgr = TacticalCombatManager.Instance;
            if (mgr == null || mgr.CoverGrid == null) return false;

            float safeFear = (float.IsNaN(fear01) || float.IsInfinity(fear01)) ? 0.5f : Mathf.Clamp01(fear01);
            float safeRadius = (float.IsNaN(maxRadius) || float.IsInfinity(maxRadius)) ? 20f : Mathf.Clamp(maxRadius, 6f, 60f);

            coverScratch.Clear();
            mgr.CoverGrid.QueryRadius(fromPos.x, fromPos.z, safeRadius, coverScratch);
            int count = Mathf.Min(coverScratch.Count, coverCandidatesScratch.Length);
            if (count <= 0)
            {
                coverScratch.Clear();
                return false;
            }

            for (int i = 0; i < count; i++)
            {
                CoverPoint cp = coverScratch[i];
                if (cp == null || !IsFinite(cp.Position))
                {
                    coverCandidatesScratch[i] = new CivilianCoverCandidate { DistanceMeters = -1f, ThreatDistanceMeters = -1f };
                    continue;
                }
                Vector3 p = cp.Position;
                float dist = Vector3.Distance(fromPos, p);
                float tDist = Vector3.Distance(threatPos, p);
                bool blocks = cp.Protects(threatPos);
                coverCandidatesScratch[i] = new CivilianCoverCandidate
                {
                    DistanceMeters = dist,
                    ThreatDistanceMeters = tDist,
                    CoverQuality01 = blocks ? 0.85f : 0.35f,
                    BlocksLineOfFire = blocks,
                    IsInteriorShelter = false,
                    IsCrowded = cp.Occupant != null
                };
            }
            for (int i = count; i < coverCandidatesScratch.Length; i++)
            {
                coverCandidatesScratch[i] = new CivilianCoverCandidate { DistanceMeters = -1f, ThreatDistanceMeters = -1f };
            }

            int idx = CivilianModel.SelectBestSafeCover(coverCandidatesScratch, safeFear, kind, out _);
            bool found = idx >= 0 && idx < count && coverScratch[idx] != null;
            if (found)
            {
                bestPos = coverScratch[idx].Position;
            }
            coverScratch.Clear();
            return found;
        }

        public CivilianAgent SpawnCivilian(CivilianKind kind, Vector3 at, float? forceYaw = null, CivilianPersonality? forcePersonality = null)
        {
            try
            {
                if (NavMesh.SamplePosition(at, out NavMeshHit hit, 5f, -1))
                {
                    at = hit.position;
                }

                int seed = (++spawnCounter * 9973) ^ ((int)kind * 3571) ^ (int)(Time.time * 100f);
                CivilianProfile profile = CivilianModel.GenerateProfile(seed, kind);
                if (forcePersonality.HasValue)
                {
                    profile.Personality = forcePersonality.Value;
                    if (profile.Personality == CivilianPersonality.ProtectiveParent || profile.Personality == CivilianPersonality.BraveHelper)
                    {
                        profile.Empathy = Mathf.Max(profile.Empathy, 0.90f);
                    }
                    else if (profile.Personality == CivilianPersonality.Panicked)
                    {
                        profile.PanicSensitivity = Mathf.Max(profile.PanicSensitivity, 1.15f);
                    }
                }

                bool isChild = kind == CivilianKind.Child;
                float ragScale = isChild ? profile.BodyScale : 1.0f;
                Quaternion rot = Quaternion.Euler(0f, forceYaw ?? UnityEngine.Random.Range(0f, 360f), 0f);

                RagdollBody rag = CivilianVisualBuilder.CreateCivilianRagdoll(at + Vector3.up * 0.03f, rot, ragScale);
                rag.gameObject.name = $"Гражданский [{CivilianModel.KindNameRu(kind)}] {profile.DisplayNameRu}";

                CivilianVisualBuilder.BuildVisuals(rag, in profile);

                // Attach native bleeding + ArenaTarget (NO CombatBrain -> never breaks Alpha/Bravo team rosters!)
                rag.CaptureJoints();
                WoundBleeding wb = rag.gameObject.AddComponent<WoundBleeding>();
                ArenaTarget target = rag.gameObject.AddComponent<ArenaTarget>();
                CivilianAgent agent = rag.gameObject.AddComponent<CivilianAgent>();
                agent.Initialize(profile, rag, target, isChild);
                CivilianClothIdleMotion.Attach(agent, seed);
                if (!isChild)
                {
                    target.Initialize(rag, at + Vector3.up * 0.03f);
                }

                if (ReconstructionDemo.Instance != null)
                {
                    ReconstructionDemo.Instance.Register(target);
                }

                if (isChild)
                {
                    // ReconstructionDemo.Register runs target.Initialize() and Eyes.Build() at adult 1.0x scale.
                    // Disable ArenaTarget motor on 0.68x Child and strip unscaled adult Eyes/Nose so only scaled ChildEye_* & ChildNose render!
                    target.enabled = false;
                    Eyes adultEyes = target.GetComponent<Eyes>();
                    if (adultEyes != null) Destroy(adultEyes);
                    if (rag.Head != null)
                    {
                        Transform htf = rag.Head.transform;
                        for (int ci = htf.childCount - 1; ci >= 0; ci--)
                        {
                            Transform ch = htf.GetChild(ci);
                            if (ch == null) continue;
                            string cn = ch.name;
                            if (cn == "Eye" || cn == "Upper lid" || cn == "Lower lid" || cn == "Nose")
                            {
                                Destroy(ch.gameObject);
                            }
                        }
                    }
                }
                else
                {
                    agent.CacheFacialFeatures();
                }

                All.Add(agent);
                TacticalTelemetry.CiviliansSpawned++;
                return agent;
            }
            catch (Exception ex)
            {
                Plugin.Log?.LogWarning($"[Civilians] SpawnCivilian({kind}) failed: {ex.Message}");
                return null;
            }
        }

        public int SpawnFamily(Vector3 center)
        {
            int count = 0;
            CivilianKind[] family = { CivilianKind.Woman, CivilianKind.Man, CivilianKind.Child, CivilianKind.Elderly };
            Vector3[] offsets =
            {
                new Vector3(-0.9f, 0f, 0.4f),
                new Vector3(0.9f, 0f, 0.4f),
                new Vector3(-0.2f, 0f, -0.5f),
                new Vector3(0.4f, 0f, -1.2f)
            };
            for (int i = 0; i < family.Length; i++)
            {
                CivilianPersonality? forced = (i == 0) ? CivilianPersonality.ProtectiveParent : (CivilianPersonality?)null;
                if (SpawnCivilian(family[i], center + offsets[i], forcePersonality: forced) != null) count++;
            }
            BattleDirector.Instance?.Notice?.Invoke($"Заспавнена семья гражданских ({count}: Женщина, Мужчина, Ребёнок, Старик)");
            return count;
        }

        public int SpawnMixedCrowd(Vector3 center, int count)
        {
            int spawned = 0;
            CivilianKind[] kinds = { CivilianKind.Man, CivilianKind.Woman, CivilianKind.Child, CivilianKind.Elderly };
            for (int i = 0; i < count; i++)
            {
                float ang = (i / (float)Mathf.Max(1, count)) * 6.2831853f;
                float r = 1.5f + (i % 3) * 1.4f;
                Vector3 pos = center + new Vector3(Mathf.Cos(ang) * r, 0f, Mathf.Sin(ang) * r);
                if (SpawnCivilian(kinds[i % kinds.Length], pos) != null) spawned++;
            }
            return spawned;
        }

        public void ClearAllCivilians()
        {
            ReconstructionDemo demo = ReconstructionDemo.Instance;
            for (int i = All.Count - 1; i >= 0; i--)
            {
                CivilianAgent c = All[i];
                if (c != null)
                {
                    if (demo != null && c.Target != null)
                    {
                        demo.Unregister(c.Target);
                    }
                    Destroy(c.gameObject);
                }
            }
            All.Clear();
        }

        public void NotifyCivilianHarmed(CivilianAgent civ, Vector3 at)
        {
            if (civ == null || !IsFinite(at)) return;
            BroadcastDanger(at, 1.5f);

            // Nearby soldiers witness civilian harm and react morally
            TacticalCombatManager tac = TacticalCombatManager.Instance;
            if (tac != null)
            {
                soldierScratch.Clear();
                tac.SoldierGrid.QueryRadius(at.x, at.z, 32f, soldierScratch);
                for (int i = 0; i < soldierScratch.Count; i++)
                {
                    CombatBrain b = soldierScratch[i];
                    if (b == null || !b.Alive || b.PlayerControlled) continue;
                    SoldierTacticalState st = tac.GetState(b);
                    if (st != null)
                    {
                        st.Memory.RecordCivilianHarm();
                        st.Morale.OnAllyRoutedNearby(); // Moral shock
                    }
                }
                soldierScratch.Clear();
            }

            string msg = $"Гражданский {civ.Profile.DisplayNameRu} ({CivilianModel.KindNameRu(civ.Profile.Kind)}) попал под огонь!";
            BattleDirector.Instance?.Notice?.Invoke(msg);
        }
    }
}
