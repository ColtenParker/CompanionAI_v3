using System;
using System.Collections.Generic;
using Kingmaker.Blueprints;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Mechanics.Actions;
using CompanionAI_v3.Data;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Core
{
    public static class AllyStateCache
    {
        #region Data Structures

        public struct AllyState
        {
            public BaseUnitEntity Unit;
            public string UnitId;
            public float CurrentHP;
            public float MaxHP;
            public float HPPercent;
            public bool IsConscious;

            public HashSet<string> MasterPsychicBuffGuids;

            public HashSet<string> ActiveBuffGuids;
        }

        #endregion

        #region State

        private static readonly Dictionary<string, AllyState> _states = new Dictionary<string, AllyState>();
        private static BaseUnitEntity _master;
        private static readonly HashSet<string> _masterWarpRelayBuffGuids = new HashSet<string>();
        private static int _masterWarpRelayBuffCount;
        private static bool _initialized;

        private static readonly Dictionary<string, List<BuffMapping>> _abilityToBuffs = new Dictionary<string, List<BuffMapping>>();

        private struct BuffMapping
        {
            public string BuffBlueprintGuid;
            public BlueprintBuff Blueprint;
        }

        #endregion

        #region Lifecycle

        public static void Refresh(BaseUnitEntity master, List<BaseUnitEntity> allies)
        {
            _states.Clear();
            _master = master;

            if (master == null || allies == null)
            {
                _initialized = false;
                return;
            }

            DiscoverMasterWarpRelayBuffs(master);

            for (int i = 0; i < allies.Count; i++)
            {
                var ally = allies[i];
                if (ally == null || ally == master) continue;
                if (FamiliarAPI.IsFamiliar(ally)) continue;
                if (!ally.IsConscious) continue;

                var state = BuildAllyState(master, ally);
                _states[ally.UniqueId] = state;
            }

            _initialized = true;

            Log.Engine.Debug($"[AllyStateCache] Refreshed: {_states.Count} allies, " +
                $"{_masterWarpRelayBuffCount} master WR buff types, " +
                $"coverage={GetPsychicBuffCoverage():P0}");
        }

        public static void Clear()
        {
            _states.Clear();
            _master = null;
            _masterWarpRelayBuffGuids.Clear();
            _masterWarpRelayBuffCount = 0;
            _initialized = false;
        }

        #endregion

        #region Master Ability Discovery

        private static void DiscoverMasterWarpRelayBuffs(BaseUnitEntity master)
        {
            _masterWarpRelayBuffGuids.Clear();
            _masterWarpRelayBuffCount = 0;

            var rawFacts = master.Abilities?.RawFacts;
            if (rawFacts == null) return;

            for (int i = 0; i < rawFacts.Count; i++)
            {
                try
                {
                    var abilityData = rawFacts[i].Data;
                    if (abilityData?.Blueprint == null) continue;

                    if (!abilityData.Blueprint.CanTargetFriends) continue;

                    if (abilityData.Blueprint.CanTargetEnemies) continue;

                    if (!FamiliarAbilities.IsWarpRelayTarget(abilityData)) continue;

                    string guid = abilityData.Blueprint.AssetGuid?.ToString();
                    if (!string.IsNullOrEmpty(guid) && _masterWarpRelayBuffGuids.Add(guid))
                    {
                        _masterWarpRelayBuffCount++;
                        Log.Engine.Debug($"[AllyStateCache] WR buff discovered: {abilityData.Name} ({guid})");
                    }
                }
                catch (Exception ex)
                {
                    Log.Engine.Error(ex, $"[AllyStateCache] DiscoverWRBuffs error");
                }
            }

            Log.Engine.Debug($"[AllyStateCache] Master {master.CharacterName}: {_masterWarpRelayBuffCount} Warp Relay buff types");
        }

        #endregion

        #region Per-Ally State Building

        private static AllyState BuildAllyState(BaseUnitEntity master, BaseUnitEntity ally)
        {
            var state = new AllyState
            {
                Unit = ally,
                UnitId = ally.UniqueId,
                CurrentHP = ally.Health?.HitPointsLeft ?? 0,
                MaxHP = ally.Health?.MaxHitPoints ?? 1,
                IsConscious = ally.IsConscious,
                MasterPsychicBuffGuids = new HashSet<string>(),
                ActiveBuffGuids = new HashSet<string>()
            };
            state.HPPercent = state.MaxHP > 0 ? state.CurrentHP / state.MaxHP : 0f;

            if (ally.Buffs == null) return state;

            foreach (var buff in ally.Buffs)
            {
                if (buff?.Blueprint == null) continue;

                string buffBpGuid = buff.Blueprint.AssetGuid?.ToString();
                if (!string.IsNullOrEmpty(buffBpGuid))
                    state.ActiveBuffGuids.Add(buffBpGuid);

                if (buff.Context?.MaybeCaster == master)
                {
                    var sourceAbility = buff.Context.SourceAbility;
                    if (sourceAbility != null && sourceAbility.IsPsykerAbility && sourceAbility.CanTargetFriends)
                    {
                        string abilityGuid = sourceAbility.AssetGuid?.ToString();
                        if (!string.IsNullOrEmpty(abilityGuid))
                            state.MasterPsychicBuffGuids.Add(abilityGuid);
                    }
                }
            }

            return state;
        }

        #endregion

        #region Public API — Psychic Buff Coverage

        /// <summary>
        ///
        ///
        /// </summary>
        public static float GetPsychicBuffCoverage()
        {
            if (!_initialized || _masterWarpRelayBuffCount == 0 || _states.Count == 0)
                return 0f;

            int totalInstances = 0;
            int consciousAllies = 0;

            foreach (var kvp in _states)
            {
                var state = kvp.Value;
                if (!state.IsConscious) continue;
                consciousAllies++;

                foreach (var wrGuid in _masterWarpRelayBuffGuids)
                {
                    if (state.MasterPsychicBuffGuids.Contains(wrGuid))
                        totalInstances++;
                }
            }

            int maxPossible = consciousAllies * _masterWarpRelayBuffCount;
            return maxPossible > 0 ? (float)totalInstances / maxPossible : 0f;
        }

        public static int MasterWarpRelayBuffCount => _masterWarpRelayBuffCount;

        public static bool IsBuffPhaseNeeded()
        {
            return _initialized && _masterWarpRelayBuffCount > 0 && GetPsychicBuffCoverage() < 0.6f;
        }

        public static int CountAlliesNeedingWarpRelayBuff(string abilityGuid)
        {
            if (!_initialized || string.IsNullOrEmpty(abilityGuid)) return 0;

            int count = 0;
            foreach (var kvp in _states)
            {
                var state = kvp.Value;
                if (!state.IsConscious) continue;
                if (!state.MasterPsychicBuffGuids.Contains(abilityGuid))
                    count++;
            }
            return count;
        }

        #endregion

        #region Public API — Buff Query

        private static List<BuffMapping> GetBuffMappings(AbilityData ability)
        {
            string abilityGuid = ability.Blueprint?.AssetGuid?.ToString();
            if (string.IsNullOrEmpty(abilityGuid)) return null;

            if (_abilityToBuffs.TryGetValue(abilityGuid, out var cached))
                return cached;

            var mappings = new List<BuffMapping>();
            try
            {
                var runAction = BlueprintCache.GetCachedRunAction(ability.Blueprint);
                if (runAction?.Actions?.Actions != null)
                {
                    for (int i = 0; i < runAction.Actions.Actions.Length; i++)
                    {
                        if (runAction.Actions.Actions[i] is ContextActionApplyBuff applyBuff && applyBuff.Buff != null)
                        {
                            string bpGuid = applyBuff.Buff.AssetGuid?.ToString();
                            if (!string.IsNullOrEmpty(bpGuid))
                            {
                                mappings.Add(new BuffMapping
                                {
                                    BuffBlueprintGuid = bpGuid,
                                    Blueprint = applyBuff.Buff
                                });
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[AllyStateCache] GetBuffMappings error for {ability.Name}");
            }

            _abilityToBuffs[abilityGuid] = mappings;
            return mappings;
        }

        /// <summary>
        /// True when the buffs this ability applies are already on the unit, so casting it again adds nothing. For a free,
        /// once-per-combat ability, a buff that stacks by rank (StackingType.Rank, MaxRank above 1) counts only at its maximum
        /// rank: the one cast costs nothing and adds ranks. Furious Recital re-applies Zeal, which every Ministorum Crusader
        /// carries from combat start at rank 1 of 100; reading it as "already has" made the free cast (with its momentum) look
        /// pointless. Everything else keeps the plain presence test: a repeatable free cast (Tactician's Fervour damages its
        /// caster) or a paid one must not be re-bought every turn.
        /// </summary>
        public static bool HasBuff(BaseUnitEntity unit, AbilityData ability)
        {
            if (unit == null || ability?.Blueprint == null) return false;

            var mappings = GetBuffMappings(ability);
            if (mappings == null || mappings.Count == 0) return false;

            try
            {
                bool cached = _states.TryGetValue(unit.UniqueId, out var state) && _initialized;
                bool freeOncePerCombat = CombatAPI.GetEffectiveAPCost(ability) <= 0f
                    && ability.Blueprint.GetComponent<WarhammerCooldown>()?.UntilEndOfCombat == true;
                for (int i = 0; i < mappings.Count; i++)
                {
                    var blueprint = mappings[i].Blueprint;
                    if (blueprint != null && blueprint.Stacking == StackingType.Rank && blueprint.MaxRank > 1 && freeOncePerCombat)
                    {
                        var live = unit.Buffs.GetBuff(blueprint);
                        if (live != null && live.Rank >= blueprint.MaxRank) return true;
                        continue;
                    }
                    if (cached ? state.ActiveBuffGuids.Contains(mappings[i].BuffBlueprintGuid)
                               : blueprint != null && unit.Buffs.GetBuff(blueprint) != null)
                        return true;
                }
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[AllyStateCache] HasBuff error");
            }

            return false;
        }

        #endregion

        #region Public API — General Queries

        public static bool IsInitialized => _initialized;

        public static int AllyCount => _states.Count;

        public static AllyState? GetAllyState(BaseUnitEntity unit)
        {
            if (!_initialized || unit == null) return null;
            return _states.TryGetValue(unit.UniqueId, out var state) ? state : (AllyState?)null;
        }

        #endregion
    }
}
