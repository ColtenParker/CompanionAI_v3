using System.Collections.Generic;
using static CompanionAI_v3.Data.AbilityDatabase;

namespace CompanionAI_v3.Characters
{
    /// <summary>
    /// Who a character is to the AI and how much risk it takes. Shared rules read these settings instead of fixed numbers,
    /// so each character can play its build its own way. The defaults are the values every character used before the
    /// layer existed; Roster overrides them per character.
    /// </summary>
    public sealed class CharacterProfile
    {
        public string Name { get; set; }

        /// <summary>Unit blueprint GUID (companions); null for the player character and the generic profile.</summary>
        public string BlueprintGuid { get; set; }

        /// <summary>Build file in the LevelUpGuide mod (builds/&lt;file&gt;), null when none is followed.</summary>
        public string BuildFile { get; set; }

        /// <summary>Approach moves: free hits (attacks of opportunity, ending in a held-back enemy's reach, being a boss's
        /// closest target) are ignored while their predicted damage together stays under this share of current HP.</summary>
        public float FreeHitHpShare { get; set; } = 0.25f;

        /// <summary>Taunt-on-damage buffs (Ardour): the drawn enemies' strongest attacks may add up to this share of current HP.</summary>
        public float DrawFireHpShare { get; set; } = 0.5f;

        /// <summary>Line and contour hits on allies (Thunderous Echo): each ally may lose at most this share of its current HP.</summary>
        public float AllyHitHpShare { get; set; } = 0.25f;

        /// <summary>Plays both weapon sets: reads the other set and switches when it serves the turn (a melee character
        /// whose enemy is out of reach takes its gun).</summary>
        public bool UsesWeaponSets { get; set; } = true;

        /// <summary>May end a turn as a dangerous melee boss's closest target. Null: only when its role is Tank.</summary>
        public bool? MayBeBossTarget { get; set; }

        /// <summary>AbilityDatabase entries for abilities only this character has (e.g. its insanity ability).</summary>
        public List<KeyValuePair<string, AbilityInfo>> AbilityEntries { get; } = new List<KeyValuePair<string, AbilityInfo>>();

        public static CharacterProfile Generic(string name) => new CharacterProfile { Name = name };

        public override string ToString() =>
            $"{Name} (build={BuildFile ?? "none"}, freeHits<{FreeHitHpShare:P0}, drawFire<{DrawFireHpShare:P0}, allyHit<{AllyHitHpShare:P0}, bossTarget={(MayBeBossTarget?.ToString() ?? "tank only")})";
    }
}
