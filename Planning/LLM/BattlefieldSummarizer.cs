// Planning/LLM/BattlefieldSummarizer.cs
using System.Collections.Generic;
using System.Text;
using Kingmaker.EntitySystem.Entities;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Settings;

namespace CompanionAI_v3.Planning.LLM
{
    public static class BattlefieldSummarizer
    {
        private static readonly StringBuilder _sb = new StringBuilder(512);

        private static readonly List<BaseUnitEntity> _tempClusterCheck = new List<BaseUnitEntity>(16);

        public static string Summarize(Situation situation)
        {
            if (situation?.Unit == null) return "(no situation)";

            _sb.Clear();

            AppendUnitLine(situation);
            AppendWeaponLine(situation);
            AppendAlliesLine(situation);
            AppendEnemiesLine(situation);
            AppendSituationLine(situation);
            AppendKeyFactorsLine(situation);

            return _sb.ToString();
        }

        // ────────────────────────────────────────────
        // **Unit:** Argenta (DPS, HP:85%, AP:4, MP:10)
        // ────────────────────────────────────────────
        private static void AppendUnitLine(Situation situation)
        {
            string name = situation.Unit.CharacterName ?? "Unit";
            AIRole role = RoleDetector.DetectOptimalRole(situation.Unit);
            string roleName = role.ToString();

            _sb.Append("**Unit:** ").Append(name)
               .Append(" (").Append(roleName)
               .Append(", HP:").Append(situation.HPPercent.ToString("F0")).Append('%')
               .Append(", AP:").Append(situation.CurrentAP.ToString("F0"))
               .Append(", MP:").Append(situation.CurrentMP.ToString("F0"))
               .Append(")\n");
        }

        // ────────────────────────────────────────────
        // **Weapon:** Bolter (ranged, range 12)
        // ────────────────────────────────────────────
        private static void AppendWeaponLine(Situation situation)
        {
            _sb.Append("**Weapon:** ");

            var wp = situation.WeaponRange;
            if (wp.IsMelee)
            {
                _sb.Append("Melee");
            }
            else
            {
                _sb.Append("Ranged (range ").Append(wp.EffectiveRange.ToString("F0")).Append(')');
            }

            if (wp.IsScatter) _sb.Append(", scatter");
            if (wp.HasDirectionalPattern) _sb.Append(", directional");
            if (situation.NeedsReload) _sb.Append(", NEEDS RELOAD");

            _sb.Append('\n');
        }

        // ────────────────────────────────────────────
        // **Allies:** Abelard (Tank, HP:93%, 5 tiles), ...
        // ────────────────────────────────────────────
        private static void AppendAlliesLine(Situation situation)
        {
            var allies = situation.CombatantAllies;
            if (allies == null || allies.Count == 0)
            {
                _sb.Append("**Allies:** none\n");
                return;
            }

            _sb.Append("**Allies:** ");
            bool first = true;

            for (int i = 0; i < allies.Count; i++)
            {
                var ally = allies[i];
                if (ally == null || !ally.IsConscious) continue;
                if (ally == situation.Unit) continue;

                if (!first) _sb.Append(", ");
                first = false;

                string aName = ally.CharacterName ?? "Ally";
                float aHP = CombatAPI.GetHPPercent(ally);
                float aDist = CombatAPI.GetDistanceInTiles(situation.Unit, ally);
                AIRole aRole = RoleDetector.DetectOptimalRole(ally);

                _sb.Append(aName).Append(" (").Append(aRole.ToString())
                   .Append(", HP:").Append(aHP.ToString("F0")).Append('%')
                   .Append(", ").Append(aDist.ToString("F0")).Append(" tiles");

                if (aHP < 30f) _sb.Append(" CRITICAL");
                _sb.Append(')');
            }

            if (first) _sb.Append("none");
            _sb.Append('\n');
        }

        // ────────────────────────────────────────────
        // **Enemies:** Psyker (HP:40%, 5 tiles, HIGH PRIORITY), Cultist x2 (clustered, 8 tiles), ...
        // ────────────────────────────────────────────
        private static void AppendEnemiesLine(Situation situation)
        {
            var enemies = situation.Enemies;
            if (enemies == null || enemies.Count == 0)
            {
                _sb.Append("**Enemies:** none\n");
                return;
            }

            _tempClusterCheck.Clear();
            for (int i = 0; i < enemies.Count; i++)
            {
                if (enemies[i] != null && enemies[i].IsConscious)
                    _tempClusterCheck.Add(enemies[i]);
            }

            var clustered = new HashSet<BaseUnitEntity>();
            for (int i = 0; i < _tempClusterCheck.Count; i++)
            {
                int nearCount = 0;
                for (int j = 0; j < _tempClusterCheck.Count; j++)
                {
                    if (i == j) continue;
                    float d = CombatAPI.GetDistanceInTiles(_tempClusterCheck[i], _tempClusterCheck[j]);
                    if (d <= 3f) nearCount++;
                }
                if (nearCount >= 2) clustered.Add(_tempClusterCheck[i]);
            }

            var nameGroups = new Dictionary<string, List<BaseUnitEntity>>(8);
            for (int i = 0; i < _tempClusterCheck.Count; i++)
            {
                var e = _tempClusterCheck[i];
                string eName = e.CharacterName ?? "Enemy";

                bool isBestTarget = situation.BestTarget != null
                    && e.UniqueId == situation.BestTarget.UniqueId;
                bool isLowHP = CombatAPI.GetHPPercent(e) < 40f;

                if (isBestTarget || isLowHP)
                {
                    nameGroups["__unique_" + i] = new List<BaseUnitEntity> { e };
                }
                else
                {
                    if (!nameGroups.ContainsKey(eName))
                        nameGroups[eName] = new List<BaseUnitEntity>(4);
                    nameGroups[eName].Add(e);
                }
            }

            _sb.Append("**Enemies:** ");
            bool first = true;

            foreach (var kvp in nameGroups)
            {
                if (!first) _sb.Append(", ");
                first = false;

                var group = kvp.Value;
                if (group.Count == 1)
                {
                    var e = group[0];
                    AppendSingleEnemy(e, situation, clustered);
                }
                else
                {
                    string gName = kvp.Key;
                    _sb.Append(gName).Append(" x").Append(group.Count);

                    float totalDist = 0f;
                    bool anyClust = false;
                    for (int i = 0; i < group.Count; i++)
                    {
                        totalDist += CombatAPI.GetDistanceInTiles(situation.Unit, group[i]);
                        if (clustered.Contains(group[i])) anyClust = true;
                    }
                    float avgDist = totalDist / group.Count;

                    _sb.Append(" (");
                    if (anyClust) _sb.Append("clustered, ");
                    _sb.Append(avgDist.ToString("F0")).Append(" tiles)");
                }
            }

            if (first) _sb.Append("none");
            _sb.Append('\n');
        }

        private static void AppendSingleEnemy(BaseUnitEntity enemy, Situation situation,
            HashSet<BaseUnitEntity> clustered)
        {
            string eName = enemy.CharacterName ?? "Enemy";
            float eHP = CombatAPI.GetHPPercent(enemy);
            float eDist = CombatAPI.GetDistanceInTiles(situation.Unit, enemy);

            _sb.Append(eName)
               .Append(" (HP:").Append(eHP.ToString("F0")).Append('%')
               .Append(", ").Append(eDist.ToString("F0")).Append(" tiles");

            bool isBestTarget = situation.BestTarget != null
                && enemy.UniqueId == situation.BestTarget.UniqueId;

            if (isBestTarget) _sb.Append(", HIGH PRIORITY");
            if (clustered.Contains(enemy)) _sb.Append(", clustered");
            if (situation.CanKillBestTarget && isBestTarget) _sb.Append(", finishable");

            _sb.Append(')');
        }

        // ────────────────────────────────────────────
        // **Situation:** Round 3, 6 vs 4, allies have advantage
        // ────────────────────────────────────────────
        private static void AppendSituationLine(Situation situation)
        {
            int round = GetCurrentRound();
            int allyCount = (situation.CombatantAllies?.Count ?? 0) + 1; // +1 for self
            int enemyCount = situation.Enemies?.Count ?? 0;

            _sb.Append("**Situation:** ");
            if (round > 0) _sb.Append("Round ").Append(round).Append(", ");
            _sb.Append(allyCount).Append(" vs ").Append(enemyCount);

            if (allyCount > enemyCount + 1)
                _sb.Append(", allies have advantage");
            else if (enemyCount > allyCount + 1)
                _sb.Append(", enemies have advantage");
            else
                _sb.Append(", balanced");

            if (situation.IsInDanger) _sb.Append(", UNIT IN DANGER");
            if (situation.IsInEnemyOverwatchZone) _sb.Append(", in overwatch zone");
            _sb.Append('\n');
        }

        // ────────────────────────────────────────────
        // **Key factors:** Psyker is finishable, 2 cultists clustered (AoE opportunity), ...
        // ────────────────────────────────────────────
        private static void AppendKeyFactorsLine(Situation situation)
        {
            _sb.Append("**Key factors:** ");
            bool first = true;

            if (situation.CanKillBestTarget && situation.BestTarget != null)
            {
                string tName = situation.BestTarget.CharacterName ?? "target";
                AppendFactor(ref first, $"{tName} is finishable");
            }

            if (situation.HasAoEAttacks && situation.Enemies != null)
            {
                int clusteredCount = CountClusteredEnemies(situation.Enemies);
                if (clusteredCount >= 3)
                    AppendFactor(ref first, $"{clusteredCount} enemies clustered (AoE opportunity)");
            }

            if (situation.MostWoundedAlly != null)
            {
                float mwHP = CombatAPI.GetHPPercent(situation.MostWoundedAlly);
                if (mwHP < 30f)
                {
                    string mwName = situation.MostWoundedAlly.CharacterName ?? "ally";
                    AppendFactor(ref first, $"{mwName} needs healing ({mwHP:F0}% HP)");
                }
            }

            if (situation.IsHPCritical)
                AppendFactor(ref first, "self HP critical");

            if (situation.NeedsReload)
                AppendFactor(ref first, "needs reload");

            if (!situation.HasHittableEnemies && situation.HasLivingEnemies)
                AppendFactor(ref first, "no enemies in range, must reposition");

            if (situation.NeedsAoEEvacuation)
                AppendFactor(ref first, "standing in hazardous zone");

            if (first) _sb.Append("none");
            _sb.Append('\n');
        }

        private static void AppendFactor(ref bool first, string factor)
        {
            if (!first) _sb.Append(", ");
            _sb.Append(factor);
            first = false;
        }

        private static int CountClusteredEnemies(List<BaseUnitEntity> enemies)
        {
            int count = 0;
            for (int i = 0; i < enemies.Count; i++)
            {
                var e = enemies[i];
                if (e == null || !e.IsConscious) continue;

                int nearCount = 0;
                for (int j = 0; j < enemies.Count; j++)
                {
                    if (i == j) continue;
                    var o = enemies[j];
                    if (o == null || !o.IsConscious) continue;
                    if (CombatAPI.GetDistanceInTiles(e, o) <= 3f) nearCount++;
                }
                if (nearCount >= 2) count++;
            }
            return count;
        }

        private static int GetCurrentRound()
        {
            try
            {
                return Kingmaker.Game.Instance?.TurnController?.CombatRound ?? 0;
            }
            catch
            {
                return 0;
            }
        }
    }
}
