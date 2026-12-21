"""Pull combat facts for every enemy unit out of the game's blueprints.

Usage: python enemy_facts.py <blueprints.pkl> <enGB.json> <out.json> [--sheet <regex on path>]

blueprints.pkl maps blueprint path -> raw .jbp bytes (made by RogueTrader-LevelUpGuide/tools/extract_blueprints.py).
enGB.json is the game's WH40KRT_Data/StreamingAssets/Localization/enGB.json.

The JSON has one entry per enemy unit blueprint (AssetId -> facts). --sheet also prints a readable fact
sheet for every unit whose path matches the regex.

Armor rule, from the game code (RuleCalculateDamage, DamageData, DamageExtension):
  damage = (base - deflection) * (100 - clamp(absorption - penetration, 0, 90)) / 100
  for Physical (Impact, Rending, Piercing, Power, Ram) and Force (Fire, Shock, Toxic, Energy) damage.
  Permeating damage (Warp, Neural, Surge, Direct) ignores armor entirely.
The blueprint armor here is only the static part: the live value in game can be higher (difficulty settings,
buffs applied during the fight), so the mod reads the live armor and uses this file for what can't be read live.
"""
import json
import pickle
import re
import sys

PHYSICAL = {"Impact", "Rending", "Piercing", "Power"}  # plus Ram, which no immunity mask can name
FORCE = {"Fire", "Shock", "Toxic", "Energy"}
PERMEATING = {"Warp", "Neural", "Surge", "Direct"}
ENEMY_TIERS = {"Swarm", "Common", "Hard", "Elite", "MiniBoss", "Boss", "ChapterBoss"}
BOSS_TIERS = {"MiniBoss", "Boss", "ChapterBoss"}
STATS = [("WS", "WeaponSkill"), ("BS", "BallisticSkill"), ("S", "Strength"), ("T", "Toughness"), ("Ag", "Agility"),
         ("Int", "Intelligence"), ("Per", "Perception"), ("WP", "Willpower"), ("Fel", "Fellowship")]
# Path parts that mark a unit nobody fights against: cutscene stand-ins, tests, the party's own side.
SKIP_PATH = re.compile(r"_CutSc|Cutscene|Cutcsene|_Test\b|_Test_|/Test|Peaceful|_Inactive|Trailer|Companions/|"
                       r"Pregens/|Familiars/|Pets/|/Allies/|_Player\b|NonCombat|ForFinalTalk|Projection", re.I)
# Component fields that are bookkeeping, not mechanics.
NOISE_KEYS = {"$type", "name", "m_Flags", "PrototypeLink", "m_Overrides", "Comment", "ValueRank", "ValueShared",
              "PropertyName", "m_CustomProperty", "TargetEvaluator", "FailSilentlyIfNoTarget", "Settings",
              "m_DisableGameLog", "m_FXSettings", "ModifierDescriptor"}


def typ(x):
    return x.get("$type", "").split(", ")[-1] if isinstance(x, dict) else ""


def ref(r):
    return r[4:] if isinstance(r, str) and r.startswith("!bp_") else None


def clean(text):
    """Strip the game's {g|Encyclopedia:...} link markup and tags from description text."""
    text = re.sub(r"\{g\|[^}]*\}(.*?)\{/g\}", r"\1", text or "")
    text = re.sub(r"<[^>]+>|\{[^}]*\}", "", text)
    return re.sub(r"\s+", " ", text).strip()


class Blueprints:
    def __init__(self, pkl, loc):
        strings = json.load(open(loc, encoding="utf-8-sig"))["strings"]
        self.text = {k: v["Text"] for k, v in strings.items()}
        self.bp, self.path = {}, {}
        for path, raw in pickle.load(open(pkl, "rb")).items():
            try:
                j = json.loads(raw.decode("utf-8-sig"))
            except ValueError:
                continue
            self.bp[j["AssetId"]], self.path[j["AssetId"]] = j["Data"], path

    def loc(self, s):
        if not isinstance(s, dict):
            return ""
        key = s.get("m_Key") or s.get("stringkey") or (s.get("Shared") or {}).get("stringkey") or ""
        return self.text.get(key, "")

    def name(self, guid):
        b = self.bp.get(guid) or {}
        n = self.loc(b.get("m_DisplayName")) or self.loc(b.get("LocalizedName"))
        return n or "#" + self.path.get(guid, "?" + str(guid)).split("/")[-1][:-4]

    def unit(self, guid):
        """The unit blueprint. Exported blueprints are already flattened over their prototype (every inherited
        field is present, and a component named in m_Overrides but missing was deleted), so no merge is needed."""
        return self.bp[guid]


def walk(x):
    if isinstance(x, dict):
        yield x
        for v in x.values():
            yield from walk(v)
    elif isinstance(x, list):
        for v in x:
            yield from walk(v)


def damage_types(x):
    """Damage types named anywhere inside a blueprint fragment."""
    out = set()
    for d in walk(x):
        dt = d.get("m_DamageType") or d.get("DamageType")
        if isinstance(dt, dict) and isinstance(dt.get("Type"), str) and dt["Type"] != "None":
            out.add(dt["Type"])
    return out


def scalars(comp, bp):
    """Non-default settings of a component, flattened to short 'key=value' strings."""
    out = []

    def rec(x, prefix, depth):
        if depth > 3 or len(out) > 14:
            return
        for k, v in x.items():
            if k in NOISE_KEYS or k.startswith("m_ActionsOn"):
                continue
            key = prefix + k
            if isinstance(v, bool):
                if v:
                    out.append(key)
            elif isinstance(v, (int, float)):
                if v:
                    out.append(f"{key}={v}")
            elif isinstance(v, str):
                r = ref(v)
                if r:
                    out.append(f"{key}->{bp.name(r)}")
                elif v and v not in ("None", "Default", "Simple", "Sum", "AsIs", "ValAdd", "CurrentEntity", "Value1"):
                    out.append(f"{key}={v}")
            elif isinstance(v, dict) and "Actions" not in v and "Getters" not in v:
                if v.get("Enabled") is False:
                    continue
                if set(v) >= {"ValueType", "Value"}:  # a ContextValue: keep just the number or what it reads
                    if v["ValueType"] == "Simple":
                        if v["Value"]:
                            out.append(f"{key}={v['Value']}")
                    else:
                        out.append(f"{key}={v['ValueType']}:{v.get('Property') or v.get('PropertyName')}")
                else:
                    rec(v, key + ".", depth + 1)

    rec(comp, "", 0)
    actions = sorted({typ(d) for d in walk(comp) if typ(d).startswith(("Context", "Warhammer")) and d is not comp})
    if actions:
        out.append("does: " + ", ".join(actions[:10]))
    return out


class Extractor:
    # Components whose effect is the enemy's defences or a fight mechanic worth reading.
    DEFENCE = {"WarhammerArmorBonus", "WarhammerArmorBonusConditional", "AddDamageTypeImmunity",
               "WarhammerDamageModifierTarget", "WarhammerModifyIncomingAttackDamage", "WarhammerReflectDamage",
               "WarhammerCriticalDamageModifierTarget", "WarhammerDodgeChanceModifierDefender",
               "WarhammerParryChanceModifierDefender", "SpecificBuffImmunity", "BuffDescriptorImmunity",
               "AddMechanicsFeature", "UnitPartDeathPrevention", "WarhammerDamageOnAoeMissModifierTarget",
               "AddIncomingDamageTrigger", "WarhammerDamageTriggerTarget", "AddEffectContextFastHealing",
               "GainBuffStacksForLostWounds", "AddStatBonus"}
    TRIGGER = {"HealthLevelTrigger", "DeathActions", "AddInitiatorAttackWithWeaponTrigger", "AddFactsOnHealthLevel",
               "WarhammerKillTargetTrigger", "AddBuffActions", "CombatStateTrigger", "TurnBasedEventTrigger"}

    def __init__(self, bp):
        self.bp = bp

    @staticmethod
    def added_by(components):
        """Facts a component list grants outright: AddFacts, and buffs applied the moment the fact is added."""
        out = []
        for c in components:
            if typ(c) == "AddFacts":
                out += [ref(f) for f in c.get("m_Facts") or []]
            elif typ(c) == "AddFactContextActions":
                out += [ref(d.get("m_Buff")) for d in walk(c.get("Activated") or {})
                        if typ(d) == "ContextActionApplyBuff"]
        return [r for r in out if r]

    def army_features(self, unit):
        """Features the game adds from the unit's army (BaseUnitEntity.OnInitialize), minus DoNotAddFeatureFromArmy."""
        army = self.bp.bp.get(ref(unit.get("m_Army"))) or {}
        skip = set()
        for c in unit.get("Components", []):
            if typ(c) == "DoNotAddFeatureFromArmy":
                skip |= {ref(f) for f in c.get("m_Features") or c.get("Features") or []}
        return [r for r in map(ref, army.get("m_Features") or []) if r and r not in skip]

    def item_facts(self, unit):
        """Facts the unit's starting equipment grants its wielder (AddFactToEquipmentWielder)."""
        out = []
        for item in self.equipment(unit):
            for c in (self.bp.bp.get(item) or {}).get("Components", []):
                if typ(c) == "AddFactToEquipmentWielder" and ref(c.get("m_Fact")):
                    out.append(ref(c["m_Fact"]))
        return out

    @staticmethod
    def equipment(unit):
        body = unit.get("Body") or {}
        hands = body.get("ItemEquipmentHandSettings") or {}
        refs = [hands.get(k) for k in ("m_PrimaryHand", "m_SecondaryHand", "m_PrimaryHandAlternative1",
                                       "m_SecondaryHandAlternative1")]
        refs += (body.get("m_AdditionalLimbs") or []) + [body.get("m_Armor")]
        return [r for r in map(ref, refs) if r]

    def facts_of(self, unit):
        """All facts the unit starts with, following features that add more facts (depth-limited)."""
        seen, order = set(), []
        todo = [ref(f) for f in unit.get("m_AddFacts") or []] + self.added_by(unit.get("Components", []))
        todo += self.army_features(unit) + self.item_facts(unit)
        depth = {g: 0 for g in todo if g}
        while todo:
            g = todo.pop(0)
            if not g or g in seen or g not in self.bp.bp:
                continue
            seen.add(g)
            order.append(g)
            if depth.get(g, 0) >= 3:
                continue
            for r in self.added_by(self.bp.bp[g].get("Components", [])):
                if r not in depth:
                    depth[r] = depth[g] + 1
                    todo.append(r)
        return order

    def weapons(self, unit):
        armor = ref((unit.get("Body") or {}).get("m_Armor"))
        out = []
        for r in self.equipment(unit):
            w = self.bp.bp.get(r)
            if not w or r == armor:
                continue
            dt = (w.get("m_DamageType") or {}).get("Type")
            out.append({"name": self.bp.name(r), "category": w.get("Category"), "damage_type": dt,
                        "damage": [w.get("WarhammerDamage"), w.get("WarhammerMaxDamage")],
                        "penetration": w.get("WarhammerPenetration")})
        return out, (self.bp.bp.get(armor) if armor else None), armor

    def armor_values(self, item):
        """Absorption and deflection of an armor item: its own override, else its armor type's value."""
        if not item:
            return 0, 0
        kind = self.bp.bp.get(ref(item.get("m_Type"))) or {}
        out = []
        for stat in ("DamageAbsorption", "DamageDeflection"):
            own = item.get(f"m_Override{stat}")
            out.append((item if own else kind).get(f"m_{stat}", 0) or 0)
        return tuple(out)

    def facts(self, guid):
        bp = self.bp
        u = bp.unit(guid)
        army = self.bp.bp.get(ref(u.get("m_Army")))
        stats = {}
        for short, long in STATS:
            v = ((army or {}).get(f"Warhammer{long}") or {}).get("Value") if army else u.get(f"OldWarhammer{long}")
            if isinstance(v, int):
                stats[short] = v
        weapons, armor_item, armor_ref = self.weapons(u)
        absorption, deflection = self.armor_values(armor_item)
        armor_sources = [f"{bp.name(armor_ref)}: absorption {absorption}, deflection {deflection}"] if armor_item else []
        immune_types, immune_buffs, mechanics, from_stats = set(), [], [], []
        defences, triggers, abilities, passives = [], [], [], []

        def read_components(comps, source):
            nonlocal absorption, deflection
            for c in comps:
                t = typ(c)
                if t == "WarhammerArmorBonus":
                    a = c.get("BonusAbsorptionValue") or {}
                    d = c.get("BonusDeflectionValue") or {}
                    conditional = bool(((c.get("Restrictions") or {}).get("Property") or {}).get("Getters"))
                    for part, which in ((a, "absorption"), (d, "deflection")):
                        if not part.get("Enabled") or conditional:
                            continue
                        if part.get("ValueType") != "Simple":
                            from_stats.append(f"{which} from {source}")
                        elif which == "absorption":
                            absorption += part.get("Value", 0)
                        else:
                            deflection += part.get("Value", 0)
                    armor_sources.append(f"{source}: " + "; ".join(scalars(c, bp)))
                elif t == "AddDamageTypeImmunity":
                    immune_types.update(s.strip() for s in str(c.get("Types", "")).split(",") if s.strip())
                elif t == "SpecificBuffImmunity" and ref(c.get("m_Buff")):
                    immune_buffs.append(bp.name(ref(c["m_Buff"])))
                elif t == "AddMechanicsFeature" and c.get("m_Feature"):
                    mechanics.append(c["m_Feature"])
                if t in self.DEFENCE and t not in ("AddDamageTypeImmunity", "SpecificBuffImmunity",
                                                   "AddMechanicsFeature", "WarhammerArmorBonus"):
                    defences.append({"source": source, "component": t, "settings": scalars(c, bp)})
                elif t in self.TRIGGER:
                    triggers.append({"source": source, "component": t, "settings": scalars(c, bp)})

        read_components(u.get("Components", []), "unit")
        for f in self.facts_of(u):
            b = bp.bp[f]
            kind = typ(b).replace("Blueprint", "")
            entry = {"name": bp.name(f), "kind": kind, "text": clean(bp.loc(b.get("m_Description")))}
            dts = damage_types(b)
            if dts:
                entry["damage_types"] = sorted(dts)
            (abilities if kind.startswith("Ability") else passives).append(entry)
            read_components(b.get("Components", []), entry["name"])

        all_dt = {w["damage_type"] for w in weapons if w["damage_type"]} | \
                 {d for a in abilities for d in a.get("damage_types", [])}
        return {
            "guid": guid, "path": bp.path[guid], "name": bp.name(guid),
            "tier": u.get("DifficultyType"), "hp": u.get("MaxHP"), "size": u.get("Size"),
            "family": "/".join(bp.path[guid].split("/")[1:3]),
            "stats": stats,
            "stats_note": "army base values; the game scales them by the area's challenge rating" if army else
                          "from the unit blueprint",
            "armor": {"absorption": absorption, "deflection": deflection, "sources": armor_sources,
                      "plus_from_stats": from_stats},
            "immune_damage_types": sorted(immune_types), "immune_buffs": immune_buffs, "mechanics": mechanics,
            "defences": defences, "triggers": triggers,
            "weapons": weapons, "abilities": abilities, "passives": passives,
            "deals_damage_types": sorted(all_dt),
            "advice": advice(absorption, deflection, immune_types, from_stats),
        }


def advice(absorption, deflection, immune, from_stats):
    """Plain-language armor advice and a relative damage factor per damage type for a 0-penetration hit."""
    cut = min(max(absorption, 0), 90)
    lines = []
    if absorption or deflection:
        flat = f"lose {deflection} flat, then " if deflection else "lose "
        pen = (f" Penetration only helps above {absorption - 90}." if absorption > 90 else
               " Penetration lowers that.")
        lines.append(f"Physical and force hits {flat}{cut}% (the game caps this at 90%).{pen} "
                     f"Warp, neural, surge and direct damage ignore armor.")
    if from_stats:
        lines.append("More armor comes from its stats (" + "; ".join(from_stats) + "), so the real cut is higher.")
    if not (absorption or deflection or from_stats):
        lines.append("No armor in its blueprint.")
    if immune:
        lines.append("Immune to: " + ", ".join(sorted(immune)) + ".")
    factor = {}
    for t in sorted(PHYSICAL | FORCE | PERMEATING):
        factor[t] = 0.0 if t in immune else 1.0 if t in PERMEATING else round(1 - cut / 100, 2)
    return {"text": lines, "type_factor": factor, "factor_is_upper_bound": bool(from_stats)}


def sheet(f):
    out = [f"## {f['name']}  [{f['tier']}, {f['hp']} HP, {f['size']}]  {f['path']}",
           "Stats: " + " ".join(f"{k} {v}" for k, v in f["stats"].items()) + f"  ({f['stats_note']})",
           f"Armor: absorption {f['armor']['absorption']}, deflection {f['armor']['deflection']}"]
    out += [f"  from {s}" for s in f["armor"]["sources"]]
    out += [f"  plus {s} (stat-based)" for s in f["armor"]["plus_from_stats"]]
    if f["immune_damage_types"]:
        out.append("Immune to damage: " + ", ".join(f["immune_damage_types"]))
    if f["immune_buffs"]:
        out.append("Immune to effects: " + ", ".join(f["immune_buffs"]))
    if f["mechanics"]:
        out.append("Mechanics: " + ", ".join(f["mechanics"]))
    out.append("Weapons:")
    out += [f"  {w['name']} ({w['category']}, {w['damage_type']}, {w['damage'][0]}-{w['damage'][1]} dmg, "
            f"pen {w['penetration']})" for w in f["weapons"]]
    out.append("Abilities:")
    out += [f"  {a['name']}" + (f" [{', '.join(a['damage_types'])}]" if a.get("damage_types") else "")
            + (f": {a['text']}" if a["text"] else "") for a in f["abilities"]]
    out.append("Passives:")
    out += [f"  {p['name']}: {p['text']}" if p["text"] else f"  {p['name']}" for p in f["passives"]]
    if f["defences"]:
        out.append("Defensive effects:")
        out += [f"  {d['component']} ({d['source']}): {'; '.join(d['settings'])}" for d in f["defences"]]
    if f["triggers"]:
        out.append("Triggers:")
        out += [f"  {t['component']} ({t['source']}): {'; '.join(t['settings'])}" for t in f["triggers"]]
    out.append("Advice: " + " ".join(f["advice"]["text"]) + " Factors: " + ", ".join(f"{t} {v}" for t, v in f["advice"]["type_factor"].items()))
    return "\n".join(out)


def main(argv):
    if len(argv) < 4:
        sys.exit(__doc__)
    sys.stdout.reconfigure(encoding="utf-8")  # game text has characters the Windows console code page lacks
    bp = Blueprints(argv[1], argv[2])
    ex = Extractor(bp)
    pattern = re.compile(argv[argv.index("--sheet") + 1], re.I) if "--sheet" in argv else None
    result, failed = {}, []
    for guid, b in bp.bp.items():
        path = bp.path[guid]
        if not typ(b) == "BlueprintUnit" or not path.startswith("Units/") or SKIP_PATH.search(path):
            continue
        tier = bp.unit(guid).get("DifficultyType")
        if tier not in ENEMY_TIERS:
            continue
        try:
            result[guid] = ex.facts(guid)
        except Exception as e:  # one malformed blueprint must not stop the run; report it
            failed.append(f"{path}: {e!r}")
    with open(argv[3], "w", encoding="utf-8") as fh:
        json.dump(result, fh, ensure_ascii=False, indent=1, sort_keys=True)
    bosses = sum(1 for f in result.values() if f["tier"] in BOSS_TIERS)
    print(f"{len(result)} enemy units ({bosses} boss tier) -> {argv[3]}; {len(failed)} failed")
    for line in failed[:20]:
        print("  FAILED", line)
    if pattern:
        for f in sorted(result.values(), key=lambda f: f["path"]):
            if pattern.search(f["path"]):
                print()
                print(sheet(f))


if __name__ == "__main__":
    main(sys.argv)
