using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.Utility;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Core;
using CompanionAI_v3.Data;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Logging;
using CompanionAI_v3.Planning.Planners;
using CompanionAI_v3.Settings;

namespace CompanionAI_v3.Planning.Plans
{
    public abstract partial class BasePlan
    {
        #region Buff/Debuff - Delegates to BuffPlanner

        protected PlannedAction PlanBuffWithReservation(Situation situation, ref float remainingAP, float reservedAP)
            => BuffPlanner.PlanBuffWithReservation(situation, ref remainingAP, reservedAP, RoleName, _plannedBuffGuids);

        protected PlannedAction PlanDefensiveStanceWithReservation(Situation situation, ref float remainingAP, float reservedAP)
            => BuffPlanner.PlanDefensiveStanceWithReservation(situation, ref remainingAP, reservedAP, RoleName, _plannedBuffGuids);

        protected PlannedAction PlanAttackBuffWithReservation(Situation situation, ref float remainingAP, float reservedAP)
            => BuffPlanner.PlanAttackBuffWithReservation(situation, ref remainingAP, reservedAP, RoleName, _plannedBuffGuids);

        protected PlannedAction PlanSpecificBuff(Situation situation, AbilityData buff, ref float remainingAP, float reservedAP)
        {
            if (buff == null) return null;

            string buffGuid = buff.Blueprint?.AssetGuid?.ToString() ?? buff.Name ?? "";
            if (_plannedBuffGuids.Contains(buffGuid))
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] PlanSpecificBuff skip {buff.Name}: already planned this turn");
                return null;
            }

            float cost = CombatAPI.GetAbilityAPCost(buff);
            if (cost > remainingAP - reservedAP) return null;

            var target = new TargetWrapper(situation.Unit);
            string reason;
            if (!CombatAPI.CanUseAbilityOn(buff, target, out reason))
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] PlanSpecificBuff: {buff.Name} unavailable — {reason}");
                return null;
            }

            remainingAP -= cost;
            _plannedBuffGuids.Add(buffGuid);
            return PlannedAction.Buff(buff, situation.Unit, "Strategy-recommended buff", cost);
        }

        protected PlannedAction PlanApproachStance(Situation situation, bool preferOffensive)
            => BuffPlanner.PlanApproachStance(situation, preferOffensive, RoleName);

        protected PlannedAction PlanTaunt(Situation situation, ref float remainingAP)
            => BuffPlanner.PlanTaunt(situation, ref remainingAP, RoleName);

        protected PlannedAction PlanHeroicAct(Situation situation, ref float remainingAP)
            => BuffPlanner.PlanHeroicAct(situation, ref remainingAP, RoleName, _plannedBuffGuids);

        protected PlannedAction PlanUltimate(Situation situation, ref float remainingAP)
            => BuffPlanner.PlanUltimate(situation, ref remainingAP, RoleName);

        protected PlannedAction PlanDebuff(Situation situation, BaseUnitEntity target, ref float remainingAP)
            => BuffPlanner.PlanDebuff(situation, target, ref remainingAP, RoleName, _plannedBuffGuids);

        protected PlannedAction PlanMarker(Situation situation, BaseUnitEntity target, ref float remainingAP)
            => BuffPlanner.PlanMarker(situation, target, ref remainingAP, RoleName);

        protected PlannedAction PlanDefensiveBuff(Situation situation, ref float remainingAP)
            => BuffPlanner.PlanDefensiveBuff(situation, ref remainingAP, RoleName, _plannedBuffGuids);

        protected PlannedAction PlanPositionalBuff(Situation situation, ref float remainingAP, HashSet<string> usedBuffGuids = null,
            IEnumerable<PlannedAction> plannedActions = null)
            => BuffPlanner.PlanPositionalBuff(situation, ref remainingAP, usedBuffGuids ?? _plannedBuffGuids, RoleName, plannedActions);

        protected PlannedAction PlanStratagem(Situation situation, ref float remainingAP)
            => BuffPlanner.PlanStratagem(situation, ref remainingAP, RoleName);

        protected PlannedAction PlanPostAction(Situation situation, ref float remainingAP, bool attackPlanned = false,
            List<PlannedAction> plannedActions = null)
            => BuffPlanner.PlanPostAction(situation, ref remainingAP, RoleName, attackPlanned, plannedActions);

        protected PlannedAction PlanTurnEndingAbility(Situation situation, ref float remainingAP, List<PlannedAction> plannedActions)
        {
            // A chain leap must be followed by a fresh plan (the next leap), not by an ability that ends the turn
            for (int i = 0; i < plannedActions.Count; i++)
            {
                if (plannedActions[i]?.IsChainLeap != true) continue;
                Log.Planning.Info($"[{RoleName}] Turn ending skipped: Death From Above chain in progress");
                return null;
            }
            return BuffPlanner.PlanTurnEndingAbility(situation, ref remainingAP, RoleName);
        }

        protected bool IsEssentialBuff(AbilityData ability, Situation situation)
            => BuffPlanner.IsEssentialBuff(ability, situation);

        protected bool CanAffordBuffWithReservation(float buffCost, float remainingAP, float reservedAP, bool isEssential)
            => BuffPlanner.CanAffordBuffWithReservation(buffCost, remainingAP, reservedAP, isEssential);

        protected PlannedAction PlanAllyBuff(Situation situation, ref float remainingAP, HashSet<string> usedKeystoneGuids = null, HashSet<string> plannedTurnGrantTargetIds = null, HashSet<string> plannedBuffTargetPairs = null, Dictionary<string, int> plannedAbilityUseCounts = null)
        {
            var tactic = TeamBlackboard.Instance.CurrentTactic;
            var prioritizedTargets = new List<BaseUnitEntity>();

            if (tactic == TacticalSignal.Retreat)
            {
                var mostWounded = TeamBlackboard.Instance.GetMostWoundedAlly();
                if (mostWounded != null)
                {
                    prioritizedTargets.Add(mostWounded);
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] AllyBuff: Retreat tactic - buff wounded ally {mostWounded.CharacterName}");
                }
            }
            else if (tactic == TacticalSignal.Attack)
            {
                foreach (var ally in situation.CombatantAllies)
                {
                    if (ally == null || ally.LifeState.IsDead) continue;
                    var settings = ModSettings.Instance?.GetOrCreateSettings(ally.UniqueId, ally.CharacterName);
                    if (settings?.Role == AIRole.DPS && CombatCache.GetHPPercent(ally) > 50f)
                    {
                        prioritizedTargets.Add(ally);
                    }
                }
                if (prioritizedTargets.Count > 0)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] AllyBuff: Attack tactic - buff DPS first");
                }
            }

            foreach (var ally in situation.CombatantAllies)
            {
                if (ally == null || ally.LifeState.IsDead) continue;
                var settings = ModSettings.Instance?.GetOrCreateSettings(ally.UniqueId, ally.CharacterName);
                if (settings?.Role == AIRole.Tank && !prioritizedTargets.Contains(ally))
                    prioritizedTargets.Add(ally);
            }

            foreach (var ally in situation.CombatantAllies)
            {
                if (ally == null || ally.LifeState.IsDead) continue;
                var settings = ModSettings.Instance?.GetOrCreateSettings(ally.UniqueId, ally.CharacterName);
                if (settings?.Role == AIRole.DPS && !prioritizedTargets.Contains(ally))
                    prioritizedTargets.Add(ally);
            }

            if (!prioritizedTargets.Contains(situation.Unit))
                prioritizedTargets.Add(situation.Unit);

            foreach (var ally in situation.CombatantAllies)
            {
                if (ally == null || ally.LifeState.IsDead) continue;
                if (!prioritizedTargets.Contains(ally))
                    prioritizedTargets.Add(ally);
            }

            TargetScorer.RefreshTurnOrderCache(situation.Unit);
            {
                var notActed = new List<BaseUnitEntity>();
                var acted = new List<BaseUnitEntity>();
                foreach (var t in prioritizedTargets)
                {
                    if (t.Initiative?.ActedThisRound == true)
                        acted.Add(t);
                    else
                        notActed.Add(t);
                }
                prioritizedTargets.Clear();
                prioritizedTargets.AddRange(notActed);
                prioritizedTargets.AddRange(acted);
            }

            foreach (var buff in situation.AvailableBuffs)
            {
                if (buff.Blueprint?.CanTargetFriends != true) continue;

                if (buff.Weapon != null) continue;
                // An ally-target Heroic Act (Finest Hour) waits for the team's carry like any other.
                if (CombatAPI.IsHeroicActAbility(buff) && BuffPlanner.IsHeroicActHeld(situation, RoleName)) continue;

                string buffGuid = buff.Blueprint?.AssetGuid?.ToString();
                if (!string.IsNullOrEmpty(buffGuid) && usedKeystoneGuids != null && usedKeystoneGuids.Contains(buffGuid))
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Skip {buff.Name} - successfully used on familiar in Keystone phase");
                    continue;
                }

                float cost = CombatAPI.GetAbilityAPCost(buff);
                if (cost > remainingAP) continue;

                if (plannedAbilityUseCounts != null && !string.IsNullOrEmpty(buffGuid))
                {
                    plannedAbilityUseCounts.TryGetValue(buffGuid, out int plannedUses);
                    // Cooldown-only abilities report no cast limit (-1), yet the first cast puts them on cooldown
                    if (plannedUses > 0 && buff.Blueprint.CooldownRounds > 0) continue;
                    if (plannedUses > 0)
                    {
                        try
                        {
                            int availableCasts = buff.GetAvailableForCastCount();
                            if (availableCasts > 0 && plannedUses >= availableCasts)
                            {
                                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Skip {buff.Name}: already planned {plannedUses}/{availableCasts} casts");
                                continue;
                            }
                        }
                        catch { }
                    }
                }

                bool isTurnGrant = AbilityDatabase.IsTurnGrantAbility(buff);

                var targetList = prioritizedTargets;
                if (AbilityDatabase.IsBringItDown(buff))
                {
                    string carryId = TeamBlackboard.Instance.HeroicActPriorityUnitId;
                    if (carryId != null)
                    {
                        BaseUnitEntity carryUnit = null;
                        foreach (var t in prioritizedTargets)
                        {
                            if (t.UniqueId == carryId) { carryUnit = t; break; }
                        }
                        if (carryUnit != null)
                        {
                            targetList = new List<BaseUnitEntity> { carryUnit };
                            foreach (var t in prioritizedTargets)
                            {
                                if (t != carryUnit) targetList.Add(t);
                            }
                            if (Main.IsDebugEnabled)
                                Log.Planning.Debug($"[{RoleName}] BringItDown: carry unit {carryUnit.CharacterName} prioritized");
                        }
                    }
                }

                foreach (var target in targetList)
                {
                    string targetId = target.UniqueId ?? target.CharacterName ?? "unknown";
                    if (plannedBuffTargetPairs != null && !string.IsNullOrEmpty(buffGuid))
                    {
                        string pairKey = $"{buffGuid}:{targetId}";
                        if (plannedBuffTargetPairs.Contains(pairKey))
                            continue;
                    }

                    if (!CombatAPI.NeedsBuffRefresh(target, buff))
                    {
                        int remaining = CombatAPI.GetBuffRemainingRounds(target, buff);
                        string durStr = remaining == -1 ? "permanent" : $"{remaining}R";
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Skip {buff.Name} -> {target.CharacterName}: buff active ({durStr} remaining)");
                        continue;
                    }

                    if (isTurnGrant && TeamBlackboard.Instance.HasActedThisRound(target))
                    {
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Skip {buff.Name} -> {target.CharacterName}: already acted this round");
                        continue;
                    }

                    if (isTurnGrant && plannedTurnGrantTargetIds != null && plannedTurnGrantTargetIds.Contains(targetId))
                    {
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] Skip {buff.Name} -> {target.CharacterName}: turn grant already planned for this target");
                        continue;
                    }

                    var targetWrapper = new TargetWrapper(target);
                    string reason;
                    if (CombatAPI.CanUseAbilityOn(buff, targetWrapper, out reason))
                    {
                        if (isTurnGrant && plannedTurnGrantTargetIds != null)
                        {
                            plannedTurnGrantTargetIds.Add(targetId);
                            Log.Planning.Info($"[{RoleName}] Turn grant planned: {buff.Name} -> {target.CharacterName} (tracked for duplicate prevention)");
                        }

                        remainingAP -= cost;
                        Log.Planning.Info($"[{RoleName}] Buff ally: {buff.Name} -> {target.CharacterName}");
                        return PlannedAction.Buff(buff, target, $"Buff {target.CharacterName}", cost);
                    }
                }
            }

            return null;
        }

        #endregion
    }
}
