using System.Collections.Generic;
using UnityEngine;
using Kingmaker.EntitySystem.Entities;
using CompanionAI_v3.Analysis;
using CompanionAI_v3.Core;
using CompanionAI_v3.GameInterface;
using CompanionAI_v3.Settings;

namespace CompanionAI_v3.UI
{
    /// <summary>
    ///
    ///
    /// </summary>
    public static class LLMVisualOverlay
    {
        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════
        private static BaseUnitEntity _actingUnit;
        private static TurnPlan _currentPlan;
        private static List<BaseUnitEntity> _rankedEnemies;
        private static int _priorityOriginalIdx = -1;

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════
        private static Texture2D _circleSoft;
        private static Texture2D _circleRing;
        private static Texture2D _pixelWhite;

        private static GUIStyle _rankStyle;
        private static GUIStyle _actionStyle;
        private static GUIStyle _labelStyle;
        private static GUIStyle _unitLabelStyle;
        private static bool _stylesInit;

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════

        public static void SetContext(
            BaseUnitEntity actingUnit,
            TurnPlan plan,
            Situation situation,
            int priorityOriginalIdx)
        {
            _actingUnit = actingUnit;
            _currentPlan = plan;
            _priorityOriginalIdx = priorityOriginalIdx;
            _rankedEnemies = ComputeRankedEnemies(actingUnit, situation, plan, priorityOriginalIdx);
        }

        private static List<BaseUnitEntity> ComputeRankedEnemies(
            BaseUnitEntity unit, Situation situation, TurnPlan plan, int priorityOriginalIdx)
        {
            var result = new List<BaseUnitEntity>(3);
            if (situation?.Enemies == null) return result;

            var remaining = new List<BaseUnitEntity>();
            foreach (var e in situation.Enemies)
            {
                if (e == null || e.LifeState.IsDead) continue;
                remaining.Add(e);
            }
            if (remaining.Count == 0) return result;

            BaseUnitEntity top = InferFirstAttackTarget(plan);

            if (top == null || top.LifeState.IsDead)
            {
                if (priorityOriginalIdx >= 0 && priorityOriginalIdx < situation.Enemies.Count)
                    top = situation.Enemies[priorityOriginalIdx];
            }
            if (top == null || top.LifeState.IsDead) top = situation.BestTarget;
            if (top == null || top.LifeState.IsDead)
                top = FindHighestThreat(remaining, unit, situation);

            if (top != null && !top.LifeState.IsDead)
            {
                result.Add(top);
                remaining.Remove(top);
            }

            while (result.Count < 3 && remaining.Count > 0)
            {
                var next = FindHighestThreat(remaining, unit, situation);
                if (next == null) break;
                result.Add(next);
                remaining.Remove(next);
            }

            return result;
        }

        private static BaseUnitEntity InferFirstAttackTarget(TurnPlan plan)
        {
            if (plan?.AllActions == null) return null;
            foreach (var action in plan.AllActions)
            {
                if (action == null) continue;
                if (action.Type != ActionType.Attack && action.Type != ActionType.Special) continue;
                var target = action.Target?.Entity as BaseUnitEntity;
                if (target != null && !target.LifeState.IsDead) return target;
            }
            return null;
        }

        private static BaseUnitEntity FindHighestThreat(List<BaseUnitEntity> list, BaseUnitEntity unit, Situation situation)
        {
            BaseUnitEntity best = null;
            float bestScore = -1f;
            foreach (var e in list)
            {
                if (e == null || e.LifeState.IsDead) continue;
                float score = ComputeThreatScore(e, unit, situation);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = e;
                }
            }
            return best;
        }

        private static float ComputeThreatScore(BaseUnitEntity enemy, BaseUnitEntity unit, Situation situation)
        {
            if (enemy == null) return 0f;
            float score = 0f;
            float hp = CombatAPI.GetHPPercent(enemy);
            float dist = unit != null ? CombatAPI.GetDistanceInTiles(unit, enemy) : 20f;

            if (situation?.BestTarget != null && enemy.UniqueId == situation.BestTarget.UniqueId)
                score += 1000f;

            if (hp < 20f) score += 500f;  // finishable
            else score += (100f - hp);

            if (dist < 20f) score += (20f - dist) * 2f;
            return score;
        }

        public static void Clear()
        {
            _actingUnit = null;
            _currentPlan = null;
            _rankedEnemies = null;
            _priorityOriginalIdx = -1;
        }

        public static void OnGUI()
        {
            if (!Main.Enabled) return;
            if (ModSettings.Instance?.EnableLLMVisualOverlay != true) return;
            if (_actingUnit == null) return;
            if (Camera.main == null) return;

            InitTexturesIfNeeded();
            InitStylesIfNeeded();

            DrawActingUnitLabel();
            DrawThreatRanking();
            DrawActionPreview();
        }

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════

        private static void DrawActingUnitLabel()
        {
            if (_actingUnit == null || _actingUnit.LifeState.IsDead) return;
            if (!WorldToScreen(_actingUnit.Position, out Vector2 screen, out _)) return;

            string unitName = _actingUnit.CharacterName ?? "Unit";
            string label = $"{unitName}'s PLAN";

            DrawTextWithShadow(label, screen.x, screen.y - 90f, 220f, 18f, _unitLabelStyle);
        }

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════

        private static void DrawThreatRanking()
        {
            if (_rankedEnemies == null || _rankedEnemies.Count == 0) return;

            int maxRanks = Mathf.Min(_rankedEnemies.Count, 3);
            for (int rank = 0; rank < maxRanks; rank++)
            {
                var enemy = _rankedEnemies[rank];
                if (enemy == null || enemy.LifeState.IsDead) continue;

                if (!WorldToScreen(enemy.Position, out Vector2 screen, out _)) continue;

                float size = rank == 0 ? 46f : (rank == 1 ? 32f : 24f);
                Color color = rank == 0 ? new Color(1f, 0.85f, 0.2f, 0.95f)
                            : rank == 1 ? new Color(1f, 0.55f, 0.1f, 0.85f)
                            : new Color(0.7f, 0.7f, 0.7f, 0.75f);

                float offsetY = 55f + rank * 4f;
                var rect = new Rect(screen.x - size / 2f, screen.y - offsetY - size / 2f, size, size);

                GUI.color = color;
                GUI.DrawTexture(rect, _circleSoft);
                GUI.color = Color.white;

                string label = rank == 0 ? "★" : (rank + 1).ToString();
                _rankStyle.fontSize = rank == 0 ? 28 : 18;
                GUI.Label(rect, label, _rankStyle);

                string descLabel = rank == 0 ? "TOP THREAT"
                                 : rank == 1 ? "THREAT #2"
                                             : "THREAT #3";
                DrawTextWithShadow(descLabel, screen.x, screen.y - offsetY + size / 2f + 2f, 150f, 14f, _labelStyle);
            }
        }

        private static void DrawTextWithShadow(string text, float cx, float top, float width, float height, GUIStyle style)
        {
            var rect = new Rect(cx - width / 2f, top, width, height);
            GUI.color = new Color(0f, 0f, 0f, 0.85f);
            var shadow = rect; shadow.x += 1f; shadow.y += 1f;
            GUI.Label(shadow, text, style);
            GUI.color = Color.white;
            GUI.Label(rect, text, style);
        }

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════

        private static void DrawActionPreview()
        {
            if (_currentPlan == null) return;
            var actions = _currentPlan.AllActions;
            if (actions == null || actions.Count == 0) return;

            Vector3 effectivePos = _actingUnit != null ? _actingUnit.Position : Vector3.zero;

            int step = 0;
            for (int i = 0; i < actions.Count; i++)
            {
                var action = actions[i];
                if (action == null) continue;
                if (action.Type == ActionType.EndTurn) continue;

                step++;
                if (step > 6) break;

                Vector3 targetWorldPos = GetActionWorldPos(action, effectivePos);
                if (ShouldDrawConnectionLine(action))
                {
                    Color lineColor = GetActionColor(action.Type);
                    lineColor.a = 0.75f;
                    DrawWorldLine(effectivePos, targetWorldPos, lineColor, action.Type == ActionType.Move ? 3f : 2f);
                }

                DrawSingleActionPreview(action, step, effectivePos, targetWorldPos);

                if (action.Type == ActionType.Move && action.MoveDestination.HasValue)
                    effectivePos = action.MoveDestination.Value;
            }
        }

        private static bool ShouldDrawConnectionLine(PlannedAction action)
        {
            switch (action.Type)
            {
                case ActionType.Move:
                case ActionType.Attack:
                case ActionType.Special:
                case ActionType.Heal:
                case ActionType.Support:
                case ActionType.Debuff:
                    return true;
                default:
                    return false;
            }
        }

        private static Vector3 GetActionWorldPos(PlannedAction action, Vector3 selfPos)
        {
            switch (action.Type)
            {
                case ActionType.Move:
                    return action.MoveDestination ?? selfPos;
                case ActionType.Buff:
                case ActionType.Reload:
                case ActionType.WeaponSwitch:
                    return selfPos;
                default:
                    return GetTargetPosition(action);
            }
        }

        private static Color GetActionColor(ActionType type)
        {
            switch (type)
            {
                case ActionType.Move: return new Color(0.4f, 0.8f, 1f, 1f);
                case ActionType.Attack:
                case ActionType.Special: return new Color(1f, 0.35f, 0.3f, 1f);
                case ActionType.Buff: return new Color(0.7f, 1f, 0.5f, 1f);
                case ActionType.Heal: return new Color(0.3f, 1f, 0.6f, 1f);
                case ActionType.Support: return new Color(0.3f, 1f, 0.6f, 1f);
                case ActionType.Debuff: return new Color(0.9f, 0.5f, 1f, 1f);
                default: return new Color(0.8f, 0.8f, 0.8f, 1f);
            }
        }

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════

        private static void DrawWorldLine(Vector3 worldStart, Vector3 worldEnd, Color color, float thickness)
        {
            if (!WorldToScreen(worldStart, out Vector2 s, out _)) return;
            if (!WorldToScreen(worldEnd, out Vector2 e, out _)) return;
            DrawScreenLine(s, e, color, thickness);
        }

        private static void DrawScreenLine(Vector2 start, Vector2 end, Color color, float thickness)
        {
            Matrix4x4 prevMatrix = GUI.matrix;
            Color prevColor = GUI.color;

            Vector2 delta = end - start;
            float length = delta.magnitude;
            if (length < 1f) return;

            float angleDeg = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;

            GUIUtility.RotateAroundPivot(angleDeg, start);
            GUI.color = color;
            GUI.DrawTexture(new Rect(start.x, start.y - thickness / 2f, length, thickness), _pixelWhite);

            GUI.color = prevColor;
            GUI.matrix = prevMatrix;
        }

        private static void DrawSingleActionPreview(PlannedAction action, int step, Vector3 effectivePos, Vector3 targetWorldPos)
        {
            Vector3 worldPos;
            Color iconColor;
            string actionLabel;

            switch (action.Type)
            {
                case ActionType.Move:
                    worldPos = targetWorldPos;
                    iconColor = new Color(0.4f, 0.8f, 1f, 0.85f);
                    actionLabel = "MOVE";
                    break;

                case ActionType.Attack:
                case ActionType.Special:
                    worldPos = targetWorldPos;
                    iconColor = new Color(1f, 0.35f, 0.3f, 0.9f);
                    actionLabel = "ATTACK";
                    break;

                case ActionType.Buff:
                    worldPos = effectivePos;
                    iconColor = new Color(0.7f, 1f, 0.5f, 0.85f);
                    actionLabel = "BUFF";
                    break;

                case ActionType.Heal:
                    worldPos = targetWorldPos;
                    iconColor = new Color(0.3f, 1f, 0.6f, 0.9f);
                    actionLabel = "HEAL";
                    break;

                case ActionType.Support:
                    worldPos = targetWorldPos;
                    iconColor = new Color(0.3f, 1f, 0.6f, 0.9f);
                    actionLabel = "SUPPORT";
                    break;

                case ActionType.Debuff:
                    worldPos = targetWorldPos;
                    iconColor = new Color(0.9f, 0.5f, 1f, 0.9f);
                    actionLabel = "DEBUFF";
                    break;

                case ActionType.Reload:
                    worldPos = effectivePos;
                    iconColor = new Color(0.8f, 0.8f, 0.8f, 0.8f);
                    actionLabel = "RELOAD";
                    break;

                case ActionType.WeaponSwitch:
                    worldPos = effectivePos;
                    iconColor = new Color(0.8f, 0.8f, 0.8f, 0.8f);
                    actionLabel = "SWAP";
                    break;

                default:
                    return;
            }

            if (!WorldToScreen(worldPos, out Vector2 screen, out _)) return;

            bool isAoE = TryGetAoeCircleRadiusMeters(action, out float aoeRadiusMeters);
            if (!isAoE)
            {
                isAoE = (action.AllTargets != null && action.AllTargets.Count > 1)
                      || (action.Target != null && action.Target.Entity == null && action.Target.Point != default);
            }
            else
            {
                float pixelRadius = WorldRadiusToScreenPixels(worldPos, aoeRadiusMeters);
                if (pixelRadius >= 10f)
                {
                    float diameter = pixelRadius * 2f;
                    var aoeRect = new Rect(screen.x - pixelRadius, screen.y - pixelRadius, diameter, diameter);
                    Color aoeColor = iconColor; aoeColor.a *= 0.35f;
                    GUI.color = aoeColor;
                    GUI.DrawTexture(aoeRect, _circleRing);
                    GUI.color = Color.white;
                }
            }
            if (isAoE) actionLabel = actionLabel + " (AoE)";

            float size = 30f;
            var rect = new Rect(screen.x - size / 2f, screen.y - size / 2f, size, size);
            GUI.color = iconColor;
            GUI.DrawTexture(rect, _circleSoft);
            GUI.color = Color.white;
            _actionStyle.fontSize = 16;
            GUI.Label(rect, step.ToString(), _actionStyle);

            DrawTextWithShadow(actionLabel, screen.x, screen.y + size / 2f + 2f, 140f, 16f, _labelStyle);
        }

        private static Vector3 GetTargetPosition(PlannedAction action)
        {
            if (action?.Target == null) return Vector3.zero;
            var entity = action.Target.Entity as BaseUnitEntity;
            if (entity != null) return entity.Position;
            return action.Target.Point;
        }

        private static bool TryGetAoeCircleRadiusMeters(PlannedAction action, out float radiusMeters)
        {
            radiusMeters = 0f;
            if (action?.Ability == null) return false;

            var patternType = CombatAPI.GetPatternType(action.Ability);
            if (patternType.HasValue && patternType.Value != Kingmaker.Blueprints.PatternType.Circle)
                return false;

            float radiusTiles = CombatAPI.GetAoERadius(action.Ability);
            if (radiusTiles <= 0f) return false;

            radiusMeters = radiusTiles * CombatAPI.GridCellSize;
            return true;
        }

        private static float WorldRadiusToScreenPixels(Vector3 worldCenter, float worldRadius)
        {
            if (Camera.main == null) return 0f;
            Vector3 offset = worldCenter + Camera.main.transform.right * worldRadius;

            Vector3 spCenter = Camera.main.WorldToScreenPoint(worldCenter);
            Vector3 spOffset = Camera.main.WorldToScreenPoint(offset);
            if (spCenter.z <= 0f || spOffset.z <= 0f) return 0f;

            return Vector2.Distance(
                new Vector2(spCenter.x, spCenter.y),
                new Vector2(spOffset.x, spOffset.y));
        }

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════

        private static bool WorldToScreen(Vector3 world, out Vector2 screen, out float depth)
        {
            screen = default;
            depth = 0f;
            if (Camera.main == null) return false;

            Vector3 sp = Camera.main.WorldToScreenPoint(world);
            depth = sp.z;
            if (sp.z <= 0f) return false;

            screen = new Vector2(sp.x, Screen.height - sp.y);
            return true;
        }

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════

        private static void InitTexturesIfNeeded()
        {
            if (_circleSoft == null) _circleSoft = CreateSoftCircle(64, 2f);
            if (_circleRing == null) _circleRing = CreateRing(96, 3f);
            if (_pixelWhite == null) _pixelWhite = CreatePixel(Color.white);
        }

        private static Texture2D CreateSoftCircle(int size, float edgeSmooth)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float r = size / 2f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - r + 0.5f;
                    float dy = y - r + 0.5f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float alpha = Mathf.Clamp01((r - d) / edgeSmooth);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
            }
            tex.filterMode = FilterMode.Bilinear;
            tex.Apply();
            return tex;
        }

        private static Texture2D CreateRing(int size, float thickness)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float r = size / 2f;
            float inner = r - thickness;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - r + 0.5f;
                    float dy = y - r + 0.5f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float alpha = 0f;
                    if (d <= r && d >= inner)
                    {
                        float edge = Mathf.Min(r - d, d - inner);
                        alpha = Mathf.Clamp01(edge);
                    }
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
            }
            tex.filterMode = FilterMode.Bilinear;
            tex.Apply();
            return tex;
        }

        private static Texture2D CreatePixel(Color color)
        {
            var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            tex.SetPixel(0, 0, color);
            tex.Apply();
            return tex;
        }

        // ═══════════════════════════════════════════════════════════
        // ═══════════════════════════════════════════════════════════

        private static void InitStylesIfNeeded()
        {
            if (_stylesInit) return;

            _rankStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 20,
                fontStyle = FontStyle.Bold,
                normal = { textColor = Color.black }
            };

            _actionStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                normal = { textColor = Color.white }
            };

            _labelStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                normal = { textColor = Color.white }
            };

            _unitLabelStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 15,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(1f, 0.9f, 0.4f) }
            };

            _stylesInit = true;
        }
    }
}
