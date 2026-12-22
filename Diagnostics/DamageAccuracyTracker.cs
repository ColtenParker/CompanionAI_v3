using System;
using System.Collections.Generic;
using System.Text;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.PubSubSystem;
using Kingmaker.PubSubSystem.Core;
using Kingmaker.PubSubSystem.Core.Interfaces;
using Kingmaker.RuleSystem.Rules.Damage;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.Utility;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Diagnostics
{
    /// <summary>
    /// Checks the AI's damage estimates against what actually happened: when a companion casts a planned attack,
    /// the AoEDamageEstimator prediction is recorded; every RuleDealDamage from that caster with that ability adds
    /// to the actual total; the pair is logged as one "[DamageCheck]" line when the caster casts again or ends
    /// the turn. Averages over many lines show whether a pattern type (burst, scatter, cone) is over- or under-rated.
    /// </summary>
    public class DamageAccuracyTracker : IDamageHandler, ISubscriber
    {
        private static DamageAccuracyTracker _instance;
        public static DamageAccuracyTracker Instance => _instance ??= new DamageAccuracyTracker();

        private bool _isSubscribed;

        private class Pending
        {
            public string CasterName;
            public AbilityData Ability;
            public DamageEstimate Estimate;
            public readonly Dictionary<string, int> Actual = new Dictionary<string, int>();
            public int Total;
        }

        private readonly Dictionary<string, Pending> _open = new Dictionary<string, Pending>();

        public void Subscribe()
        {
            if (_isSubscribed) return;
            EventBus.Subscribe(this);
            _isSubscribed = true;
        }

        public void Unsubscribe()
        {
            if (!_isSubscribed) return;
            EventBus.Unsubscribe(this);
            _isSubscribed = false;
            _open.Clear();
        }

        /// <summary>Called when a planned attack was issued. Closes the caster's previous cast first.</summary>
        public void BeginCast(BaseUnitEntity caster, AbilityData ability, TargetWrapper target)
        {
            if (caster == null || ability == null || target == null) return;
            try
            {
                Flush(caster);
                var est = AoEDamageEstimator.Estimate(ability, target, caster.Position, withBreakdown: true);
                _open[caster.UniqueId] = new Pending
                {
                    CasterName = caster.CharacterName,
                    Ability = ability,
                    Estimate = est
                };
            }
            catch (Exception ex)
            {
                Log.Diagnostics.Error(ex, $"[DamageCheck] BeginCast failed for {ability?.Name}");
            }
        }

        public void HandleDamageDealt(RuleDealDamage dealDamage)
        {
            try
            {
                var caster = dealDamage?.InitiatorUnit as BaseUnitEntity;
                if (caster == null || !_open.TryGetValue(caster.UniqueId, out var pending)) return;
                if (!IsFromCast(dealDamage, pending.Ability)) return;

                var target = dealDamage.Target as BaseUnitEntity;
                string name = target?.CharacterName ?? "(object)";
                if (target != null && target.IsAlly(caster)) name += "(ally)";
                pending.Actual.TryGetValue(name, out int sum);
                pending.Actual[name] = sum + dealDamage.Result;
                pending.Total += dealDamage.Result;
            }
            catch (Exception ex)
            {
                Log.Diagnostics.Error(ex, "[DamageCheck] HandleDamageDealt failed");
            }
        }

        /// <summary>
        /// Damage belongs to the cast when it came from that ability, or from anything the ability set off. An ability
        /// that attacks through WarhammerContextActionPerformAttack (Zealous Throw) deals its damage under a fresh weapon
        /// attack ability, and an echo under its own ability; both run inside the cast's context, whose root is the cast.
        /// </summary>
        private static bool IsFromCast(RuleDealDamage dealDamage, AbilityData cast)
        {
            var bp = cast.Blueprint;
            if (dealDamage.SourceAbility?.Blueprint == bp) return true;
            if (dealDamage.Reason.Ability?.Blueprint == bp) return true;
            return dealDamage.Reason.Context?.SourceAbilityContext?.Ability?.Blueprint == bp;
        }

        /// <summary>Logs and closes the caster's open cast (turn end, or before the next cast).</summary>
        public void Flush(BaseUnitEntity caster)
        {
            if (caster == null || !_open.TryGetValue(caster.UniqueId, out var p)) return;
            _open.Remove(caster.UniqueId);

            var sb = new StringBuilder();
            foreach (var kv in p.Actual) sb.Append(kv.Key).Append(' ').Append(kv.Value).Append("; ");

            string predicted = p.Estimate.Valid
                ? $"{p.Estimate.RawEnemyDamage:F0} raw / {p.Estimate.EnemyDamage:F0} capped on {p.Estimate.EnemiesHit}" +
                  (p.Estimate.AlliesHit > 0 ? $" + {p.Estimate.AllyDamage:F0} to {p.Estimate.AlliesHit} allies" : "") +
                  $" [{p.Estimate.Breakdown}]"
                : "no preview";
            Log.Diagnostics.Info($"[DamageCheck] {p.CasterName} {p.Ability.Name} (burst={p.Ability.BurstAttacksCount}, " +
                $"scatter={p.Ability.IsScatter}, aoe={p.Ability.IsAOE}): predicted {predicted} | actual {p.Total} on {p.Actual.Count} [{sb}]");
        }
    }
}
