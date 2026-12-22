using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Items;
using Kingmaker.Pathfinding;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Core;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Planning.Plans
{
    public abstract partial class BasePlan
    {
        #region Weapon Set Rotation (v3.9.72, v3.9.74)

        /// <summary>
        ///
        ///
        /// </summary>
        protected List<PlannedAction> PlanWeaponSetRotationAttack(Situation situation, ref float remainingAP)
        {
            var actions = new List<PlannedAction>();

            if (!situation.WeaponRotationAvailable) return actions;

            var rotationConfig = Settings.AIConfig.GetWeaponRotationConfig();
            var turnState = Core.TurnOrchestrator.Instance?.GetCurrentTurnState();
            if (turnState != null && turnState.WeaponSwitchCount >= rotationConfig.MaxSwitchesPerTurn)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] WeaponRotation: Max switches reached ({turnState.WeaponSwitchCount}/{rotationConfig.MaxSwitchesPerTurn})");
                return actions;
            }

            // Switching sets costs no AP in the game (SwitchHandEquipmentGameCommand).

            int alternateSet = situation.CurrentWeaponSetIndex == 0 ? 1 : 0;
            var alternateSetData = situation.WeaponSetData?[alternateSet];
            string alternateName = alternateSetData?.PrimaryWeaponName ?? $"Set{alternateSet}";

            var switchAction = PlannedAction.WeaponSwitch(alternateSet,
                $"Switch to {alternateName} for rotation");

            actions.Add(switchAction);

            Log.Planning.Info($"[{RoleName}] ★ Weapon rotation planned: Switch to Set {alternateSet} ({alternateName}) — " +
                $"attacks will be planned after re-analysis (AP={remainingAP:F1})");

            return actions;
        }

        /// <summary>
        ///
        /// </summary>
        protected bool ShouldSwitchFirst(Situation situation)
        {
            if (situation.WeaponSetData == null) return false;

            int currentIdx = situation.CurrentWeaponSetIndex;
            int altIdx = currentIdx == 0 ? 1 : 0;

            if (currentIdx >= situation.WeaponSetData.Length || altIdx >= situation.WeaponSetData.Length)
                return false;

            var currentSet = situation.WeaponSetData[currentIdx];
            var altSet = situation.WeaponSetData[altIdx];

            if (!altSet.HasWeapons) return false;

            // Nothing is hittable because this turn's weapon attack is spent, not because of
            // range: the other set shares the cooldown, so switching would only switch back.
            if (!situation.HasWeaponSwitchBonus && CombatAPI.AreAllWeaponAttacksOnCooldown(situation.Unit))
            {
                Log.Planning.Info($"[{RoleName}] ShouldSwitchFirst: weapon attacks on shared cooldown, no swap bonus — not switching");
                return false;
            }

            // A melee set takes the gun only when no enemy can be walked up to and struck this turn: "nothing hittable"
            // is judged from where the unit stands, before any move.
            if (currentSet.HasMeleeWeapon && !currentSet.HasRangedWeapon && altSet.HasRangedWeapon)
            {
                if (AnyEnemyReachableOnFoot(situation, currentSet)) return false;
                Log.Planning.Info($"[{RoleName}] ShouldSwitchFirst: no enemy reachable on foot with {currentSet.PrimaryWeaponName}, taking {altSet.PrimaryWeaponName}");
                return true;
            }

            if (situation.NeedsReload && altSet.HasWeapons)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] ShouldSwitchFirst: needs reload, alt has weapons");
                return true;
            }

            bool currentIsRangedOnly = currentSet.HasRangedWeapon && !currentSet.HasMeleeWeapon;
            bool altIsRangedOnly = altSet.HasRangedWeapon && !altSet.HasMeleeWeapon;
            if (currentIsRangedOnly != altIsRangedOnly)
            {
                if (currentIsRangedOnly && altSet.HasMeleeWeapon)
                {
                    // Same test as the way back (ShouldReturnToMainSet), so the two never undo each other.
                    if (AnyEnemyReachableOnFoot(situation, altSet))
                    {
                        Log.Planning.Info($"[{RoleName}] ShouldSwitchFirst: ranged→melee, an enemy is reachable on foot with {altSet.PrimaryWeaponName}");
                        return true;
                    }
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] ShouldSwitchFirst: ranged→melee skip, no enemy reachable on foot");
                }
                else
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] ShouldSwitchFirst: melee→ranged type mismatch");
                    return true;
                }
            }

            // Same kind of weapon: only a longer reach helps, and only when the enemy is beyond the current one. A miss
            // from line of sight or cover is no better with the other gun.
            float altRange = altSet.PrimaryWeaponRange;
            float nearest = NearestEnemyTiles(situation);
            if (altRange > currentSet.PrimaryWeaponRange && nearest > currentSet.PrimaryWeaponRange && nearest <= altRange)
            {
                Log.Planning.Info($"[{RoleName}] ShouldSwitchFirst: enemy at {nearest:F1} beyond {currentSet.PrimaryWeaponName} ({currentSet.PrimaryWeaponRange:F0}), within {altSet.PrimaryWeaponName} ({altRange:F0})");
                return true;
            }

            return false;
        }

        /// <summary>
        /// The one switch rule every plan asks: switch before acting when the current set can do nothing useful
        /// (<see cref="ShouldSwitchFirst"/>), or when the unit is on its backup set and its main set has work again.
        /// </summary>
        protected bool WantsWeaponSwitchFirst(Situation situation)
        {
            if (!situation.WeaponRotationAvailable) return false;
            // Keeps the damage figure of the set in hand current, for comparing the two sets.
            Characters.WeaponSetValue.MeasureHeldSet(situation.Unit, situation.CurrentWeaponSetIndex, situation.Enemies);
            if (ShouldReturnToMainSet(situation)) return true;
            if (MainSetHolds(situation)) return false;

            // One switch a turn from here: after a switch (or a return to the main set) this turn, the set in hand stays.
            // Exception: the switch this turn was back to the main set and it turns out to have nothing (its ability still
            // on cooldown since it was last measured), so the backup may be taken again.
            var turnState = Core.TurnOrchestrator.Instance?.GetCurrentTurnState();
            bool mainCameUpEmpty = turnState != null && turnState.WeaponSwitchCount == 1
                && situation.CurrentWeaponSetIndex == Characters.CharacterLayer.MainWeaponSet(situation.Unit)
                && Characters.WeaponSetValue.KnownDamage(situation.Unit, situation.CurrentWeaponSetIndex) <= 0f;
            if (turnState != null && turnState.WeaponSwitchCount > 0 && !mainCameUpEmpty) return false;
            // The switch is free but only worth it if an attack can follow.
            if (CombatAPI.GetCurrentAP(situation.Unit) < 1f) return false;
            return (!situation.HasHittableEnemies || ShouldSwitchForEffectiveness(situation)) && ShouldSwitchFirst(situation);
        }

        /// <summary>
        /// On the backup set while the main set could act: a melee main set with an enemy reachable on foot this turn, or
        /// a ranged main set with an enemy within its range. Keeps a melee character from staying on its gun once the
        /// enemy closes in.
        /// </summary>
        protected bool ShouldReturnToMainSet(Situation situation)
        {
            if (situation.WeaponSetData == null) return false;
            int mainIdx = Characters.CharacterLayer.MainWeaponSet(situation.Unit);
            int currentIdx = situation.CurrentWeaponSetIndex;
            if (mainIdx == currentIdx || mainIdx < 0 || mainIdx >= situation.WeaponSetData.Length) return false;

            // Only at the start of a turn: a switch made this turn (to the backup, or for a bonus attack) is not undone
            // before it is used.
            var turnState = Core.TurnOrchestrator.Instance?.GetCurrentTurnState();
            if (turnState != null && turnState.WeaponSwitchCount > 0) return false;

            var mainSet = situation.WeaponSetData[mainIdx];
            if (!mainSet.HasWeapons) return false;

            var currentSet = situation.WeaponSetData[currentIdx];
            var unit = situation.Unit;

            // The main set's own worth: a passive bonus the backup lacks (while the unit has its own abilities to use), or
            // item abilities that last did more damage than the backup can now.
            if (Characters.WeaponSetValue.HasOwnBonus(unit, mainIdx, currentIdx)
                && Characters.WeaponSetValue.OwnAbilitiesLeft(unit))
            {
                Log.Planning.Info($"[{RoleName}] ShouldReturnToMainSet: back to {mainSet.PrimaryWeaponName} for its bonus ({string.Join(", ", Characters.WeaponSetValue.WielderBonuses(unit, mainIdx))})");
                return true;
            }
            float mainKnown = Characters.WeaponSetValue.KnownDamage(unit, mainIdx);
            float currentNow = Characters.WeaponSetValue.KnownDamage(unit, currentIdx);
            if (mainKnown > 0f && mainKnown > currentNow)
            {
                Log.Planning.Info($"[{RoleName}] ShouldReturnToMainSet: back to {mainSet.PrimaryWeaponName}, its abilities last did {mainKnown:F0} vs {currentNow:F0} now");
                return true;
            }

            bool mainUseful;
            if (mainSet.HasMeleeWeapon && !mainSet.HasRangedWeapon)
                // Back to melee when an enemy is already in reach, or reachable on foot and either the backup has
                // nothing to shoot or the character holds the front line. A backup gun that can hit keeps a fragile
                // melee character from walking into a boss it would only reach at its own risk.
                mainUseful = AnyEnemyInReachNow(situation, mainSet)
                    || ((!situation.HasHittableEnemies || Characters.CharacterLayer.HoldsFrontline(situation.Unit))
                        && AnyEnemyReachableOnFoot(situation, mainSet));
            else if (currentSet.HasMeleeWeapon && !currentSet.HasRangedWeapon)
                // Gun main, melee backup: the backup was taken because an enemy was reachable on foot; go back once none
                // is (the same test ShouldSwitchFirst uses the other way, so the two never undo each other).
                mainUseful = !AnyEnemyReachableOnFoot(situation, currentSet) && !MainGunEmpty(situation.Unit, mainIdx);
            else
                mainUseful = mainSet.PrimaryWeaponRange > 0 && NearestEnemyTiles(situation) <= mainSet.PrimaryWeaponRange
                    && !MainGunEmpty(situation.Unit, mainIdx);
            if (!mainUseful) return false;

            Log.Planning.Info($"[{RoleName}] ShouldReturnToMainSet: back to {mainSet.PrimaryWeaponName ?? $"Set{mainIdx}"} (main set), an enemy is within its reach this turn");
            return true;
        }

        /// <summary>
        /// Holding the main set beats switching away: it gives a passive bonus the backup lacks while the unit's own
        /// abilities can still deal damage, or the abilities its items grant can deal at least the damage the backup last
        /// could (unknown backup counts as less).
        /// </summary>
        private bool MainSetHolds(Situation situation)
        {
            var unit = situation.Unit;
            int mainIdx = Characters.CharacterLayer.MainWeaponSet(unit);
            int currentIdx = situation.CurrentWeaponSetIndex;
            if (mainIdx != currentIdx) return false;
            int otherIdx = currentIdx == 0 ? 1 : 0;
            string mainName = situation.WeaponSetData?[mainIdx]?.PrimaryWeaponName ?? $"Set{mainIdx}";

            if (Characters.WeaponSetValue.HasOwnBonus(unit, mainIdx, otherIdx)
                && Characters.WeaponSetValue.OwnAbilitiesLeft(unit))
            {
                Log.Planning.Info($"[{RoleName}] Holding {mainName} for its bonus ({string.Join(", ", Characters.WeaponSetValue.WielderBonuses(unit, mainIdx))}); own abilities still to use");
                return true;
            }

            float mainNow = Characters.WeaponSetValue.KnownDamage(unit, mainIdx);
            float other = Characters.WeaponSetValue.KnownDamage(unit, otherIdx);
            if (mainNow > 0f && mainNow >= other)
            {
                Log.Planning.Info($"[{RoleName}] Holding {mainName}: its abilities can deal {mainNow:F0} now vs {(other < 0 ? "unknown" : other.ToString("F0"))} from the other set");
                return true;
            }
            return false;
        }

        /// <summary>Nearest enemy in tiles (Situation keeps it in metres).</summary>
        private static float NearestEnemyTiles(Situation situation) => CombatAPI.MetersToTiles(situation.NearestEnemyDistance);

        /// <summary>The main set's gun has no rounds left (going back to it would only mean switching again to reload).</summary>
        private static bool MainGunEmpty(BaseUnitEntity unit, int setIndex)
        {
            var sets = unit?.Body?.HandsEquipmentSets;
            if (sets == null || setIndex >= sets.Count) return false;
            var gun = sets[setIndex]?.PrimaryHand?.MaybeItem as ItemEntityWeapon;
            return gun != null && gun.Blueprint.WarhammerMaxAmmo > 0 && gun.CurrentAmmo <= 0;
        }

        /// <summary>
        /// Some enemy can be struck with this melee set this turn: from the unit's own cell, or from a cell it can walk
        /// to within its MP (the game's path search, walls and enemy bodies included). Distance to the enemy counts its
        /// body size, as the melee position search does.
        /// </summary>
        private static float MeleeReachOf(Data.WeaponSetAnalyzer.WeaponSetAbilities meleeSet) =>
            meleeSet.PrimaryWeaponRange > 0 ? meleeSet.PrimaryWeaponRange : 1f;

        /// <summary>Some enemy is within this melee set's reach from where the unit stands.</summary>
        private static bool AnyEnemyInReachNow(Situation situation, Data.WeaponSetAnalyzer.WeaponSetAbilities meleeSet)
        {
            float reach = MeleeReachOf(meleeSet);
            foreach (var enemy in situation.Enemies)
                if (enemy != null && enemy.IsConscious && CombatAPI.GetDistanceInTiles(situation.Unit, enemy) <= reach) return true;
            return false;
        }

        private static bool AnyEnemyReachableOnFoot(Situation situation, Data.WeaponSetAnalyzer.WeaponSetAbilities meleeSet)
        {
            var unit = situation.Unit;
            if (AnyEnemyInReachNow(situation, meleeSet)) return true;
            float reach = MeleeReachOf(meleeSet);
            var enemies = new List<BaseUnitEntity>();
            foreach (var enemy in situation.Enemies)
            {
                if (enemy != null && enemy.IsConscious) enemies.Add(enemy);
            }
            if (enemies.Count == 0) return false;

            // Whole MP only, as the melee position search counts it.
            float mp = (int)CombatAPI.GetCurrentMP(unit);
            if (mp <= 0) return false;
            foreach (var kvp in MovementAPI.FindAllReachableTilesSync(unit, mp))
            {
                if (!kvp.Value.IsCanStand || !(kvp.Key is CustomGridNodeBase node)) continue;
                var pos = node.Vector3Position;
                foreach (var enemy in enemies)
                    if (CombatAPI.GetDistanceInTiles(pos, enemy) <= reach) return true;
            }
            return false;
        }

        /// <summary>
        ///
        /// </summary>
        protected bool ShouldSwitchForEffectiveness(Situation situation)
        {
            if (situation.WeaponSetData == null || !situation.HasHittableEnemies)
                return false;

            int currentIdx = situation.CurrentWeaponSetIndex;
            int altIdx = currentIdx == 0 ? 1 : 0;
            if (currentIdx >= situation.WeaponSetData.Length || altIdx >= situation.WeaponSetData.Length)
                return false;

            var currentSet = situation.WeaponSetData[currentIdx];
            var altSet = situation.WeaponSetData[altIdx];

            if (!altSet.HasWeapons) return false;

            if (currentSet.HasMeleeWeapon && !currentSet.HasRangedWeapon
                && altSet.HasRangedWeapon
                && situation.HittableEnemies.Count <= 1
                && situation.Enemies.Count >= 3)
            {
                float altRange = altSet.PrimaryWeaponRange;
                if (altRange > 0)
                {
                    int enemiesInAltRange = 0;
                    for (int i = 0; i < situation.Enemies.Count; i++)
                    {
                        var enemy = situation.Enemies[i];
                        if (enemy != null && enemy.IsConscious &&
                            CombatCache.GetDistanceInTiles(situation.Unit, enemy) <= altRange)
                            enemiesInAltRange++;
                    }

                    if (enemiesInAltRange >= 3)
                    {
                        if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] ShouldSwitchForEffectiveness: " +
                            $"melee hittable={situation.HittableEnemies.Count}, alt ranged can hit {enemiesInAltRange} enemies");
                        return true;
                    }
                }
            }

            if (currentSet.HasRangedWeapon && !currentSet.HasMeleeWeapon
                && altSet.HasMeleeWeapon
                && situation.HittableEnemies.Count <= 1)
            {
                float meleeReach = altSet.PrimaryWeaponRange > 0 ? altSet.PrimaryWeaponRange : 2f;
                int enemiesInMeleeRange = 0;
                for (int i = 0; i < situation.Enemies.Count; i++)
                {
                    var enemy = situation.Enemies[i];
                    if (enemy != null && enemy.IsConscious &&
                        CombatCache.GetDistanceInTiles(situation.Unit, enemy) <= meleeReach)
                        enemiesInMeleeRange++;
                }

                if (enemiesInMeleeRange >= 2)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] ShouldSwitchForEffectiveness: " +
                        $"ranged hittable={situation.HittableEnemies.Count}, alt melee can hit {enemiesInMeleeRange} enemies in melee range");
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        ///
        /// </summary>
        protected bool CanAlternateWeaponReach(Situation situation)
        {
            if (situation.WeaponSetData == null || situation.NearestEnemy == null)
                return false;

            int altIdx = situation.CurrentWeaponSetIndex == 0 ? 1 : 0;
            if (altIdx >= situation.WeaponSetData.Length) return false;

            var altSet = situation.WeaponSetData[altIdx];
            if (!altSet.HasWeapons) return false;

            float enemyDist = NearestEnemyTiles(situation);

            if (altSet.HasRangedWeapon && altSet.PrimaryWeaponRange > 0)
            {
                if (enemyDist <= altSet.PrimaryWeaponRange)
                {
                    if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] CanAlternateWeaponReach: ranged alt weapon range={altSet.PrimaryWeaponRange:F0} >= enemy dist={enemyDist:F1}");
                    return true;
                }
            }

            if (altSet.HasMeleeWeapon && enemyDist <= 3f)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] CanAlternateWeaponReach: melee alt weapon, enemy at {enemyDist:F1} tiles (within melee)");
                return true;
            }

            float currentMP = CombatAPI.GetCurrentMP(situation.Unit);
            if (currentMP > 0)
            {
                if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] CanAlternateWeaponReach: MP={currentMP:F1} remaining, can move after switch");
                return true;
            }

            if (Main.IsDebugEnabled) Log.Planning.Debug($"[{RoleName}] CanAlternateWeaponReach: false — alt range={altSet.PrimaryWeaponRange:F0}, enemy={enemyDist:F1}, MP=0");
            return false;
        }

        #endregion
    }
}
