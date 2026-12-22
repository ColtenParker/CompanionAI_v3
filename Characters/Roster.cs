using System.Collections.Generic;
using CompanionAI_v3.Data;
using static CompanionAI_v3.Data.AbilityDatabase;

namespace CompanionAI_v3.Characters
{
    /// <summary>
    /// The companions the AI knows by name: unit blueprint GUID and LevelUpGuide build file (builds/&lt;file&gt;.txt, its
    /// "blueprint:" line), plus what only that character has (its insanity ability). Settings left out keep the defaults
    /// in CharacterProfile. The player character is not listed: it is recognized by its class modules.
    /// </summary>
    internal static class Roster
    {
        private static readonly List<CharacterProfile> Companions = new List<CharacterProfile>
        {
            Companion("Abelard", "51604d37ac0e499da70e2c4a4f086066", "abelard"),
            // Furious Recital (her Adepta Sororitas innate): 0 AP, once per combat, momentum and Zeal ranks; PreAttackBuff
            // so the free-buff phase casts it as soon as an enemy is hittable (same rules as War Hymn,
            // MinistorumCrusaderModule).
            Companion("Argenta", "ec7f34b2ef6d4624af3e5024f4fc8e6e", "argenta",
                new KeyValuePair<string, AbilityInfo>("85e6ce25a6d64313b9ff39a8013d1b43", new AbilityInfo("85e6ce25a6d64313b9ff39a8013d1b43", "AdeptaSororitas_InnateAbility", AbilityTiming.PreAttackBuff))),
            // Nothing But a Navigator: drawback ability weighed only by NavigatorComboPlanner.
            Companion("Cassia", "df918c2d635446e8ba6cba0123d2cb6e", "cassia",
                new KeyValuePair<string, AbilityInfo>("84927ce321304848a1e3ce85cd69d803", new AbilityInfo("84927ce321304848a1e3ce85cd69d803", "Cassia_Insanity_Ability", AbilityTiming.DrawbackGated))),
            Companion("Eogunn", "2e5e746cc6d043ab8d395c67d07ac56b", "eogunn"),
            Companion("Heinrix", "70e4973d9cef400da93e0b5672dcd014", "heinrix"),
            // Insanity abilities: drawback abilities weighed only by DrawbackAbilityPlanner.
            Companion("Idira", "948abdeffc744794589d6b3f59a1cd0f", "idira",
                new KeyValuePair<string, AbilityInfo>("494d85f6ee314a5ba31077a3848ec7d0", new AbilityInfo("494d85f6ee314a5ba31077a3848ec7d0", "Idira_Insanity_Ability", AbilityTiming.DrawbackGated))),
            Companion("Jae", "768a816a8b734882af399f8258ffcada", "jae",
                new KeyValuePair<string, AbilityInfo>("eee557ad43424730967029f9b661ef1e", new AbilityInfo("eee557ad43424730967029f9b661ef1e", "Jae_Insanity_Ability", AbilityTiming.DrawbackGated))),
            Companion("Kibellah", "88d4190122cd4b6c9c91d7fef4066651", "kibellah"),
            Companion("Marazhai", "d2b74abcac1d497992e4cacd2fae1467", "marazhai"),
            Companion("Pasqal", "e1cfcddc1dc447278762a0725753c394", "pasqal"),
            Companion("Solomorne", "a699795d21f74159abb00f9a217fa97d", "solomorne"),
            Companion("Stella", "749a845097f94b0186c2a30db8ce620f", "stella"),
            // Unbridled Ferocity: Go for the Throat on a random creature within 9 cells, ally or enemy, 5 times.
            Companion("Ulfar", "daaf3d6bae644af8a9128ea09044bb99", "ulfar",
                new KeyValuePair<string, AbilityInfo>("61ec1e422e7d44c19bdddc90be8c7e94", new AbilityInfo("61ec1e422e7d44c19bdddc90be8c7e94", "Ulfar_Insanity_Ability", AbilityTiming.PreAttackBuff, flags: AbilityFlags.SelfTargetOnly, allyHitRadiusTiles: 9))),
            Companion("Yrliet", "20c5ce9f1e2bcf9448a7a0fd0850f5d2", "yrliet"),
        };

        private static readonly Dictionary<string, CharacterProfile> ByBlueprint = Index();

        public static IEnumerable<CharacterProfile> All => Companions;

        public static CharacterProfile ForBlueprint(string blueprintGuid) =>
            blueprintGuid != null && ByBlueprint.TryGetValue(blueprintGuid, out var profile) ? profile : null;

        private static CharacterProfile Companion(string name, string blueprint, string buildFile,
            params KeyValuePair<string, AbilityInfo>[] abilities)
        {
            var profile = new CharacterProfile { Name = name, BlueprintGuid = blueprint, BuildFile = buildFile };
            profile.AbilityEntries.AddRange(abilities);
            return profile;
        }

        private static Dictionary<string, CharacterProfile> Index()
        {
            var index = new Dictionary<string, CharacterProfile>();
            foreach (var profile in Companions) index[profile.BlueprintGuid] = profile;
            return index;
        }
    }
}
