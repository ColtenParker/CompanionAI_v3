using System;
using System.Collections.Generic;
using UnityEngine;
using CompanionAI_v3.Settings;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.Analysis
{
    public enum CurveType
    {
        Linear,

        Quadratic,

        Logistic,

        Polynomial,

        Exponential,

        InverseLogistic
    }

    [Serializable]
    public class ResponseCurve
    {
        public CurveType Type { get; set; } = CurveType.Linear;

        public float MinInput { get; set; } = 0f;

        public float MaxInput { get; set; } = 1f;

        public float MinOutput { get; set; } = 0f;

        public float MaxOutput { get; set; } = 100f;

        public float Steepness { get; set; } = 10f;

        public float Midpoint { get; set; } = 0.5f;

        public float Exponent { get; set; } = 2f;

        public float Slope { get; set; } = 1f;

        public float Intercept { get; set; } = 0f;

        public ResponseCurve() { }

        public ResponseCurve(CurveType type, float minInput, float maxInput, float minOutput, float maxOutput)
        {
            Type = type;
            MinInput = minInput;
            MaxInput = maxInput;
            MinOutput = minOutput;
            MaxOutput = maxOutput;
        }

        public float Evaluate(float input)
        {
            float range = MaxInput - MinInput;
            float normalized = range > 0.001f
                ? Mathf.Clamp01((input - MinInput) / range)
                : 0f;

            float curved = ApplyCurve(normalized);

            return Mathf.Lerp(MinOutput, MaxOutput, curved);
        }

        private float ApplyCurve(float t)
        {
            switch (Type)
            {
                case CurveType.Linear:
                    return t;

                case CurveType.Quadratic:
                    return t * t;

                case CurveType.Logistic:
                    // Sigmoid: 1 / (1 + e^(-k*(t-mid)))
                    float x = (t - Midpoint) * Steepness;
                    return 1f / (1f + Mathf.Exp(-x));

                case CurveType.InverseLogistic:
                    float x2 = (t - Midpoint) * Steepness;
                    return 1f - (1f / (1f + Mathf.Exp(-x2)));

                case CurveType.Polynomial:
                    return Mathf.Pow(t, Exponent);

                case CurveType.Exponential:
                    if (Steepness <= 0.001f) return t;
                    float expVal = Mathf.Exp(t * Steepness) - 1f;
                    float expMax = Mathf.Exp(Steepness) - 1f;
                    return expMax > 0.001f ? expVal / expMax : t;

                default:
                    return t;
            }
        }

        public string DebugSample(int samples = 10)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"[{Type}] Input({MinInput}-{MaxInput}) -> Output({MinOutput}-{MaxOutput})");

            for (int i = 0; i <= samples; i++)
            {
                float t = (float)i / samples;
                float input = Mathf.Lerp(MinInput, MaxInput, t);
                float output = Evaluate(input);
                sb.AppendLine($"  {input:F2} -> {output:F2}");
            }

            return sb.ToString();
        }
    }

    public static class CurvePresets
    {
        private static bool _initialized = false;
        private static readonly object _lock = new object();

        #region Attack Scoring Curves

        public static ResponseCurve DamageRatio { get; private set; }

        public static ResponseCurve OneHitKillBonus { get; private set; }

        public static ResponseCurve APEfficiency { get; private set; }

        public static ResponseCurve ExpectedDamageRatio { get; private set; }

        #endregion

        #region Heal Scoring Curves

        public static ResponseCurve HealUrgency { get; private set; }

        public static ResponseCurve SelfHealBonus { get; private set; }

        #endregion

        #region Target Scoring Curves

        public static ResponseCurve HPPriority { get; private set; }

        public static ResponseCurve ThreatByDistance { get; private set; }

        public static ResponseCurve DistancePenalty { get; private set; }

        public static ResponseCurve EnemyLethality { get; private set; }

        public static ResponseCurve EnemyProximity { get; private set; }

        #endregion

        #region Position Scoring Curves

        public static ResponseCurve SafetyByDistance { get; private set; }

        public static ResponseCurve CoverValue { get; private set; }

        public static ResponseCurve ThreatCountPenalty { get; private set; }

        #endregion

        #region Buff Scoring Curves

        public static ResponseCurve BuffAPCost { get; private set; }

        #endregion

        #region Confidence Curves (v3.2.20)

        public static ResponseCurve ConfidenceToAggression { get; private set; }

        public static ResponseCurve ConfidenceToDefenseNeed { get; private set; }

        #endregion

        public static void Initialize()
        {
            lock (_lock)
            {
                if (_initialized) return;

                // Attack Scoring
                DamageRatio = new ResponseCurve
                {
                    Type = CurveType.Logistic,
                    MinInput = 0f,
                    MaxInput = 1.5f,
                    MinOutput = 0f,
                    MaxOutput = 100f,
                    Steepness = 8f,
                    Midpoint = 0.5f
                };

                OneHitKillBonus = new ResponseCurve
                {
                    Type = CurveType.Exponential,
                    MinInput = 0.8f,
                    MaxInput = 1.2f,
                    MinOutput = 0f,
                    MaxOutput = 80f,
                    Steepness = 5f
                };

                APEfficiency = new ResponseCurve
                {
                    Type = CurveType.Polynomial,
                    MinInput = 0f,
                    MaxInput = 50f,
                    MinOutput = 0f,
                    MaxOutput = 30f,
                    Exponent = 0.5f
                };

                ExpectedDamageRatio = new ResponseCurve
                {
                    Type = CurveType.Logistic,
                    MinInput = 0f,
                    MaxInput = 1.5f,
                    MinOutput = -20f,
                    MaxOutput = 60f,
                    Steepness = 6f,
                    Midpoint = 0.3f
                };

                // Heal Scoring
                HealUrgency = new ResponseCurve
                {
                    Type = CurveType.InverseLogistic,
                    MinInput = 0f,
                    MaxInput = 100f,
                    MinOutput = -30f,
                    MaxOutput = 80f,
                    Steepness = 0.15f,
                    Midpoint = 0.4f
                };

                SelfHealBonus = new ResponseCurve
                {
                    Type = CurveType.InverseLogistic,
                    MinInput = 0f,
                    MaxInput = 100f,
                    MinOutput = 0f,
                    MaxOutput = 40f,
                    Steepness = 0.12f,
                    Midpoint = 0.35f
                };

                // Target Scoring
                HPPriority = new ResponseCurve
                {
                    Type = CurveType.InverseLogistic,
                    MinInput = 0f,
                    MaxInput = 100f,
                    MinOutput = 0f,
                    MaxOutput = 50f,
                    Steepness = 0.12f,
                    Midpoint = 0.35f
                };

                ThreatByDistance = new ResponseCurve
                {
                    Type = CurveType.InverseLogistic,
                    MinInput = 0f,
                    MaxInput = 20f,
                    MinOutput = 0f,
                    MaxOutput = 30f,
                    Steepness = 0.5f,
                    Midpoint = 0.4f
                };

                DistancePenalty = new ResponseCurve
                {
                    Type = CurveType.Linear,
                    MinInput = 0f,
                    MaxInput = 30f,
                    MinOutput = 0f,
                    MaxOutput = -60f
                };

                EnemyLethality = new ResponseCurve
                {
                    Type = CurveType.Quadratic,
                    MinInput = 0f,
                    MaxInput = 1f,
                    MinOutput = 0f,
                    MaxOutput = 1f,
                    Exponent = 1.5f
                };

                EnemyProximity = new ResponseCurve
                {
                    Type = CurveType.Quadratic,
                    MinInput = 0f,
                    MaxInput = 1f,
                    MinOutput = 0f,
                    MaxOutput = 1f,
                    Exponent = 2f
                };

                // Position Scoring
                SafetyByDistance = new ResponseCurve
                {
                    Type = CurveType.Quadratic,
                    MinInput = 0f,
                    MaxInput = 15f,
                    MinOutput = -15f,
                    MaxOutput = 30f
                };

                CoverValue = new ResponseCurve
                {
                    Type = CurveType.Linear,
                    MinInput = 0f,
                    MaxInput = 1f,
                    MinOutput = 0f,
                    MaxOutput = 40f
                };

                ThreatCountPenalty = new ResponseCurve
                {
                    Type = CurveType.Linear,
                    MinInput = 0f,
                    MaxInput = 5f,
                    MinOutput = 0f,
                    MaxOutput = 35f
                };

                // Buff Scoring
                BuffAPCost = new ResponseCurve
                {
                    Type = CurveType.InverseLogistic,
                    MinInput = 0f,
                    MaxInput = 5f,
                    MinOutput = -15f,
                    MaxOutput = 15f,
                    Steepness = 2f,
                    Midpoint = 0.4f
                };

                // Confidence Curves
                ConfidenceToAggression = new ResponseCurve
                {
                    Type = CurveType.Logistic,
                    MinInput = 0f,
                    MaxInput = 1f,
                    MinOutput = 0.3f,
                    MaxOutput = 1.5f,
                    Steepness = 6f,
                    Midpoint = 0.5f
                };

                ConfidenceToDefenseNeed = new ResponseCurve
                {
                    Type = CurveType.InverseLogistic,
                    MinInput = 0f,
                    MaxInput = 1f,
                    MinOutput = 0.3f,
                    MaxOutput = 1.5f,
                    Steepness = 6f,
                    Midpoint = 0.5f
                };

                _initialized = true;
                Log.Analysis.Info("[ResponseCurves] Presets initialized (v3.24.0 with ExpectedDamageRatio)");
            }
        }

        public static bool IsInitialized => _initialized;
    }
}
