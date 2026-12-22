using System;
using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Pathfinding;
using Kingmaker.UnitLogic.Abilities;
using UnityEngine;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.GameInterface
{
    /// <summary>
    /// Where a melee unit next to an enemy would stand in a teammate's burst or scatter shot at that enemy. Such shots
    /// spread over five lines (ScatterShotPredictor), and the shooter's safety check calls the shot off when too many
    /// bullets would reach an ally (ScatterShotPredictor.MaxExpectedAllyHits): a tank on the shooter's side of the boss
    /// costs the team that burst. Shots are read from where each shooter stands now. Single shots are not counted:
    /// the game's line of sight ignores creatures, so a single shot passes a teammate by. Only cells short of the target
    /// count (past it, the target stops most bullets).
    /// </summary>
    public sealed class FiringLanes
    {
        /// <summary>Score lost per expected bullet of a teammate's burst whose line runs through the cell.</summary>
        public const float PenaltyPerBullet = 20f;

        public static readonly FiringLanes None = new FiringLanes();

        private readonly Dictionary<CustomGridNodeBase, float> _bullets = new Dictionary<CustomGridNodeBase, float>();
        private readonly List<string> _shooters = new List<string>();

        public bool IsEmpty => _bullets.Count == 0;

        /// <summary>Lanes of every conscious teammate in this fight (not <paramref name="mover"/>) holding a ranged burst
        /// or scatter attack that reaches <paramref name="target"/> from where the teammate stands.</summary>
        public static FiringLanes Toward(BaseUnitEntity mover, BaseUnitEntity target)
        {
            if (mover == null || target == null) return None;
            var lanes = new FiringLanes();
            try
            {
                foreach (var ally in CombatAPI.GetAllies(mover))
                {
                    if (ally == null || !ally.IsConscious || !ally.IsInCombat || FamiliarAPI.IsFamiliar(ally)) continue;
                    var burst = BestBurst(ally, target);
                    if (burst == null) continue;
                    if (ScatterShotPredictor.AddLaneExposure(burst, ally, ally.Position, target, lanes._bullets))
                        lanes._shooters.Add($"{ally.CharacterName} ({burst.Name})");
                }
            }
            catch (Exception ex)
            {
                Log.Engine.Error(ex, $"[FiringLanes] build failed for {mover.CharacterName} -> {target.CharacterName}");
                return None;
            }
            if (lanes.IsEmpty) return None;
            if (Main.IsDebugEnabled)
                Log.Engine.Debug($"[FiringLanes] {mover.CharacterName} near {target.CharacterName}: lanes of {string.Join(", ", lanes._shooters)}");
            return lanes;
        }

        /// <summary>Expected bullets of teammates' bursts whose lines run through the cell at <paramref name="position"/>.</summary>
        public float BulletsThrough(Vector3 position)
        {
            if (IsEmpty) return 0f;
            var node = position.GetNearestNodeXZ() as CustomGridNodeBase;
            return node != null && _bullets.TryGetValue(node, out float bullets) ? bullets : 0f;
        }

        public float PenaltyAt(Vector3 position) => BulletsThrough(position) * PenaltyPerBullet;

        /// <summary>The teammate's ranged burst or scatter attack with the most bullets that can reach the target now.</summary>
        private static AbilityData BestBurst(BaseUnitEntity shooter, BaseUnitEntity target)
        {
            AbilityData best = null;
            var facts = shooter.Abilities?.RawFacts;
            if (facts == null) return null;
            float distTiles = CombatAPI.GetDistanceInTiles(shooter.Position, target);
            foreach (var fact in facts)
            {
                var ability = fact?.Data;
                if (ability == null || ability.Weapon == null || !ScatterShotPredictor.AppliesTo(ability)) continue;
                if (ability.RangeCells > 0 && distTiles > ability.RangeCells) continue;
                // Not GetAvailableAbilities: a teammate outside its turn is usually short of AP. Ammo and cooldown only.
                if (ability.IsWeaponAttackThatRequiresAmmo && (ability.Weapon.CurrentAmmo < ability.AmmoRequired)) continue;
                if (CombatAPI.IsAbilityOnCooldownWithGroups(ability)) continue;
                if (best == null || ability.BurstAttacksCount > best.BurstAttacksCount) best = ability;
            }
            return best;
        }
    }
}
