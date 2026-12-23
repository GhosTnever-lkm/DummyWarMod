using System;
using System.Collections.Generic;

namespace DummyWarMod.Simulation
{
    public struct AiPickupEligibilityInput
    {
        public bool IsAlive;
        public bool IsPlayerControlled;
        public bool IsArmed;
        public bool IsWalking;
        public bool CanHoldRifle;
        public bool InVehicle;
        public bool IsCaptive;
        public bool IsThrowing;
        public bool IsPickingUp;
        public bool IsHoldingWound;
        public bool IsAiding;
        public bool IsTreating;
        public bool IsPiloting;
        public bool HasDraggingOrPatient;
        public bool HasDroneOrBomber;
        public bool HasBlockingWoundOrArmInjury;
        public bool PoseBlocksWeapon;
        public bool HasOwnUsableStowedOrSlungWeapon;
    }

    /// <summary>
    /// Prevents AI bots clustered near wounded/dead soldiers and loose guns from entering
    /// drop-pickup-drop ping-pong loops via strict eligibility gates, per-bot cooldowns,
    /// per-bot recently-dropped weapon ignore rings, and exclusive per-weapon claims.
    /// Zero Unity dependencies.
    /// </summary>
    public sealed class WeaponPickupArbiterModel
    {
        public const float BotPickupCooldownSec = 5.0f;
        public const float DroppedWeaponIgnoreSec = 15.0f;
        public const float WeaponClaimDurationSec = 6.0f;
        public const int MaxIgnoredPerBot = 6;

        private struct IgnoredWeaponEntry
        {
            public int WeaponId;
            public float IgnoreUntil;
        }

        private sealed class BotMemory
        {
            public float CooldownUntil = -1000f;
            public readonly IgnoredWeaponEntry[] Ignored = new IgnoredWeaponEntry[MaxIgnoredPerBot];
            public int NextWriteIndex;
        }

        private struct WeaponClaim
        {
            public int BotId;
            public float ExpiresAt;
        }

        private readonly Dictionary<int, BotMemory> botMemories = new Dictionary<int, BotMemory>(64);
        private readonly Dictionary<int, WeaponClaim> weaponClaims = new Dictionary<int, WeaponClaim>(32);

        public static bool IsBotEligible(in AiPickupEligibilityInput input)
        {
            if (!input.IsAlive || input.IsPlayerControlled || input.IsArmed) return false;
            if (!input.IsWalking || !input.CanHoldRifle || input.InVehicle || input.IsCaptive) return false;
            if (input.IsThrowing || input.IsPickingUp || input.IsHoldingWound) return false;
            if (input.IsAiding || input.IsTreating || input.IsPiloting) return false;
            if (input.HasDraggingOrPatient || input.HasDroneOrBomber) return false;
            if (input.HasBlockingWoundOrArmInjury || input.PoseBlocksWeapon) return false;
            if (input.HasOwnUsableStowedOrSlungWeapon) return false;
            return true;
        }

        public bool CanBotScavengeFloorWeapon(in AiPickupEligibilityInput input, int botId, float now)
        {
            if (!IsBotEligible(input)) return false;
            if (botMemories.TryGetValue(botId, out BotMemory mem) && now < mem.CooldownUntil)
                return false;
            return true;
        }

        public bool IsWeaponIgnoredByBot(int botId, int weaponId, float now)
        {
            if (weaponId == 0) return true;
            if (!botMemories.TryGetValue(botId, out BotMemory mem)) return false;
            for (int i = 0; i < MaxIgnoredPerBot; i++)
            {
                if (mem.Ignored[i].WeaponId == weaponId && now < mem.Ignored[i].IgnoreUntil)
                    return true;
            }
            return false;
        }

        public bool CanBotTargetWeapon(int botId, int weaponId, float now)
        {
            if (weaponId == 0) return false;
            if (IsWeaponIgnoredByBot(botId, weaponId, now)) return false;
            if (weaponClaims.TryGetValue(weaponId, out WeaponClaim claim))
            {
                if (now < claim.ExpiresAt && claim.BotId != botId)
                    return false;
            }
            return true;
        }

        public bool TryClaimWeapon(int botId, int weaponId, float now)
        {
            if (botId == 0 || weaponId == 0) return false;
            if (!CanBotTargetWeapon(botId, weaponId, now)) return false;
            weaponClaims[weaponId] = new WeaponClaim
            {
                BotId = botId,
                ExpiresAt = now + WeaponClaimDurationSec
            };
            return true;
        }

        public void ReleaseWeaponClaim(int weaponId)
        {
            if (weaponId == 0) return;
            weaponClaims.Remove(weaponId);
        }

        public void ReleaseBotClaims(int botId)
        {
            if (weaponClaims.Count == 0) return;
            List<int> toRemove = null;
            foreach (var kv in weaponClaims)
            {
                if (kv.Value.BotId == botId)
                {
                    if (toRemove == null) toRemove = new List<int>(2);
                    toRemove.Add(kv.Key);
                }
            }
            if (toRemove != null)
            {
                for (int i = 0; i < toRemove.Count; i++)
                    weaponClaims.Remove(toRemove[i]);
            }
        }

        public void RecordBotDroppedWeapon(int botId, int weaponId, float now)
        {
            if (botId == 0 || weaponId == 0) return;
            BotMemory mem = GetOrCreateBotMemory(botId);
            float until = now + DroppedWeaponIgnoreSec;
            for (int i = 0; i < MaxIgnoredPerBot; i++)
            {
                if (mem.Ignored[i].WeaponId == weaponId)
                {
                    mem.Ignored[i].IgnoreUntil = Math.Max(mem.Ignored[i].IgnoreUntil, until);
                    return;
                }
            }
            mem.Ignored[mem.NextWriteIndex] = new IgnoredWeaponEntry
            {
                WeaponId = weaponId,
                IgnoreUntil = until
            };
            mem.NextWriteIndex = (mem.NextWriteIndex + 1) % MaxIgnoredPerBot;
        }

        public void RecordBotPickedUpWeapon(int botId, int pickedWeaponId, int droppedOldWeaponId, float now)
        {
            if (botId == 0) return;
            BotMemory mem = GetOrCreateBotMemory(botId);
            mem.CooldownUntil = now + BotPickupCooldownSec;
            if (pickedWeaponId != 0)
            {
                weaponClaims.Remove(pickedWeaponId);
            }
            if (droppedOldWeaponId != 0 && droppedOldWeaponId != pickedWeaponId)
            {
                RecordBotDroppedWeapon(botId, droppedOldWeaponId, now);
            }
        }

        public float GetBotCooldownRemaining(int botId, float now)
        {
            if (!botMemories.TryGetValue(botId, out BotMemory mem)) return 0f;
            float rem = mem.CooldownUntil - now;
            return rem > 0f ? rem : 0f;
        }

        public void Prune(float now)
        {
            if (weaponClaims.Count > 0)
            {
                List<int> expiredClaims = null;
                foreach (var kv in weaponClaims)
                {
                    if (now >= kv.Value.ExpiresAt)
                    {
                        if (expiredClaims == null) expiredClaims = new List<int>(8);
                        expiredClaims.Add(kv.Key);
                    }
                }
                if (expiredClaims != null)
                {
                    for (int i = 0; i < expiredClaims.Count; i++)
                        weaponClaims.Remove(expiredClaims[i]);
                }
            }

            if (botMemories.Count > 128)
            {
                List<int> staleBots = null;
                foreach (var kv in botMemories)
                {
                    BotMemory mem = kv.Value;
                    if (now < mem.CooldownUntil) continue;
                    bool hasActiveIgnore = false;
                    for (int i = 0; i < MaxIgnoredPerBot; i++)
                    {
                        if (mem.Ignored[i].WeaponId != 0 && now < mem.Ignored[i].IgnoreUntil)
                        {
                            hasActiveIgnore = true;
                            break;
                        }
                    }
                    if (!hasActiveIgnore)
                    {
                        if (staleBots == null) staleBots = new List<int>(16);
                        staleBots.Add(kv.Key);
                    }
                }
                if (staleBots != null)
                {
                    for (int i = 0; i < staleBots.Count; i++)
                        botMemories.Remove(staleBots[i]);
                }
            }
        }

        public void Reset()
        {
            botMemories.Clear();
            weaponClaims.Clear();
        }

        private BotMemory GetOrCreateBotMemory(int botId)
        {
            if (!botMemories.TryGetValue(botId, out BotMemory mem))
            {
                mem = new BotMemory();
                botMemories[botId] = mem;
            }
            return mem;
        }
    }
}
