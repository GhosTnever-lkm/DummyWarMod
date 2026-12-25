using System;
using System.IO;
using System.Text;
using BepInEx;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Weapons;
using UnityEngine;

namespace DummyWarMod.Missions
{
    /// <summary>
    /// Persistent Squad Campaign manager: saves/loads BepInEx/config/DummyWarMod_Squad.json
    /// and tracks veteran callsigns, ranks, and battle history across missions.
    /// </summary>
    public sealed class SquadCampaignSystem : MonoBehaviour
    {
        public static SquadCampaignSystem Instance { get; private set; }

        private string savePath;
        public SquadCampaignRoster Roster { get; private set; }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            savePath = Path.Combine(Paths.ConfigPath, "DummyWarMod_Squad.json");
            LoadOrCreate();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void LoadOrCreate()
        {
            try
            {
                if (!string.IsNullOrEmpty(savePath) && File.Exists(savePath))
                {
                    string json = File.ReadAllText(savePath, Encoding.UTF8);
                    Roster = SquadCampaignModel.Deserialize(json);
                }
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("SquadCampaign.Load", ex);
                WeaponLoadoutStore.KeepDamagedFile(savePath);
            }

            if (Roster == null || Roster.Members == null || Roster.Members.Count == 0)
            {
                Roster = SquadCampaignModel.CreateDefaultRoster();
                Save();
            }
        }

        public void Save()
        {
            if (Roster == null || string.IsNullOrEmpty(savePath)) return;
            try
            {
                string tmp = savePath + ".tmp";
                File.WriteAllText(tmp, SquadCampaignModel.Serialize(Roster), new UTF8Encoding(false));
                File.Copy(tmp, savePath, overwrite: true);
                File.Delete(tmp);
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("SquadCampaign.Save", ex);
            }
        }

        public void CompleteMissionAndSave(bool victory, int survivedAllies, int totalKills)
        {
            CompleteMissionAndSaveDetailed(victory, survivedAllies, totalKills, 0, false, 0f);
        }

        public void CompleteMissionAndSaveDetailed(
            bool victory, int survivedAllies, int totalKills, int woundedCount, bool secondaryCompleted, float restHours = 0f)
        {
            if (Roster == null) LoadOrCreate();
            if (Roster == null) return;
            int safeSurvived = survivedAllies < 0 ? 0 : survivedAllies;
            int safeKills = totalKills < 0 ? 0 : totalKills;
            int safeWounded = woundedCount < 0 ? 0 : woundedCount;
            SquadCampaignModel.RecordMissionOutcomeDetailed(Roster, victory, safeSurvived, safeKills, safeWounded, secondaryCompleted);
            float rt = Time.realtimeSinceStartup;
            int seed = (float.IsNaN(rt) || float.IsInfinity(rt) || rt < 0f) ? 1 : (int)(Mathf.Min(rt, 1e6f) * 100f);
            int rec = SquadCampaignModel.RecruitReplacements(Roster, seed);
            if (!float.IsNaN(restHours) && !float.IsInfinity(restHours) && restHours > 0f)
                SquadCampaignModel.ApplyRestRecovery(Roster, Mathf.Clamp(restHours, 0f, 72f));
            Save();
            string sec = secondaryCompleted ? " | Втор. цель: +XP" : "";
            BattleDirector.Instance?.Notice?.Invoke(
                $"[Отряд кампании] Миссий: {Roster.CompletedMissions} | Пополнение: {rec}{sec}");
        }

        public void RestSquad(float restHours)
        {
            if (Roster == null) LoadOrCreate();
            if (Roster == null) return;
            float h = (float.IsNaN(restHours) || float.IsInfinity(restHours) || restHours <= 0f) ? 0f : Mathf.Clamp(restHours, 0f, 72f);
            SquadCampaignModel.ApplyRestRecovery(Roster, h);
            Save();
            BattleDirector.Instance?.Notice?.Invoke(
                $"[Отряд кампании] Отдых {h:0.#} ч: усталость снижена, мораль восстановлена.");
        }

        public string GetCompactSummaryRu()
        {
            if (Roster == null || Roster.Members == null) return "Отряд не создан";
            int alive = 0;
            for (int i = 0; i < Roster.Members.Count; i++)
            {
                if (Roster.Members[i].Alive) alive++;
            }
            return $"Отряд: {alive}/{Roster.Members.Count} | Миссий: {Roster.CompletedMissions} | Потерь: {Roster.TotalLosses}";
        }
    }
}
