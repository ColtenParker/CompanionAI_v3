using UnityEngine;
using CompanionAI_v3.Settings;

namespace CompanionAI_v3.UI
{
    public class DecisionOverlayBehaviour : MonoBehaviour
    {
        private void OnGUI()
        {
            TacticalOverlayUI.OnGUI();
            LLMCombatPanel.DrawGUI();
            LLMVisualOverlay.OnGUI();
        }
    }

    public static class TacticalOverlayUI
    {
        private static GameObject _overlayGO;

        private static string _unitName;
        private static string[] _lines;
        private static Color _nameColor = new Color(1f, 0.85f, 0.4f);

        private static float _showStartTime;
        private static float _duration;
        private static bool _isVisible;

        private static GUIStyle _nameStyle;
        private static GUIStyle _lineStyle;
        private static float _lastScale;

        public static void Initialize()
        {
            if (_overlayGO != null) return;
            _overlayGO = new GameObject("CompanionAI_TacticalOverlay");
            _overlayGO.AddComponent<DecisionOverlayBehaviour>();
            Object.DontDestroyOnLoad(_overlayGO);
        }

        public static void Destroy()
        {
            if (_overlayGO != null)
            {
                Object.Destroy(_overlayGO);
                _overlayGO = null;
            }
            _nameStyle = null;
            _lineStyle = null;
            _isVisible = false;
        }

        private static bool _bypassOverlayCheck;

        public static void Show(string unitName, string[] lines, Color nameColor, float duration = 5f)
        {
            if (lines == null || lines.Length == 0) return;

            _unitName = unitName;
            _lines = lines;
            _nameColor = nameColor;
            _duration = duration;
            _showStartTime = Time.unscaledTime;
            _isVisible = true;
            _bypassOverlayCheck = false;
        }

        public static void ShowAlways(string unitName, string[] lines, Color nameColor, float duration = 5f)
        {
            Show(unitName, lines, nameColor, duration);
            _bypassOverlayCheck = true;
        }

        public static void Hide()
        {
            _isVisible = false;
            _lines = null;
        }

        public static bool IsVisible => _isVisible;

        public static void OnGUI()
        {
            if (!_isVisible) return;
            if (_lines == null || _lines.Length == 0) return;
            if (!Main.Enabled) return;
            if (!_bypassOverlayCheck && ModSettings.Instance?.EnableDecisionOverlay != true) return;

            float elapsed = Time.unscaledTime - _showStartTime;
            if (elapsed >= _duration)
            {
                _isVisible = false;
                return;
            }

            float alpha = 1f;
            float fadeStart = _duration - 1f;
            if (elapsed > fadeStart)
            {
                alpha = 1f - ((elapsed - fadeStart) / 1f);
            }

            float scale = Mathf.Clamp(
                ModSettings.Instance?.DecisionOverlayScale ?? 1f, 0.8f, 2.0f);
            InitStyles(scale);

            float padding = 12f * scale;
            float lineHeight = 22f * scale;
            float nameHeight = 26f * scale;
            float maxWidth = 500f * scale;

            float panelHeight = nameHeight + (_lines.Length * lineHeight) + padding * 2;
            float panelWidth = maxWidth + padding * 2;

            float panelX = (Screen.width / 2f) + 80f * scale;
            float panelY = Screen.height - panelHeight - 180f * scale;

            Color bgColor = new Color(0f, 0f, 0f, 0.7f * alpha);
            GUI.color = bgColor;
            GUI.Box(new Rect(panelX, panelY, panelWidth, panelHeight), "");
            GUI.color = Color.white;

            float y = panelY + padding;

            Color fadedNameColor = _nameColor;
            fadedNameColor.a = alpha;
            _nameStyle.normal.textColor = fadedNameColor;
            GUI.Label(new Rect(panelX + padding, y, maxWidth, nameHeight), _unitName, _nameStyle);
            y += nameHeight;

            Color lineColor = new Color(0.9f, 0.9f, 0.85f, alpha);
            _lineStyle.normal.textColor = lineColor;
            foreach (var line in _lines)
            {
                if (string.IsNullOrEmpty(line)) continue;
                GUI.Label(new Rect(panelX + padding, y, maxWidth, lineHeight), line, _lineStyle);
                y += lineHeight;
            }
        }

        private static void InitStyles(float scale)
        {
            if (_nameStyle != null && Mathf.Abs(_lastScale - scale) < 0.01f) return;
            _lastScale = scale;

            _nameStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.RoundToInt(16 * scale),
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft
            };

            _lineStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.RoundToInt(14 * scale),
                fontStyle = FontStyle.Normal,
                alignment = TextAnchor.MiddleLeft,
                wordWrap = true
            };
        }
    }

    public static class DirectiveOverlayUI
    {
        public static void Initialize() => TacticalOverlayUI.Initialize();
        public static void Destroy() => TacticalOverlayUI.Destroy();
    }
}
