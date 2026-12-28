using System.Collections.Generic;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using UnityEngine;

namespace DummyWarMod.Civilians
{
    /// <summary>Animates only known render-only garment leaves, not the physical body.</summary>
    public sealed class CivilianClothIdleMotion : MonoBehaviour
    {
        private static readonly string[] CommonParts =
        {
            "JacketTorso", "InnerShirtV", "JacketPlacket", "LapelL", "LapelR",
            "PocketL", "PocketR", "PocketLipL", "PocketLipR"
        };

        private struct RestPart
        {
            public Transform Transform;
            public Vector3 Position;
            public Vector3 Scale;
        }

        private CivilianAgent agent;
        private Transform chest;
        private RestPart[] parts;
        private int cosmeticSeed;
        private double elapsed;
        private bool displaced;

        internal static void Attach(CivilianAgent agent, int cosmeticSeed)
        {
            // A missing or replaced visual layout must never interfere with NPC spawning.
            if (agent == null || agent.Ragdoll == null || agent.Ragdoll.Chest == null)
                return;
            try
            {
                if (agent.GetComponent<CivilianClothIdleMotion>() != null)
                    return;

                Transform chest = agent.Ragdoll.Chest.transform;
                var known = new List<RestPart>(12);
                foreach (string name in CommonParts)
                    if (!CachePart(chest, name, known))
                        return;

                // These alternatives and paired scarf pieces share the same garment pivot.
                bool hood = chest.Find("FoldedHood") != null;
                bool collar = chest.Find("CollarBack") != null;
                if (hood == collar || !CachePart(chest, hood ? "FoldedHood" : "CollarBack", known))
                    return;
                bool scarf = chest.Find("KnitScarfNeck") != null;
                if (scarf != (chest.Find("KnitScarfTail") != null))
                    return;
                if (scarf && (!CachePart(chest, "KnitScarfNeck", known) ||
                              !CachePart(chest, "KnitScarfTail", known)))
                    return;

                var motion = agent.gameObject.AddComponent<CivilianClothIdleMotion>();
                motion.agent = agent;
                motion.chest = chest;
                motion.parts = known.ToArray();
                motion.cosmeticSeed = cosmeticSeed;
            }
            catch (System.Exception ex)
            {
                ModDiagnostics.LogCaught("CivilianClothIdleMotion.Attach", ex);
            }
        }

        private static bool CachePart(Transform chest, string name, List<RestPart> known)
        {
            Transform part = chest.Find(name);
            // AddSculpted makes exactly Transform, MeshFilter, MeshRenderer.
            // Reject a leaf if another system has attached any runtime behaviour to it.
            if (part == null || part.parent != chest || part.childCount != 0 ||
                part.GetComponent<Collider>() != null || part.GetComponent<Rigidbody>() != null ||
                part.GetComponent<MeshRenderer>() == null || part.GetComponent<MeshFilter>() == null ||
                part.GetComponents<Component>().Length != 3)
                return false;
            known.Add(new RestPart
            {
                Transform = part,
                Position = part.localPosition,
                Scale = part.localScale
            });
            return true;
        }

        private void LateUpdate()
        {
            if (parts == null)
                return;
            if (agent == null || !agent.isActiveAndEnabled || chest == null || !agent.Alive)
            {
                RestoreRestPose();
                elapsed = 0.0;
                return;
            }
            // Validate the complete cached garment before any animation writes.
            // A removed/reparented piece invalidates the shared clothing transform.
            for (int i = 0; i < parts.Length; i++)
            {
                Transform part = parts[i].Transform;
                if (part == null || part.parent != chest)
                {
                    RestoreRestPose();
                    enabled = false;
                    return;
                }
            }
            // Scaled time: pausing freezes the visible garment rather than restarting its cycle.
            float dt = Time.deltaTime;
            if (dt <= 0f || float.IsNaN(dt) || float.IsInfinity(dt))
                return;

            elapsed += dt;
            float scale = CivilianClothIdleModel.EvaluateScale((float)elapsed, cosmeticSeed);
            // A single tiny uniform transform about the chest-local origin preserves the
            // relative positions, rotations and overlaps of all clothing layers, even the hood.
            for (int i = 0; i < parts.Length; i++)
            {
                RestPart part = parts[i];
                part.Transform.localPosition = part.Position * scale;
                part.Transform.localScale = part.Scale * scale;
            }
            displaced = true;
        }

        private void OnDisable()
        {
            RestoreRestPose();
            elapsed = 0.0;
        }

        private void RestoreRestPose()
        {
            if (!displaced || parts == null)
                return;
            for (int i = 0; i < parts.Length; i++)
            {
                RestPart part = parts[i];
                if (part.Transform == null || chest == null || part.Transform.parent != chest)
                    continue;
                part.Transform.localPosition = part.Position;
                part.Transform.localScale = part.Scale;
            }
            displaced = false;
        }
    }
}
