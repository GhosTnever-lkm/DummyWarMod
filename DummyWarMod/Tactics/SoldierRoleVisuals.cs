using CombatSandbox;
using CombatSandbox.Demo;
using UnityEngine;
using UnityEngine.Rendering;

namespace DummyWarMod.Tactics
{
    public static class SoldierRoleVisuals
    {
        private const string RoleMarkerName = "DW_RoleMarker";
        private const string PowBindTieName = "DW_PowBindTie";
        private const string PowWhiteBandName = "DW_PowWhiteBand";

        private static Shader cachedShader;
        private static Mesh cachedCube;
        private static Mesh cachedCylinder;
        private static Mesh cachedBadge;
        private static Material matTeamAlpha, matTeamBravo, matWhite, matRedCross, matGold, matAntenna, matZipTie;

        private static void EnsureAssets()
        {
            if (cachedShader == null) cachedShader = Shader.Find("Standard") ?? Shader.Find("Diffuse");
            if (cachedCube == null) { var t = GameObject.CreatePrimitive(PrimitiveType.Cube); cachedCube = t.GetComponent<MeshFilter>().sharedMesh; Object.Destroy(t); }
            if (cachedCylinder == null) { var t = GameObject.CreatePrimitive(PrimitiveType.Cylinder); cachedCylinder = t.GetComponent<MeshFilter>().sharedMesh; Object.Destroy(t); }
            if (cachedBadge == null)
            {
                // Shared low-poly rounded backplate, purely decorative and without a collider.
                cachedBadge = FleshMeshes.RoundedBox(Vector3.one, 0.12f, 4);
                cachedBadge.name = "DW_Role_StitchedBadge";
                cachedBadge.hideFlags = HideFlags.HideAndDontSave;
            }
            if (matTeamAlpha == null) matTeamAlpha = MakeMat("DW_Role_TeamAlpha", new Color(0.18f, 0.44f, 0.78f), 0.12f);
            if (matTeamBravo == null) matTeamBravo = MakeMat("DW_Role_TeamBravo", new Color(0.76f, 0.22f, 0.18f), 0.12f);
            if (matWhite == null) matWhite = MakeMat("DW_Role_White", new Color(0.92f, 0.92f, 0.90f), 0.08f);
            if (matRedCross == null) matRedCross = MakeMat("DW_Role_RedCross", new Color(0.84f, 0.12f, 0.12f), 0.10f);
            if (matGold == null) matGold = MakeMat("DW_Role_Gold", new Color(0.76f, 0.64f, 0.35f), 0.12f);
            if (matAntenna == null) matAntenna = MakeMat("DW_Role_Antenna", new Color(0.14f, 0.14f, 0.16f), 0.30f, 0.45f);
            if (matZipTie == null) matZipTie = MakeMat("DW_Pow_ZipTie", new Color(0.16f, 0.16f, 0.18f), 0.15f);
        }

        private static Material MakeMat(string name, Color color, float gloss, float metallic = 0f)
        {
            var m = new Material(cachedShader) { name = name, color = color, enableInstancing = true, hideFlags = HideFlags.HideAndDontSave };
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", gloss);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
            return m;
        }

        private static GameObject AddPart(Transform parent, string name, Mesh mesh, Vector3 pos, Vector3 scale, Material mat, Vector3 euler = default)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            if (euler.sqrMagnitude > 0.0001f) go.transform.localRotation = Quaternion.Euler(euler);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return go;
        }

        private static RagdollBody GetRagdoll(CombatBrain brain) => (brain != null && brain.Body != null) ? brain.Body.Body : null;

        public static void EnsureRoleMarkers(CombatBrain brain, int team, CombatBrain.Role role)
        {
            RagdollBody rag = GetRagdoll(brain);
            if (rag == null || rag.Chest == null) return;
            Transform chestTf = rag.Chest.transform;
            if (chestTf.Find(RoleMarkerName) != null) return;
            EnsureAssets();
            Material teamMat = (team == 0) ? matTeamAlpha : matTeamBravo;
            var sentinel = new GameObject(RoleMarkerName);
            sentinel.transform.SetParent(chestTf, false);
            if (rag.UpperArms != null)
                for (int i = 0; i < rag.UpperArms.Length && i < 2; i++)
                    if (rag.UpperArms[i] != null && rag.UpperArms[i].transform.Find(RoleMarkerName + "_Arm") == null)
                        AddPart(rag.UpperArms[i].transform, RoleMarkerName + "_Arm", cachedCylinder, new Vector3(0f, 0.055f, 0f), new Vector3(0.146f, 0.028f, 0.146f), teamMat);
            if (role == CombatBrain.Role.Medic)
            {
                if (rag.UpperArms != null && rag.UpperArms.Length > 1 && rag.UpperArms[1] != null)
                {
                    Transform rArm = rag.UpperArms[1].transform;
                    AddPart(rArm, RoleMarkerName + "_MedPatch", cachedBadge, new Vector3(0.074f, 0.055f, 0f), new Vector3(0.008f, 0.068f, 0.068f), matWhite);
                    AddPart(rArm, RoleMarkerName + "_MedCrossV", cachedCube, new Vector3(0.079f, 0.055f, 0f), new Vector3(0.006f, 0.048f, 0.016f), matRedCross);
                    AddPart(rArm, RoleMarkerName + "_MedCrossH", cachedCube, new Vector3(0.079f, 0.055f, 0f), new Vector3(0.006f, 0.016f, 0.048f), matRedCross);
                }
                if (rag.Head != null)
                {
                    Transform headTf = rag.Head.transform;
                    AddPart(headTf, RoleMarkerName + "_MedHelmBg", cachedBadge, new Vector3(0f, 0.095f, 0.118f), new Vector3(0.054f, 0.054f, 0.010f), matWhite);
                    AddPart(headTf, RoleMarkerName + "_MedHelmV", cachedCube, new Vector3(0f, 0.095f, 0.123f), new Vector3(0.014f, 0.040f, 0.006f), matRedCross);
                    AddPart(headTf, RoleMarkerName + "_MedHelmH", cachedCube, new Vector3(0f, 0.095f, 0.123f), new Vector3(0.040f, 0.014f, 0.006f), matRedCross);
                }
            }
            else if (role == CombatBrain.Role.Commander)
            {
                Transform sTf = sentinel.transform;
                AddPart(sTf, RoleMarkerName + "_ChevL", cachedBadge, new Vector3(-0.020f, 0.095f, 0.129f), new Vector3(0.046f, 0.012f, 0.008f), matGold, new Vector3(0f, 0f, 28f));
                AddPart(sTf, RoleMarkerName + "_ChevR", cachedBadge, new Vector3(0.020f, 0.095f, 0.129f), new Vector3(0.046f, 0.012f, 0.008f), matGold, new Vector3(0f, 0f, -28f));
                AddPart(sTf, RoleMarkerName + "_RadioBox", cachedCube, new Vector3(-0.095f, 0.04f, -0.140f), new Vector3(0.068f, 0.115f, 0.042f), matAntenna);
                AddPart(sTf, RoleMarkerName + "_RadioAnt", cachedCylinder, new Vector3(-0.095f, 0.255f, -0.142f), new Vector3(0.010f, 0.185f, 0.010f), matAntenna);
            }
        }

        public static void SetPowBoundVisuals(CombatBrain brain, bool bound)
        {
            RagdollBody rag = GetRagdoll(brain);
            if (rag == null) return;
            if (rag.Forearms != null)
                for (int i = 0; i < rag.Forearms.Length && i < 2; i++)
                    if (rag.Forearms[i] != null)
                    {
                        Transform t = rag.Forearms[i].transform; Transform ex = t.Find(PowBindTieName);
                        if (bound) { if (ex == null) { EnsureAssets(); AddPart(t, PowBindTieName, cachedCylinder, new Vector3(0f, -0.155f, 0f), new Vector3(0.118f, 0.018f, 0.118f), matZipTie); } else ex.gameObject.SetActive(true); }
                        else if (ex != null) Object.Destroy(ex.gameObject);
                    }
            if (rag.UpperArms != null && rag.UpperArms.Length > 0 && rag.UpperArms[0] != null)
            {
                Transform t = rag.UpperArms[0].transform; Transform ex = t.Find(PowWhiteBandName);
                if (bound) { if (ex == null) { EnsureAssets(); AddPart(t, PowWhiteBandName, cachedCylinder, new Vector3(0f, -0.025f, 0f), new Vector3(0.150f, 0.032f, 0.150f), matWhite); } else ex.gameObject.SetActive(true); }
                else if (ex != null) Object.Destroy(ex.gameObject);
            }
        }

        public static void ClearCaches()
        {
            if (matTeamAlpha != null) { Object.Destroy(matTeamAlpha); matTeamAlpha = null; }
            if (matTeamBravo != null) { Object.Destroy(matTeamBravo); matTeamBravo = null; }
            if (matWhite != null) { Object.Destroy(matWhite); matWhite = null; }
            if (matRedCross != null) { Object.Destroy(matRedCross); matRedCross = null; }
            if (matGold != null) { Object.Destroy(matGold); matGold = null; }
            if (matAntenna != null) { Object.Destroy(matAntenna); matAntenna = null; }
            if (matZipTie != null) { Object.Destroy(matZipTie); matZipTie = null; }
            if (cachedBadge != null) { Object.Destroy(cachedBadge); cachedBadge = null; }
            cachedCube = null; cachedCylinder = null; cachedShader = null;
        }
    }
}
