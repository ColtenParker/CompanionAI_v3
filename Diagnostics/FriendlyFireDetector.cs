using System;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.PubSubSystem;
using Kingmaker.PubSubSystem.Core;
using Kingmaker.PubSubSystem.Core.Interfaces;
using Kingmaker.RuleSystem.Rules;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Diagnostics
{
    /// <summary>
    ///
    ///
    ///
    /// </summary>
    public class FriendlyFireDetector : IWarhammerAttackHandler, ISubscriber
    {
        private static FriendlyFireDetector _instance;
        private bool _isSubscribed = false;

        public static FriendlyFireDetector Instance => _instance ??= new FriendlyFireDetector();

        public void Subscribe()
        {
            if (_isSubscribed) return;
            EventBus.Subscribe(this);
            _isSubscribed = true;
            Log.Engine.Info("[FriendlyFireDetector] Subscribed");
        }

        public void Unsubscribe()
        {
            if (!_isSubscribed) return;
            EventBus.Unsubscribe(this);
            _isSubscribed = false;
            Log.Engine.Info("[FriendlyFireDetector] Unsubscribed");
        }

        public void HandleAttack(RulePerformAttack rule)
        {
            try
            {
                if (rule == null) return;
                if (!rule.ResultIsHit) return;

                var attacker = rule.Initiator as BaseUnitEntity;
                var target = rule.ConcreteTarget as BaseUnitEntity;
                if (attacker == null || target == null) return;

                if (attacker == target) return;

                if (!attacker.IsInPlayerParty) return;
                if (!target.IsInPlayerParty) return;

                if (!target.IsAlly(attacker)) return;

                string abilityName = rule.Ability?.Name ?? "(no ability)";
                string abilityGuid = rule.Ability?.Blueprint?.AssetGuid?.ToString() ?? "(no guid)";

                string weaponName = "(none)";
                try {
                    var w = attacker.Body?.PrimaryHand?.MaybeWeapon?.Blueprint;
                    weaponName = w?.name ?? "(none)";
                } catch { }

                Log.Analysis.Warn(
                    $"[FriendlyFire] DETECTED: {attacker.CharacterName} → {target.CharacterName} " +
                    $"with {abilityName} ({abilityGuid}) [equippedWeapon={weaponName}]");
            }
            catch (Exception ex)
            {
                Log.Engine.Warn($"[FriendlyFireDetector] HandleAttack failed: {ex.Message}");
            }
        }
    }
}
