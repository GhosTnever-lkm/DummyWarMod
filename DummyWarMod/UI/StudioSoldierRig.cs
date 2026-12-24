using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Optimization;
using UnityEngine;

namespace DummyWarMod.UI
{
    /// <summary>
    /// The complete in-game soldier (face, eyes, hands, uniform) for the studio, posed with real joints:
    /// a forward pass for the stance, then two-bone arms that end with the palms on the weapon.
    /// All positions are in the space of the figure's parent.
    /// </summary>
    internal sealed class StudioSoldierRig
    {
        internal struct HandTarget
        {
            public Vector3 Palm;     // where the middle of the hand goes
            public Vector3 Fingers;  // where the fingers point
            public Vector3 Thumb;    // where the thumb side faces
        }

        internal GameObject Figure;
        internal Transform Head, Chest, Pelvis;

        private PartPose.Rig rig;
        private Vector3[] pos;
        private Quaternion[] rot;
        private bool[] done;
        private readonly Dictionary<int, Quaternion> turns = new Dictionary<int, Quaternion>();
        private Vector3 origin;

        internal static StudioSoldierRig Build(Transform parent, UniformCatalog.Entry uniform)
        {
            UniformCatalog catalog = Factions.Catalog;
            GameObject prefab = catalog ? catalog.Soldier : null;
            if (!prefab || uniform == null || !uniform.Model) return null;

            var made = new StudioSoldierRig { Figure = SoldierPreview.Mannequin(prefab, parent) };
            RagdollBody body = made.Figure.GetComponent<RagdollBody>();
            made.rig = PartPose.Make(body);
            foreach (Rigidbody part in made.rig.Bodies)
                if (part) part.interpolation = RigidbodyInterpolation.None;
            UniformSkin skin = UniformSkin.Wear(made.Figure, uniform, prefab.GetComponent<RagdollBody>());
            // Its LOD follows the battle camera, half a kilometre away: it would swap in the coarse mesh.
            if (skin) skin.enabled = false;

            made.Head = body.Head.transform;
            made.Chest = body.Chest.transform;
            made.Pelvis = body.Pelvis.transform;
            SoldierLook.UpgradeHelmet(made.Head);
            Transform surface = made.Head.Find("Surface");
            Renderer face = surface ? surface.GetComponent<Renderer>() : null;
            made.Figure.AddComponent<Eyes>().BuildStill(made.Head, face ? face.sharedMaterial : null, 5);

            made.origin = made.Figure.transform.localPosition;
            made.Stand();
            // The parts keep their rigidbodies, and physics writes its own pose back: ours is laid again every frame.
            made.Figure.AddComponent<PoseKeeper>().Owner = made;
            return made;
        }

        private sealed class PoseKeeper : MonoBehaviour
        {
            internal StudioSoldierRig Owner;
            private void LateUpdate() => Owner?.Apply();
        }

        private void Apply()
        {
            for (int i = 0; i < rig.Parts.Length; i++)
                if (rig.Parts[i]) rig.Parts[i].SetLocalPositionAndRotation(pos[i], rot[i]);
        }

        private int Index(string part) => rig.ByName.TryGetValue(part, out int i) ? i : -1;

        private void Turn(string part, float x, float y, float z)
        {
            int i = Index(part);
            if (i >= 0) turns[i] = Quaternion.Euler(x, y, z);
        }

        private void Stand()
        {
            Turn("Chest", 3f, 10f, 0f);
            Turn("Head", 2f, -10f, 0f);
            Turn("Left thigh", -7f, -4f, -4f);
            Turn("Left shin", 7f, 0f, 2f);
            Turn("Left foot", 0f, -8f, 2f);
            Turn("Right thigh", 4f, 6f, 4f);
            Turn("Right shin", 3f, 0f, -2f);
            Turn("Right foot", -7f, 10f, -2f);

            int n = rig.Parts.Length;
            pos = new Vector3[n];
            rot = new Quaternion[n];
            done = new bool[n];
            for (int i = 0; i < n; i++) Place(i);
            Apply();
        }

        private void Place(int i)
        {
            if (done[i]) return;
            done[i] = true;
            Quaternion turn = turns.TryGetValue(i, out Quaternion q) ? q : Quaternion.identity;
            int p = rig.Parent[i];
            if (p < 0)
            {
                pos[i] = rig.RestPos[i];
                rot[i] = rig.RestRot[i] * turn;
                return;
            }
            Place(p);
            Quaternion back = Quaternion.Inverse(rig.RestRot[p]);
            Quaternion own = back * rig.RestRot[i];
            Vector3 joint = pos[p] + rot[p] * (back * (rig.RestPos[i] - rig.RestPos[p]) + own * rig.Anchor[i]);
            rot[i] = rot[p] * own * turn;
            pos[i] = joint - rot[i] * rig.Anchor[i];
        }

        private Vector3 RestJoint(int i) => rig.RestPos[i] + rig.RestRot[i] * rig.Anchor[i];

        private static Quaternion Frame(Vector3 along, Vector3 front)
        {
            Vector3 f = Vector3.ProjectOnPlane(front, along);
            if (f.sqrMagnitude < 1e-6f) f = Vector3.ProjectOnPlane(Vector3.up, along);
            if (f.sqrMagnitude < 1e-6f) f = Vector3.ProjectOnPlane(Vector3.forward, along);
            return ModCameraUtil.SafeLookRotation(f.normalized, -along);
        }

        private void Lay(int i, Vector3 joint, Vector3 restAlong, Vector3 along, Vector3 front)
        {
            Quaternion toRest = Quaternion.Inverse(rig.RestRot[i]);
            rot[i] = Frame(along, front) * Quaternion.Inverse(Frame((toRest * restAlong).normalized, toRest * Vector3.forward));
            pos[i] = joint - rot[i] * rig.Anchor[i];
            rig.Parts[i].SetLocalPositionAndRotation(pos[i], rot[i]);
        }

        /// <summary>Puts one hand on its target. Returns how far short the arm falls (m), 0 when it reaches.</summary>
        internal float Reach(bool left, HandTarget t, bool apply)
        {
            string side = left ? "Left " : "Right ";
            int u = Index(side + "upper arm"), f = Index(side + "forearm"), h = Index(side + "hand");
            if (u < 0 || f < 0 || h < 0) return 0f;

            Vector3 restShoulder = RestJoint(u), restElbow = RestJoint(f), restWrist = RestJoint(h);
            Vector3 shoulder = pos[u] + rot[u] * rig.Anchor[u];
            float a = Vector3.Distance(restShoulder, restElbow), b = Vector3.Distance(restElbow, restWrist);
            Vector3 restHand = rig.RestPos[h] - restWrist;
            float palm = restHand.magnitude;
            Vector3 goal = t.Palm - origin;
            Vector3 fingers = t.Fingers.normalized;
            Vector3 pole = new Vector3(left ? -0.45f : 0.75f, -1f, left ? 0.05f : -0.25f);

            Vector3 elbow = shoulder, wrist = goal;
            float shortBy = 0f;
            for (int pass = 0; pass < 4; pass++)
            {
                wrist = goal - fingers * palm;
                Vector3 line = wrist - shoulder;
                float d = line.magnitude, most = (a + b) * 0.985f;
                shortBy = Mathf.Max(0f, d - most);
                Vector3 dir = line / Mathf.Max(1e-4f, d);
                d = Mathf.Clamp(d, Mathf.Abs(a - b) + 0.02f, most);
                wrist = shoulder + dir * d;
                float along = (a * a - b * b + d * d) / (2f * d);
                Vector3 bend = Vector3.ProjectOnPlane(pole, dir).normalized;
                elbow = shoulder + dir * along + bend * Mathf.Sqrt(Mathf.Max(0f, a * a - along * along));
                // A wrist bends about 50 degrees at most from the forearm.
                fingers = Vector3.RotateTowards((wrist - elbow).normalized, t.Fingers.normalized, 0.85f, 0f);
            }
            if (!apply) return shortBy;

            Vector3 upper = (elbow - shoulder).normalized, fore = (wrist - elbow).normalized;
            Lay(u, shoulder, restElbow - restShoulder, upper, fore);
            Lay(f, elbow, restWrist - restElbow, fore, Vector3.Slerp(-upper, t.Thumb.normalized, 0.5f));
            Lay(h, wrist, restHand, fingers, t.Thumb);
            return shortBy;
        }
    }
}
