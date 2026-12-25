using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using DummyWarMod.TestLab;
using DummyWarMod.Weapons;
using UnityEngine;

namespace DummyWarMod.Missions
{
    /// <summary>
    /// The campaign inside the game: keeps the save file, puts the chosen soldiers into a mission,
    /// watches what happens to them and hands the result to <see cref="CampaignModel"/>.
    /// </summary>
    public sealed class SquadCampaignSystem : MonoBehaviour
    {
        public static SquadCampaignSystem Instance { get; private set; }

        private sealed class Enlisted
        {
            public SquadMemberRecord Record;
            public CombatBrain Brain;
            public SoldierBattleResult Result;
        }

        private readonly List<Enlisted> enlisted = new List<Enlisted>(CampaignModel.TeamSize);
        private List<SquadMemberRecord> team = new List<SquadMemberRecord>();
        private CampaignOption option;
        private string savePath;

        public SquadCampaignRoster Roster { get; private set; }
        /// <summary>Result of the last battle of this session.</summary>
        public CampaignReport LastReport { get; private set; }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            // Automatic test runs must never touch the player's campaign.
            savePath = Path.Combine(Paths.ConfigPath, TestLabConfig.AutoRunEnabled ? "DummyWarMod_Squad.testlab.json" : "DummyWarMod_Squad.json");
            Load();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void Load()
        {
            Roster = null;
            if (File.Exists(savePath))
            {
                try { Roster = SquadCampaignModel.Deserialize(File.ReadAllText(savePath, Encoding.UTF8)); }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("SquadCampaign.Load", ex);
                    WeaponLoadoutStore.KeepDamagedFile(savePath);
                }
            }
            if (Roster == null) Roster = new SquadCampaignRoster();
        }

        public void Save()
        {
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

        public void StartNewCampaign()
        {
            Roster = CampaignModel.StartNew(Roster);
            LastReport = null;
            Save();
        }

        public void TakeRestDay()
        {
            CampaignModel.TakeRestDay(Roster);
            Save();
        }

        /// <summary>The battle for an option of the current stage, with the team fixed as it is now.</summary>
        public MissionDefinition PrepareBattle(CampaignOption chosen)
        {
            option = chosen;
            team = CampaignModel.TeamInOrder(Roster);
            Save();
            return CampaignModel.BuildBattle(Roster, chosen);
        }

        public void Launch(CampaignOption chosen)
        {
            if (CampaignModel.WhyCannotFightRu(Roster) != null) return;
            MissionDirector.LaunchCampaignMission(PrepareBattle(chosen));
        }

        // ---------------------------------------------------------------- battle

        /// <summary>Called when the mission starts placing soldiers, including after a reset of the placement.</summary>
        public void BeginPlacement() => enlisted.Clear();

        public SquadMemberRecord SoldierForSlot(int slot) => slot < team.Count ? team[slot] : null;

        public static CombatBrain.Role DutyFor(SquadMemberRecord m, int slot)
        {
            if (slot == 0) return CombatBrain.Role.Commander;
            switch (m.Role)
            {
                case SquadCampaignModel.RoleGunner: return CombatBrain.Role.Gunner;
                case SquadCampaignModel.RoleSniper: return CombatBrain.Role.Sniper;
                case SquadCampaignModel.RoleMedic: return CombatBrain.Role.Medic;
                default: return CombatBrain.Role.Rifleman;
            }
        }

        /// <summary>Turns a freshly spawned soldier into this member of the squad.</summary>
        public void Enlist(CombatBrain brain, SquadMemberRecord m)
        {
            enlisted.Add(new Enlisted
            {
                Record = m,
                Brain = brain,
                Result = new SoldierBattleResult { SoldierId = m.Id, Alive = true }
            });
            brain.name = m.Callsign;

            string weapon = WeaponCatalog.Get(m.PreferredWeaponId) != null ? m.PreferredWeaponId : SquadCampaignModel.WeaponsFor(m.Role)[0];
            int grenades = Mathf.Max(brain.Grenades, 2) + CampaignModel.GetCombatEffect(Roster, m).ExtraGrenades;
            brain.Equip(weapon, "g17", grenades, brain.GrenadeType != null ? brain.GrenadeType.Id : null);

            TacticalCombatManager mgr = TacticalCombatManager.Instance;
            if (mgr != null) ApplyTo(brain, mgr.GetState(brain));
        }

        /// <summary>
        /// Gives a squad soldier his own character, skill and morale. The tactical state may be created anew
        /// during a battle, so it asks for this every time.
        /// </summary>
        public void ApplyTo(CombatBrain brain, SoldierTacticalState st)
        {
            SquadMemberRecord m = null;
            for (int i = 0; i < enlisted.Count; i++)
            {
                if (enlisted[i].Brain == brain) { m = enlisted[i].Record; break; }
            }
            if (m == null) return;

            SoldierCombatEffect e = CampaignModel.GetCombatEffect(Roster, m);
            int seed = CharacterSeed(m);
            BotTraits traits = CharacterOf(m);
            SoldierSkillProfile skills = BotPersonalityModel.GenerateSkillProfile(seed, in traits);
            skills.AimErrorMultiplier = Mathf.Clamp(skills.AimErrorMultiplier * e.AimErrorMult, 0.55f, 1.7f);
            skills.ReactionDelaySec = Mathf.Clamp(skills.ReactionDelaySec * e.ReactionMult, 0.08f, 0.85f);
            float bravery = Mathf.Clamp(brain.Bravery + (traits.Aggression - traits.SelfPreservation) * 0.16f + e.BraveryAdd, 0.30f, 0.98f);

            st.Traits = traits;
            st.Skills = skills;
            st.Morale = new MoraleModel(e.StartMorale, bravery);
            st.StyleRuntime = new BotStyleRuntime(seed, in traits);
        }

        private static int CharacterSeed(SquadMemberRecord m) => m.Id * 7919 + 17;

        public static BotTraits CharacterOf(SquadMemberRecord m)
            => BotPersonalityModel.GenerateTraits(CharacterSeed(m), m.Role == SquadCampaignModel.RoleCommander, m.Role == SquadCampaignModel.RoleMedic);

        /// <summary>Remembers the latest state of each soldier: bodies may be cleaned up before the battle ends.</summary>
        public void TrackBattle()
        {
            for (int i = 0; i < enlisted.Count; i++)
            {
                Enlisted s = enlisted[i];
                if (s.Brain == null) continue;
                s.Result.Alive = s.Brain.Alive;
                s.Result.Captured = s.Brain.Captive != CombatBrain.Captivity.None;
                s.Result.Kills = s.Brain.Kills;
                s.Result.Severity = s.Brain.Severity;
            }
        }

        public void FinishBattle(bool victory, bool secondaryCompleted)
        {
            if (option == null) return;
            TrackBattle();
            var results = new List<SoldierBattleResult>(enlisted.Count);
            foreach (Enlisted s in enlisted) results.Add(s.Result);
            LastReport = CampaignModel.FinishBattle(Roster, option, results, victory, secondaryCompleted);
            option = null;
            Save();
        }
    }
}
