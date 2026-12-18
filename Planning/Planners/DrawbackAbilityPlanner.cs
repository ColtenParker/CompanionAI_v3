using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Core;
using CompanionAI_v3.Data;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Planning.Planners
{
    /// <summary>
    /// Abilities with a drawback (AbilityTiming.DrawbackGated): the generic planners never see them, and each one
    /// here has its own rule weighing the payoff against what it costs the caster.
    /// Cassia's Nothing But a Navigator is weighed by NavigatorComboPlanner, which knows what her casts would hit.
    /// </summary>
    public static class DrawbackAbilityPlanner
    {
        /// <summary>Colten — Through the Pain: half damage for 1 round, then traumas.</summary>
        private const string ThroughThePainGuid = "10c621946e0f42c28207cf2c3425a2c6";
        /// <summary>Idira — Let the Voices Scream: Psychic Shriek on everything around her, herself included.</summary>
        private const string LetTheVoicesScreamGuid = "494d85f6ee314a5ba31077a3848ec7d0";
        /// <summary>Jae — Voice of Hubris: resets Voice of Command, no cooldown this turn, then voice of hysteria all combat.</summary>
        private const string VoiceOfHubrisGuid = "eee557ad43424730967029f9b661ef1e";
        private const string VoiceOfCommandGuid = "9c78e44bf8ff44a9afff8370c673c9ad";

        /// <summary>Through the Pain: worth a lasting trauma only when this low and under threat.</summary>
        private const float ThroughThePainMaxHP = 40f;
        private const float ThroughThePainMinThreats = 2f;

        /// <summary>Let the Voices Scream hurts Idira too: needs HP to spare and enough enemies around her.</summary>
        private const float VoicesMinHP = 60f;
        private const int VoicesMinEnemies = 2;

        /// <summary>Voice of Hubris: hysteria lasts all combat, so only when there are enough enemies left to
        /// make several Voice of Command casts this turn count, and AP for at least two of them.</summary>
        private const int HubrisMinEnemies = 4;
        private const int HubrisMinVoiceCasts = 2;

        public static List<PlannedAction> Plan(Situation situation, ref float remainingAP)
        {
            var result = new List<PlannedAction>();
            var unit = situation?.Unit;
            if (unit == null || !situation.HasLivingEnemies) return result;

            var available = CombatAPI.GetAvailableAbilities(unit);
            TryAdd(result, ThroughThePain(situation, Find(available, ThroughThePainGuid)), ref remainingAP);
            TryAdd(result, LetTheVoicesScream(situation, Find(available, LetTheVoicesScreamGuid)), ref remainingAP);
            TryAdd(result, VoiceOfHubris(situation, unit, available, Find(available, VoiceOfHubrisGuid), remainingAP), ref remainingAP);
            return result;
        }

        /// <summary>The ability if the unit can cast it now and HP allows the self-damage, else null.</summary>
        public static AbilityData FindAvailable(BaseUnitEntity unit, string guid)
        {
            return unit == null ? null : Find(CombatAPI.GetAvailableAbilities(unit), guid);
        }

        private static PlannedAction ThroughThePain(Situation situation, AbilityData ability)
        {
            if (ability == null) return null;
            if (situation.HPPercent > ThroughThePainMaxHP) return null;

            float threats = 0f;
            foreach (var enemy in situation.Enemies)
            {
                if (enemy == null || !enemy.IsConscious) continue;
                if (CombatAPI.GetEnemyTurnThreatScore(enemy, situation.Unit.Position) >= 1f) threats++;
            }
            if (threats < ThroughThePainMinThreats) return null;

            return SelfCast(situation, ability, $"Through the Pain: HP {situation.HPPercent:F0}%, {threats:F0} enemies can reach (trauma accepted)");
        }

        private static PlannedAction LetTheVoicesScream(Situation situation, AbilityData ability)
        {
            if (ability == null) return null;
            if (situation.HPPercent < VoicesMinHP) return null;

            float radius = CombatAPI.GetAoERadius(ability);
            if (radius <= 0f)
            {
                Log.Planning.Info($"[Drawback] Let the Voices Scream: radius unknown, not cast");
                return null;
            }

            var unit = situation.Unit;
            foreach (var ally in situation.Allies)
            {
                if (ally == null || ally == unit || !ally.IsConscious) continue;
                if (CombatAPI.GetDistanceInTiles(unit, ally) <= radius) return null;
            }

            int enemies = 0;
            foreach (var enemy in situation.Enemies)
            {
                if (enemy != null && enemy.IsConscious && CombatAPI.GetDistanceInTiles(unit, enemy) <= radius) enemies++;
            }
            if (enemies < VoicesMinEnemies) return null;

            return SelfCast(situation, ability, $"Let the Voices Scream: {enemies} enemies within {radius:F0} cells, no allies, HP {situation.HPPercent:F0}%");
        }

        private static PlannedAction VoiceOfHubris(Situation situation, BaseUnitEntity unit, List<AbilityData> available,
            AbilityData ability, float remainingAP)
        {
            if (ability == null) return null;
            if (Find(available, VoiceOfCommandGuid) != null) return null;  // Voice of Command is ready: nothing to reset

            AbilityData voice = FindOwned(unit, VoiceOfCommandGuid);
            if (voice == null) return null;

            int enemies = 0;
            foreach (var enemy in situation.Enemies)
            {
                if (enemy != null && enemy.IsConscious) enemies++;
            }
            if (enemies < HubrisMinEnemies) return null;

            float voiceCost = CombatAPI.GetAbilityAPCost(voice);
            if (voiceCost > 0f && remainingAP < voiceCost * HubrisMinVoiceCasts) return null;

            return SelfCast(situation, ability, $"Voice of Hubris: {enemies} enemies left, AP for {HubrisMinVoiceCasts}+ Voice of Command casts (hysteria accepted)");
        }

        private static PlannedAction SelfCast(Situation situation, AbilityData ability, string reason)
        {
            if (!CombatAPI.CanUseAbilityOn(ability, new Kingmaker.Utility.TargetWrapper(situation.Unit), out string why))
            {
                Log.Planning.Info($"[Drawback] {CombatAPI.GetAbilityDisplayName(ability)} blocked: {why}");
                return null;
            }
            Log.Planning.Info($"[Drawback] {situation.Unit.CharacterName}: {reason}");
            return PlannedAction.Buff(ability, situation.Unit, reason, CombatAPI.GetAbilityAPCost(ability));
        }

        private static void TryAdd(List<PlannedAction> result, PlannedAction action, ref float remainingAP)
        {
            if (action == null || action.APCost > remainingAP) return;
            remainingAP -= action.APCost;
            result.Add(action);
        }

        private static AbilityData Find(List<AbilityData> abilities, string guid)
        {
            if (abilities == null) return null;
            foreach (var a in abilities)
            {
                if (a != null && AbilityDatabase.GetGuid(a) == guid) return a;
            }
            return null;
        }

        private static AbilityData FindOwned(BaseUnitEntity unit, string guid)
        {
            var facts = unit?.Abilities?.RawFacts;
            if (facts == null) return null;
            foreach (var fact in facts)
            {
                var data = fact?.Data;
                if (data != null && AbilityDatabase.GetGuid(data) == guid) return data;
            }
            return null;
        }
    }
}
