using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Logging;
using CompanionAI_v3.Settings;

namespace CompanionAI_v3.Analysis
{
    /// <summary>
    ///
    ///
    ///
    /// </summary>
    public class EnemyTargetingMap
    {
        private readonly Dictionary<BaseUnitEntity, ThreatenedAllyInfo> _enemyToAlly
            = new Dictionary<BaseUnitEntity, ThreatenedAllyInfo>();

        // raw threat matrix — (enemy, ally) → threat score 0/0.5/1
        private readonly Dictionary<(BaseUnitEntity, BaseUnitEntity), float> _threatMatrix
            = new Dictionary<(BaseUnitEntity, BaseUnitEntity), float>();

        // ally vulnerability cache (HP% based)
        private readonly Dictionary<BaseUnitEntity, float> _vulnerabilityCache
            = new Dictionary<BaseUnitEntity, float>();

        public struct ThreatenedAllyInfo
        {
            public BaseUnitEntity Ally;
            public float SquishyThreatScore;  // = threat × vulnerability, max over allies
        }

        private EnemyTargetingMap() { }

        public static EnemyTargetingMap Compute(
            List<BaseUnitEntity> enemies,
            List<BaseUnitEntity> allies)
        {
            var map = new EnemyTargetingMap();
            if (enemies == null || allies == null || enemies.Count == 0 || allies.Count == 0)
                return map;

            //   baseVuln (HP%): 0.5 ~ 1.0
            //   roleMultiplier: Tank=0.7, Sturdy(MaxHP>100)=0.8, Squishy(Support|MaxHP<70)=1.3, default=1.0
            //   final = clamp(base × mult, 0.3, 1.3)
            foreach (var ally in allies)
            {
                if (ally == null || !ally.IsConscious) continue;

                float hpPercent = CombatCache.GetHPPercent(ally);
                float baseVuln = 0.5f + (1f - hpPercent / 100f) * 0.5f;

                AIRole role = RoleDetector.DetectOptimalRole(ally);
                int maxHP = CombatAPI.GetActualMaxHP(ally);

                float roleMultiplier = 1.0f;
                if (role == AIRole.Tank)
                    roleMultiplier = 0.7f;
                else if (maxHP >= 100)
                    roleMultiplier = 0.8f;
                else if (role == AIRole.Support || maxHP < 70)
                    roleMultiplier = 1.3f;

                float vulnerability = System.Math.Max(0.3f, System.Math.Min(1.3f, baseVuln * roleMultiplier));
                map._vulnerabilityCache[ally] = vulnerability;

                if (Main.IsDebugEnabled)
                    Log.Analysis.Debug($"[EnemyTargetingMap] {ally.CharacterName}: vulnerability={vulnerability:F2} (HP%={hpPercent:F0}, role={role}, maxHP={maxHP})");
            }

            int totalThreats = 0;
            foreach (var enemy in enemies)
            {
                if (enemy == null || !enemy.IsConscious) continue;

                BaseUnitEntity bestThreatenedAlly = null;
                float bestSquishyScore = 0f;

                foreach (var ally in allies)
                {
                    if (ally == null || !ally.IsConscious) continue;

                    float threat = CombatAPI.GetEnemyTurnThreatScore(enemy, ally.Position);
                    if (threat <= 0f) continue;

                    map._threatMatrix[(enemy, ally)] = threat;
                    totalThreats++;

                    float vuln = map._vulnerabilityCache.TryGetValue(ally, out var v) ? v : 0.5f;
                    float squishyScore = threat * vuln;
                    if (squishyScore > bestSquishyScore)
                    {
                        bestSquishyScore = squishyScore;
                        bestThreatenedAlly = ally;
                    }
                }

                if (bestThreatenedAlly != null)
                {
                    map._enemyToAlly[enemy] = new ThreatenedAllyInfo
                    {
                        Ally = bestThreatenedAlly,
                        SquishyThreatScore = bestSquishyScore
                    };
                }
            }

            if (Main.IsDebugEnabled)
                Log.Analysis.Debug($"[EnemyTargetingMap] {map._enemyToAlly.Count}/{enemies.Count} enemies threatening allies, {totalThreats} threat pairs computed");

            return map;
        }

        public BaseUnitEntity GetMostThreatenedAlly(BaseUnitEntity enemy)
        {
            if (enemy == null) return null;
            return _enemyToAlly.TryGetValue(enemy, out var info) ? info.Ally : null;
        }

        public float GetThreatScore(BaseUnitEntity enemy, BaseUnitEntity ally)
        {
            if (enemy == null || ally == null) return 0f;
            return _threatMatrix.TryGetValue((enemy, ally), out var s) ? s : 0f;
        }

        public float GetAllyVulnerability(BaseUnitEntity ally)
        {
            if (ally == null) return 0f;
            return _vulnerabilityCache.TryGetValue(ally, out var v) ? v : 0.5f;
        }

        /// <summary>
        /// = max over allies (threat(e,a) × vulnerability(a))
        /// </summary>
        public float GetSquishyThreatScore(BaseUnitEntity enemy)
        {
            if (enemy == null) return 0f;
            return _enemyToAlly.TryGetValue(enemy, out var info) ? info.SquishyThreatScore : 0f;
        }

        public int ThreatenedAllyCount => _enemyToAlly.Count;
    }
}
