using System;
using System.IO;
using System.Text;
using BepInEx;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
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
                    Roster = JsonUtility.FromJson<SquadCampaignRoster>(json);
                }
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("SquadCampaign.Load", ex);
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
                string json = JsonUtility.ToJson(Roster, prettyPrint: true);
                File.WriteAllText(savePath, json, new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("SquadCampaign.Save", ex);
            }
        }

        public void CompleteMissionAndSave(bool victory, int survivedAllies, int totalKills)
        {
            if (Roster == null) LoadOrCreate();
            SquadCampaignModel.RecordMissionOutcome(Roster, victory, survivedAllies, totalKills);
            int rec = SquadCampaignModel.RecruitReplacements(Roster, (int)(Time.realtimeSinceStartup * 100f));
            Save();
            BattleDirector.Instance?.Notice?.Invoke(
                $"[Отряд кампании] Миссий: {Roster.CompletedMissions} | Пополнение: {rec}");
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
