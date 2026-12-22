using System;
using Kingmaker;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using CompanionAI_v3.Logging;

namespace CompanionAI_v3.GameInterface
{
    public static partial class CombatAPI
    {
        #region Veil & Psychic - v3.6.0 Enhanced

        public const int VEIL_WARNING_THRESHOLD = 10;
        public const int VEIL_DANGER_THRESHOLD = 15;
        public const int VEIL_MAXIMUM = 20;

        public enum PsychicSafetyLevel
        {
            Safe,
            Caution,
            Dangerous,
            Blocked
        }

        public static int GetVeilThickness()
        {
            try
            {
                return Game.Instance?.TurnController?.VeilThicknessCounter?.Value ?? 0;
            }
            catch (Exception ex)
            {
                Log.Engine.Warn($"[CombatAPI] GetVeilThickness failed: {ex.Message}");
                return VEIL_DANGER_THRESHOLD;
            }
        }

        public static bool IsPsychicAbility(AbilityData ability)
        {
            if (ability == null) return false;
            try
            {
                return ability.Blueprint?.AbilityParamsSource == WarhammerAbilityParamsSource.PsychicPower;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] IsPsychicAbility failed for {ability?.Name}");
                return false;
            }
        }

        public static bool IsMajorPsychicAbility(AbilityData ability)
        {
            if (ability == null) return false;
            try
            {
                var bp = ability.Blueprint;
                return bp != null && IsPsychicAbility(ability) && bp.GetVeilThicknessPointsToAdd() >= 3;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] IsMajorPsychicAbility failed for {ability?.Name}");
                return false;
            }
        }

        public static bool IsMinorPsychicAbility(AbilityData ability)
        {
            if (ability == null) return false;
            try
            {
                var bp = ability.Blueprint;
                if (bp == null || !IsPsychicAbility(ability)) return false;
                int veilAdd = bp.GetVeilThicknessPointsToAdd();
                return veilAdd > 0 && veilAdd < 3;
            }
            catch (Exception ex)
            {
                if (Main.IsDebugEnabled) Log.Engine.Error(ex, $"[CombatAPI] IsMinorPsychicAbility failed for {ability?.Name}");
                return false;
            }
        }

        public static int GetVeilIncrease(AbilityData ability)
        {
            if (ability == null || !IsPsychicAbility(ability)) return 0;
            try
            {
                return ability.Blueprint?.GetVeilThicknessPointsToAdd() ?? 0;
            }
            catch (Exception ex)
            {
                Log.Engine.Warn($"[CombatAPI] GetVeilIncrease failed for {ability?.Name}: {ex.Message}");
                return 3;
            }
        }

        public static bool IsVeilReducingAbility(AbilityData ability)
        {
            return GetVeilIncrease(ability) < 0;
        }

        /// <summary>
        ///
        /// </summary>
        public static PsychicSafetyLevel EvaluatePsychicSafety(AbilityData ability)
        {
            if (!IsPsychicAbility(ability))
                return PsychicSafetyLevel.Safe;

            int currentVeil = GetVeilThickness();
            int veilIncrease = GetVeilIncrease(ability);

            if (veilIncrease < 0)
                return PsychicSafetyLevel.Safe;

            int projectedVeil = currentVeil + veilIncrease;

            if (IsMajorPsychicAbility(ability))
            {
                if (currentVeil >= VEIL_DANGER_THRESHOLD)
                    return PsychicSafetyLevel.Blocked;

                if (projectedVeil >= VEIL_DANGER_THRESHOLD)
                    return PsychicSafetyLevel.Dangerous;

                if (currentVeil >= VEIL_WARNING_THRESHOLD)
                    return PsychicSafetyLevel.Caution;
            }
            else
            {
                if (projectedVeil >= VEIL_MAXIMUM)
                    return PsychicSafetyLevel.Dangerous;

                if (projectedVeil >= VEIL_DANGER_THRESHOLD)
                    return PsychicSafetyLevel.Caution;
            }

            return PsychicSafetyLevel.Safe;
        }

        public static bool IsPsychicSafeToUse(AbilityData ability)
        {
            if (!IsPsychicAbility(ability)) return true;

            var safety = EvaluatePsychicSafety(ability);
            int veil = GetVeilThickness();
            int veilAdd = GetVeilIncrease(ability);

            switch (safety)
            {
                case PsychicSafetyLevel.Blocked:
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[Veil] BLOCKED: {ability.Name} (Veil={veil}, +{veilAdd})");
                    return false;

                case PsychicSafetyLevel.Dangerous:
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[Veil] DANGEROUS but allowed: {ability.Name} (Veil={veil}→{veil + veilAdd})");
                    return true;

                case PsychicSafetyLevel.Caution:
                    if (Main.IsDebugEnabled) Log.Engine.Debug($"[Veil] Caution: {ability.Name} (Veil={veil})");
                    return true;

                default:
                    return true;
            }
        }

        public static string GetVeilStatusString()
        {
            int veil = GetVeilThickness();
            string status = veil >= VEIL_DANGER_THRESHOLD ? "DANGER" :
                           veil >= VEIL_WARNING_THRESHOLD ? "WARNING" : "SAFE";
            return $"Veil={veil}/{VEIL_MAXIMUM} ({status})";
        }

        #endregion
    }
}
