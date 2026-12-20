using System.Globalization;
using PoE2PriceTool.Net;

namespace PoE2PriceTool.GameFiles;

/// <summary>
/// The skills set's format 2 (12-06): what a gem's tooltip says at each level, where a skill comes from, the weapons it needs, the gem cutting
/// window's groups and the uncut gem a gem is cut from - each read from the game's own tables, every line in the game's own words. Dillon 12-06 16:48:
/// "These skills, we need to say where their source is from. So if they are, like, one, we need to show like the detail of the skills, like their
/// damage and like what their tooltip says. ... under skill gems, for example, it shows something like the weapon type, and then if it's from a like
/// weapon, then it just needs to say its source. ... And then support gems, we need to care about what level of support gem can make them, and that's
/// how they should be grouped." And 12-06 10:04: "pretty much everything else I'd love to pull from the game ... If we can't pull it from the game,
/// that's okay."
/// The tables (read 12-06 with the command line's game-table):
///   GrantedEffects (a skill's cast time, cost types, stat sets) -> GrantedEffectStatSets (ImplicitStats = 1, ConstantStats with their values,
///   IgnoredStats, Label) and GrantedEffectStatSetsPerLevel (FloatStats with BaseResolvedValues - the damage -, AdditionalStats with their values,
///   AdditionalFlags = 1, SpellCritChance / AttackCritChance, BaseMultiplier) and GrantedEffectsPerLevel (CostAmounts, Reservation, Cooldown,
///   StoredUses, AttackSpeedMultiplier, AttackTime, CostMultiplier).
///   The description file: ActiveSkills.StatDescription by StatDescriptionType - 0 skill_stat_descriptions.csd (688 skills), 1 a file of the
///   skill's own (380), 2 a folder with a file per stat set, statset_0.csd, statset_1.csd ... (80); a support's lines are worded by
///   gem_stat_descriptions.csd (its "Supported Skills ..." lines: support_gem_elemental_damage_+%_final, cannot_inflict_elemental_ailments).
///   The property labels: ClientStrings' ItemDisplaySkillGem* rows ("Cost", "Cast Time", "[Critical|Critical Hit] Chance", "{0}s", "{0}% of base").
/// </summary>
public static partial class GameDataBuilder
{
    const string SkillFile = "data/statdescriptions/skill_stat_descriptions.csd";
    const string GemFile = "data/statdescriptions/gem_stat_descriptions.csd";

    /// <summary>The tables the skills' format 2 fields read, indexed once per build, and the render check's tallies.</summary>
    sealed class SkillTexts
    {
        readonly Context _c;
        readonly DatTable _granted, _active, _gems, _bit;
        readonly DatTable? _perLevel, _sets, _setLevels, _labels, _costTypes;
        readonly Dictionary<(int Effect, int Level), int> _effectLevel = [];
        readonly Dictionary<(int Set, int Level), int> _setLevel = [];
        readonly Dictionary<string, string> _strings = new(StringComparer.Ordinal);
        readonly int _attackType = -1, _spellType = -1, _ammoType = -1;
        readonly string[] _wieldClass = [];
        readonly Dictionary<int, List<int>> _inherent = [], _modGranted = [];
        readonly Dictionary<int, int> _baseSkillCount = [];
        readonly Dictionary<int, List<(string Node, string Ascendancy)>> _passive = [];
        readonly Dictionary<int, SortedSet<string>> _melee = [];
        readonly Dictionary<int, List<string>> _shapeshift = [];
        readonly Dictionary<int, string> _uncutSupport = [];
        readonly string[] _craftingNames = [];
        readonly DatTable? _weaponReq, _clientStrings;

        // The render check's tallies.
        public int GemLevels, LevelsWithLines, Lines, RawLines, MarkedLines, Silent;
        public Dictionary<string, int> Nowhere { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, int> GameHides { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, int> Notes { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, int> Unknown { get; } = new(StringComparer.Ordinal);
        public SortedSet<string> FilesMissing { get; } = new(StringComparer.Ordinal);
        public List<string> TablesMissing { get; } = [];
        public int FailedGems { get; private set; }
        readonly List<string> _failedNames = [];
        readonly Dictionary<string, int> _failures = new(StringComparer.Ordinal);
        readonly Dictionary<string, string> _fileFailures = new(StringComparer.Ordinal);

        /// <summary>A read that fails because the game's files are not what the schema says (a renamed column, a row past a table's end, a table
        /// whose rows no longer fit - TableChangedException): caught per gem and per description file, so format 2's fields never cost the skills
        /// file. A file that cannot be read this time (GameFileNotReadException, a locked bundle) is not one of these: it leaves the skills set NOT
        /// BUILT, as every set, and the next load tries again.</summary>
        public static bool IsReadFailure(Exception ex) => ex is KeyNotFoundException or InvalidDataException or NotSupportedException or TableChangedException
            or ArgumentOutOfRangeException or IndexOutOfRangeException or FormatException;

        /// <summary>A gem whose format-2 fields failed: it keeps its format-1 fields; counted for the check line.</summary>
        public void Failed(string gem, Exception ex)
        {
            FailedGems++;
            if (_failedNames.Count < 5) _failedNames.Add(gem);
            var why = $"{ex.GetType().Name}: {ex.Message}";
            _failures[why] = _failures.GetValueOrDefault(why) + 1;
        }

        public SkillTexts(Context c, DatTable gems, DatTable bit, DatTable granted, DatTable active)
        {
            _c = c;
            _gems = gems;
            _bit = bit;
            _granted = granted;
            _active = active;
            DatTable? Opt(string name)
            {
                var t = c.T.Opt(name);
                if (t is null) TablesMissing.Add(name);
                return t;
            }
            _perLevel = Opt("GrantedEffectsPerLevel");
            _sets = Opt("GrantedEffectStatSets");
            _setLevels = Opt("GrantedEffectStatSetsPerLevel");
            _labels = Opt("GrantedEffectLabels");
            _costTypes = Opt("CostTypes");
            _clientStrings = Opt("ClientStrings");
            _weaponReq = Opt("ActiveSkillWeaponRequirement");
            if (_perLevel != null)
                for (var r = 0; r < _perLevel.Rows; r++)
                    if (_perLevel.Ref(r, "GrantedEffect") is { } ge) _effectLevel.TryAdd((ge, _perLevel.I32(r, "Level")), r);
            if (_setLevels != null)
                for (var r = 0; r < _setLevels.Rows; r++)
                    if (_setLevels.Ref(r, "StatSet") is { } s) _setLevel.TryAdd((s, _setLevels.I32(r, "GemLevel")), r);
            if (_clientStrings != null)
                for (var r = 0; r < _clientStrings.Rows; r++)
                {
                    var id = _clientStrings.Str(r, "Id");
                    if (id.StartsWith("ItemDisplaySkillGem", StringComparison.Ordinal) || id.StartsWith("ItemDisplayGem", StringComparison.Ordinal) || id == "PercentageOfBase")
                        _strings.TryAdd(id, _clientStrings.Str(r, "Text"));
                }
            if (Opt("ActiveSkillType") is { } types)
                for (var r = 0; r < types.Rows; r++)
                {
                    var id = types.Str(r, "Id");
                    if (id == "Attack") _attackType = r;
                    else if (id == "Spell") _spellType = r;
                    else if (id == "CrossbowAmmoSkill") _ammoType = r;
                }
            if (Opt("WieldableClasses") is { } wield)
            {
                _wieldClass = new string[wield.Rows];
                for (var r = 0; r < wield.Rows; r++) _wieldClass[r] = wield.Ref(r, "ItemClass") is { } k && k < c.ClassIds.Length ? c.ClassIds[k] : "";
            }
            if (Opt("SkillCraftingData") is { } crafting) _craftingNames = Strings(crafting, "Name");

            // Sources.
            void Add<T>(Dictionary<int, List<T>> map, int gem, T v) => (map.TryGetValue(gem, out var l) ? l : map[gem] = []).Add(v);
            if (Opt("ItemInherentSkills") is { } inherent)
                for (var r = 0; r < inherent.Rows; r++)
                    if (inherent.Ref(r, "BaseItemType") is { } b && b < bit.Rows)
                    {
                        var listed = inherent.Refs(r, "SkillsGranted");
                        _baseSkillCount[b] = _baseSkillCount.GetValueOrDefault(b) + listed.Length;
                        foreach (var g in listed) Add(_inherent, g, b);
                    }
            if (Opt("PassiveSkills") is { } passives)
            {
                var asc = c.T.Opt("Ascendancy");
                for (var r = 0; r < passives.Rows; r++)
                    if (passives.Ref(r, "GrantedSkill") is { } g)
                        Add(_passive, g, (passives.Str(r, "Name"),
                            asc != null && passives.Ref(r, "Ascendancy") is { } a && a < asc.Rows ? asc.Str(a, "Name") : ""));
            }
            if (Opt("ModGrantedSkills") is { } modGranted)
                for (var r = 0; r < modGranted.Rows; r++)
                    if (modGranted.Ref(r, "Skill") is { } g && modGranted.Ref(r, "Mod") is { } m) Add(_modGranted, g, m);
            if (Opt("CharacterMeleeSkills") is { } melee)
                for (var r = 0; r < melee.Rows; r++)
                {
                    var hands = new[] { melee.Ref(r, "MainHand"), melee.Ref(r, "OffHand") }.Where(h => h is { } x && x < _wieldClass.Length)
                        .Select(h => _wieldClass[h!.Value]).Where(x => x.Length > 0).ToList();
                    // An empty hand beside a weapon is not the attack's weapon (Sword Slash: an unarmed main hand, a sword in the off hand).
                    var named = hands.Where(x => x != "Unarmed").ToList();
                    foreach (var g in melee.Refs(r, "SkillGems"))
                        (_melee.TryGetValue(g, out var set) ? set : _melee[g] = new(StringComparer.Ordinal)).UnionWith(named.Count > 0 ? named : hands);
                }
            if (Opt("CharacterShapeShiftBasicSkills") is { } shift)
            {
                var forms = c.T.Opt("ShapeShiftForms");
                for (var r = 0; r < shift.Rows; r++)
                    if (shift.Ref(r, "Skill") is { } g && forms != null && shift.Ref(r, "ShapeShiftForm") is { } f && f < forms.Rows)
                        Add(_shapeshift, g, forms.Str(f, "Name") is { Length: > 0 } fn ? fn : forms.Str(f, "Id"));
            }
            if (Opt("UncutGemTiers") is { } uncut)
                for (var r = 0; r < uncut.Rows; r++)
                    if (uncut.Ref(r, "ItemClass") is { } k && k < c.ClassIds.Length && c.ClassIds[k] == "UncutSupportGemStackable" &&
                        uncut.Ref(r, "BaseItemTypes") is { } b && b < bit.Rows)
                        _uncutSupport.TryAdd(uncut.I32(r, "Tier"), bit.Str(b, "Name"));
        }

        string S(string id, string fallback) => _strings.TryGetValue(id, out var t) && t.Length > 0 ? ItemMod.StripMarkup(t) : fallback;

        static string Num(double v, int decimals) => v.ToString(decimals == 0 ? "0" : "0." + new string('0', decimals), CultureInfo.InvariantCulture);

        static string Trim(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        // ---- the gem's fields --------------------------------------------------------------------------------------------------------------------

        /// <summary>The gem cutting window's groups of a SkillGems row.</summary>
        public List<string> CraftingTypes(int g) =>
            _gems.Refs(g, "CraftingTypes").Where(x => x < _craftingNames.Length).Select(x => _craftingNames[x]).Where(x => x.Length > 0).Distinct().ToList();

        /// <summary>The weapon classes (ItemClasses.Id) a skill needs and the game's words for it: an active skill's ActiveSkills.WeaponRequirements,
        /// a support's GrantedEffects.SupportWeaponRestrictions.</summary>
        public (List<string> Classes, string Text) Weapons(int? ge, int? activeRow)
        {
            if (activeRow is { } a && a < _active.Rows)
            {
                if (_weaponReq is null || _active.Ref(a, "WeaponRequirements") is not { } w || w >= _weaponReq.Rows) return ([], "");
                var classes = _weaponReq.Refs(w, "WieldableClasses").Where(x => x < _wieldClass.Length).Select(x => _wieldClass[x]).Where(x => x.Length > 0).Distinct().ToList();
                var text = _clientStrings != null && _weaponReq.Ref(w, "String") is { } s && s < _clientStrings.Rows ? ItemMod.StripMarkup(_clientStrings.Str(s, "Text")) : "";
                return (classes, text);
            }
            if (ge is { } e && e < _granted.Rows)
                return (_granted.Refs(e, "SupportWeaponRestrictions").Where(x => x < _wieldClass.Length).Select(x => _wieldClass[x]).Where(x => x.Length > 0).Distinct().ToList(), "");
            return ([], "");
        }

        /// <summary>
        /// Where a SkillGems row's skill comes from, as the files say. CLAUDE-CHOICE(skill-source-gem): "gem" is a gem cut from an uncut gem
        /// (SkillGems.CraftingLevel above 0) or a lineage support (SupportGems.IsLineage); a gem row that is neither is not called a gem source, though it
        /// has a gem item in BaseItemTypes (the wands' Chaos Bolt has one too) | IMPLIES: a skill only granted by a weapon, a passive or a unique lists
        /// only that source; a gem the files give no way to get shows SourceNote.
        /// </summary>
        public (List<SkillSource> Sources, string Note) Sources(int g, int uncutLevel, string uncutGem, bool lineage)
        {
            var list = new List<SkillSource>();
            if (uncutLevel > 0) list.Add(new SkillSource("gem", uncutGem.Length > 0 ? [uncutGem] : [], $"cut from an uncut gem of level {uncutLevel}"));
            else if (lineage) list.Add(new SkillSource("gem", [], "lineage support (where it drops is not in the game's files)"));
            if (_inherent.TryGetValue(g, out var bases))
            {
                var named = bases.Distinct().Where(b => _bit.Str(b, "Name").Length > 0).ToList();
                // CLAUDE-CHOICE(base-lists-skills): a base that lists more than one skill in ItemInherentSkills is named with its count in Detail
                // ("Lament Amulet lists 37 skills") - whether such an item grants all of them or one is not in the files | IMPLIES: the Skills page can
                // say "Lament Amulet (one of 37 skills it lists)" without claiming which; a base listing one skill gets no count.
                var counts = named.Where(b => _baseSkillCount.GetValueOrDefault(b) > 1).Select(b => $"{_bit.Str(b, "Name")} lists {_baseSkillCount[b]} skills").Distinct();
                var classes = named.Select(b => _bit.Ref(b, "ItemClass") is { } k && k < _c.ClassIds.Length ? _c.ClassIds[k] : "").Where(x => x.Length > 0).Distinct();
                list.Add(new SkillSource("base", named.Select(b => _bit.Str(b, "Name")).Distinct().ToList(), string.Join("; ", new[] { string.Join(", ", classes) }.Concat(counts).Where(x => x.Length > 0))));
            }
            if (_passive.TryGetValue(g, out var nodes))
                list.Add(new SkillSource("passive", nodes.Select(n => n.Node).Distinct().ToList(), string.Join(", ", nodes.Select(n => n.Ascendancy).Where(x => x.Length > 0).Distinct())));
            if (_modGranted.TryGetValue(g, out var mods))
            {
                var rows = mods.Where(m => m < _c.T.Need("Mods").Rows).Select(_c.ModAt).ToList();
                list.Add(new SkillSource("mod", rows.Select(m => m.Id).Distinct().ToList(), string.Join(" / ", rows.SelectMany(m => m.Text.Lines).Distinct())));
            }
            if (_melee.TryGetValue(g, out var weapons)) list.Add(new SkillSource("weapon", [.. weapons], ""));
            if (_shapeshift.TryGetValue(g, out var forms)) list.Add(new SkillSource("shapeshift", forms.Distinct().ToList(), ""));
            return (list, list.Count > 0 ? "" : "the game's files do not say where this skill comes from");
        }

        /// <summary>A support's uncut gem by its level (UncutGemTiers of Uncut Support Gems), or "".</summary>
        public string UncutSupport(int level) => _uncutSupport.GetValueOrDefault(level) ?? "";

        // ---- a level's tooltip -------------------------------------------------------------------------------------------------------------------

        /// <summary>
        /// The tooltip of a gem's granted effect at a gem level: the main stat set's label, property lines and stat lines, then each other stat set
        /// and each additional granted effect (labelled with its skill's name).
        /// CLAUDE-CHOICE(skill-additional-effects): a gem's GemEffects.AdditionalGrantedEffects (a minion's own attack, Blasphemy's aura part) are
        /// rendered as further sets at the same level, labelled with their skill's name | IMPLIES: a minion gem shows its minion's skill lines beside
        /// its own; an additional effect with no row at that level shows only its constant lines.
        /// </summary>
        public GemLevel Level(int level, int required, int[] cost, int? ge, int[] more)
        {
            var lv = new GemLevel(level, required, cost);
            GemLevels++;
            if (ge is not { } e || e >= _granted.Rows) return lv;
            var sets = Effect(e, level, extraLabel: null);
            foreach (var x in more.Where(x => x < _granted.Rows && x != e))
            {
                var name = _granted.Ref(x, "ActiveSkill") is { } a && a < _active.Rows ? _active.Str(a, "DisplayedName") : "";
                if (name.Contains('{')) name = "";   // a name the game fills in ("Command: {0}"): the set's own label is used
                sets.AddRange(Effect(x, level, extraLabel: name));
            }
            if (sets.Count > 0)
            {
                lv.Label = sets[0].Label.Length > 0 ? sets[0].Label : null;
                lv.Props = sets[0].Props;
                lv.Lines = sets[0].Lines;
                var rest = sets.Skip(1).Where(s => s.Props.Count > 0 || s.Lines.Count > 0).ToList();
                lv.Sets = rest.Count > 0 ? rest : null;
            }
            if (lv.Lines.Count > 0 || lv.Sets?.Any(s => s.Lines.Count > 0) == true) LevelsWithLines++;
            return lv;
        }

        /// <summary>
        /// A granted effect's stat sets at a level (the first carries the effect's own property lines).
        /// An additional stat set starts from the first set's stats (its constant and level stats), its own values replacing them, less its
        /// IgnoredStats - the files' own evidence: Lightning Arrow's beam set (LightningArrowArcPlayer) ignores base_projectiles_cannot_chain and
        /// lightning_arrow_maximum_number_of_extra_targets, which only the first set holds, and its statset_1.csd hides
        /// active_skill_base_area_of_effect_radius, which only the first set holds; Herald of Ash's explosion set needs the first set's
        /// quality_display_..._is_gem for its gem line.
        /// </summary>
        List<GemStatSet> Effect(int ge, int level, string? extraLabel)
        {
            var list = new List<GemStatSet>();
            var support = _granted.Bool(ge, "IsSupport");
            var a = _granted.Ref(ge, "ActiveSkill") is { } ai && ai < _active.Rows ? ai : -1;
            var types = a >= 0 ? _active.Refs(a, "ActiveSkillTypes") : [];
            var attack = _attackType >= 0 && types.Contains(_attackType);
            var spell = _spellType >= 0 && types.Contains(_spellType);
            // CLAUDE-CHOICE(ammo-attack-damage): a crossbow ammunition skill (ActiveSkillType CrossbowAmmoSkill: the loading part) shows no "Attack
            // Damage" line at a multiplier of 0, as poe2db's Explosive Shot shows its "Ammunition" part (es.txt); Crossbow Shot's "Basic Bolt:
            // Ammunition" part lacks display_statset_hide_usage_stats, so the skill type decides | IMPLIES: every ammunition part reads alike; a
            // nonzero multiplier on one would still show.
            var ammo = _ammoType >= 0 && types.Contains(_ammoType);
            var (head, timing) = EffectProps(ge, level, support, attack, spell);
            var setRows = new List<int>();
            if (_granted.Ref(ge, "StatSet") is { } s0) setRows.Add(s0);
            setRows.AddRange(_granted.Refs(ge, "AdditionalStatSets"));
            List<(string Id, int Value)>? first = null;
            for (var i = 0; i < setRows.Count; i++)
            {
                var set = setRows[i];
                if (_sets is null || set >= _sets.Rows) continue;
                var labelRow = _sets.Ref(set, "Label") is { } lr && _labels != null && lr < _labels.Rows ? lr : -1;
                // CLAUDE-CHOICE(skill-hidden-sets): a stat set labelled "Hidden" (GrantedEffectLabels.Id) is left out, its lines and all | IMPLIES: a
                // skill's inner workings the game files mark hidden never show; the first set's property lines are kept even so, and a hidden first
                // set's stats still pass to the sets after it.
                var hidden = labelRow >= 0 && _labels!.Str(labelRow, "Id") == "Hidden";
                var label = labelRow >= 0 && !hidden ? _labels!.Str(labelRow, "Text") : "";
                if (i == 0 && extraLabel is { Length: > 0 }) label = label.Length > 0 ? $"{extraLabel}: {label}" : extraLabel;
                var (own, levelRow) = SetStats(set, level);
                var stats = own;
                if (i == 0) first = own;
                else if (first != null)
                {
                    stats = [.. first];
                    foreach (var (id, v) in own)
                        if (stats.FindIndex(x => x.Id == id) is var at and >= 0) stats[at] = (id, v);
                        else stats.Add((id, v));
                }
                var ignored = _sets.Refs(set, "IgnoredStats").Where(x => x < _c.StatIds.Length).Select(x => _c.StatIds[x]).ToHashSet(StringComparer.Ordinal);
                if (ignored.Count > 0) stats = stats.Where(x => !ignored.Contains(x.Id)).ToList();
                var hideUsage = stats.Any(x => x.Id == "display_statset_hide_usage_stats" && x.Value != 0);
                // A set carrying display_statset_hide_usage_stats shows no timing lines; the effect's cost, reservation and cooldown still head its
                // first set (poe2db 12-06, Explosive Shot: the gem's "Cost: (20—64) Mana" heads the tooltip, its "Ammunition" part has no timing).
                var setProps = SetProps(levelRow, attack, firstSet: i == 0, hideUsage || ammo);
                if (i == 0) setProps.InsertRange(0, hideUsage ? head : [.. head, .. timing]);
                if (hidden)
                {
                    if (i == 0 && setProps.Count > 0) list.Add(new GemStatSet(label, setProps, []));
                    continue;
                }
                list.Add(new GemStatSet(label, setProps, StatLines(stats, File(a, i, support))));
            }
            if (setRows.Count == 0 && head.Count + timing.Count > 0) list.Add(new GemStatSet(extraLabel ?? "", [.. head, .. timing], []));
            return list;
        }

        /// <summary>
        /// The description file that words a skill's stat set. CLAUDE-CHOICE(skill-desc-fallback): a set whose own file the game does not have (a
        /// statset_N.csd past the ones there, an empty StatDescription) is worded by skill_stat_descriptions.csd, the file the specific ones include |
        /// IMPLIES: such a set's skill-specific lines (if any) show as their generic wording; the render check counts the files not found.
        /// </summary>
        string File(int active, int set, bool support)
        {
            if (active < 0) return support ? GemFile : SkillFile;
            var path = _active.Str(active, "StatDescription");
            if (path.Length == 0) return SkillFile;
            if (_active.I32(active, "StatDescriptionType") == 2)
            {
                var at = path.LastIndexOf("statset_", StringComparison.OrdinalIgnoreCase);
                if (at >= 0) path = path[..at] + $"statset_{set}.csd";
            }
            return path.ToLowerInvariant();
        }

        GameStatTexts? Texts(string file)
        {
            if (_fileFailures.ContainsKey(file)) return null;
            try
            {
                if (_c.Texts(file) is { } t) return t;
                FilesMissing.Add(file);
                return file == SkillFile ? null : Texts(SkillFile);
            }
            catch (Exception ex) when (IsReadFailure(ex))
            {
                // A description file that cannot be read (a locked bundle): its sets get no stat lines this time, counted in the check line.
                _fileFailures[file] = $"{ex.GetType().Name}: {ex.Message}";
                return null;
            }
        }

        /// <summary>The property lines of a granted effect at a level (GrantedEffectsPerLevel and GrantedEffects), in the game's words.</summary>
        (List<string> Head, List<string> Timing) EffectProps(int ge, int level, bool support, bool attack, bool spell)
        {
            var props = new List<string>();
            var timing = new List<string>();
            if (_perLevel is null || !_effectLevel.TryGetValue((ge, level), out var r)) return (props, timing);
            if (support)
            {
                // CLAUDE-CHOICE(support-cost-multiplier): a support's CostMultiplier other than 100 (and 0, which 9 rows hold) reads as the game's "Cost &
                // Reservation Multiplier: 120%" | IMPLIES: if PoE2's tooltip now uses its "Cost Multiplier" string instead, only the label differs.
                var cm = _perLevel.I32(r, "CostMultiplier");
                if (cm is not (100 or 0)) props.Add($"{S("ItemDisplaySkillGemCostAndReservationMultiplier", "Cost & Reservation Multiplier")}: {cm}%");
                return (props, timing);
            }
            var amounts = _perLevel.I32s(r, "CostAmounts");
            var types = _granted.Refs(ge, "CostTypes");
            var costs = new List<string>();
            for (var k = 0; k < amounts.Length && k < types.Length; k++)
            {
                // A cost entry of 0 is shown, as the game's files give it: poe2db (12-06) shows "Cost: 0 Mana" in Firebolt's header (FireboltPlayer:
                // CostTypes [Mana], CostAmounts [0]) and on Explosive Shot's Projectile part. An effect with no cost entry gets no Cost line.
                if (_costTypes is null || types[k] >= _costTypes.Rows) continue;
                var div = Math.Max(1, _costTypes.I32(types[k], "Divisor"));
                costs.Add(_costTypes.Str(types[k], "FormatText").Replace("{0}", Trim((double)amounts[k] / div)).Trim());
            }
            if (costs.Count > 0) props.Add($"{S("ItemDisplaySkillGemManaCost", "Cost")}: {string.Join(", ", costs)}");
            var reserve = _perLevel.I32(r, "Reservation");
            // CLAUDE-CHOICE(reservation-spirit): GrantedEffectsPerLevel.Reservation reads as Spirit (the game's " [Spirit]" string, ClientStrings
            // ItemDisplayGemReservationSpirit) - the table has one Reservation number and no resource; all 117 reserving effects have no cost types to
            // tell another; the " Life" / " Mana" strings are tied to no column | IMPLIES: a skill that reserved life or mana would read as Spirit.
            if (reserve > 0) props.Add($"{S("ItemDisplaySkillGemManaReserved", "Reservation")}: {reserve}{S("ItemDisplayGemReservationSpirit", " Spirit")}");
            var cooldown = _perLevel.I32(r, "Cooldown");
            if (cooldown > 0)
            {
                var uses = _perLevel.I32(r, "StoredUses");
                var value = uses > 1
                    ? S("ItemDisplaySkillGemCooldownValueCount", "{0}s ({1} uses)").Replace("{0}", Num(cooldown / 1000.0, 2)).Replace("{1}", uses.ToString(CultureInfo.InvariantCulture))
                    : S("ItemDisplaySkillGemCooldownValue", "{0}s").Replace("{0}", Num(cooldown / 1000.0, 2));
                props.Add($"{S("ItemDisplaySkillGemCooldownTime", "Cooldown Time")}: {value}");
            }
            if (attack)
            {
                var attackTime = _perLevel.I32(r, "AttackTime");
                if (attackTime > 0) timing.Add($"{S("ItemDisplaySkillGemAttackTimeOverride", "Attack Time")}: {S("ItemDisplaySkillGemCastTimeValue", "{0}s").Replace("{0}", Num(attackTime / 1000.0, 2))}");
                // CLAUDE-CHOICE(attack-speed-shown): an attack's speed line shows only when its multiplier is not 100% of base | IMPLIES: an attack at
                // its weapon's own speed shows no Attack Speed line (the game's tooltip may show "100% of base"; the files hold no flag for it).
                var speed = _perLevel.I32(r, "AttackSpeedMultiplier");
                if (speed != 0) timing.Add($"{S("ItemDisplaySkillGemAttackSpeedMultiplier", "Attack Speed")}: {S("PercentageOfBase", "{0}% of base").Replace("{0}", (100 + speed).ToString(CultureInfo.InvariantCulture))}");
            }
            else
            {
                var cast = _granted.I32(ge, "CastTime");
                // CLAUDE-CHOICE(cast-time-decimals): a cast time shows two decimals in the game's "{0}s" ("1.10s") | IMPLIES: the decimals may differ
                // from the game's own tooltip (the files hold only the "{0}s" form, not the number's format).
                // CLAUDE-CHOICE(cast-or-use-time): a Spell (ActiveSkillType "Spell") reads "Cast Time", any other non-attack skill (warcries, buffs,
                // minion commands) the game's "Use Time" (ClientStrings ItemDisplaySkillGemUseTime) - HYPOTHESIS from the two strings, not checked
                // against a tooltip | IMPLIES: if the game words a non-spell's time "Cast Time" too, only the label differs.
                var timeLabel = spell ? S("ItemDisplaySkillGemCastTime", "Cast Time") : S("ItemDisplaySkillGemUseTime", "Use Time");
                if (cast > 0) timing.Add($"{timeLabel}: {S("ItemDisplaySkillGemCastTimeValue", "{0}s").Replace("{0}", Num(cast / 1000.0, 2))}");
            }
            return (props, timing);
        }

        /// <summary>A stat set's own stats at a level, in its order (implicit, constant, the level's float, additional and flag stats), and its
        /// GrantedEffectStatSetsPerLevel row at that level (-1: none).</summary>
        (List<(string Id, int Value)> Stats, int LevelRow) SetStats(int set, int level)
        {
            var levelRow = -1;
            var ids = new List<string>();
            var vals = new List<int>();
            var statIds = _c.StatIds;
            void Add(int stat, int v)
            {
                if (stat >= statIds.Length) return;
                var id = statIds[stat];
                var at = ids.IndexOf(id);
                // CLAUDE-CHOICE(skill-stat-sum): a stat listed twice in a set (constant and per level) has its values added | IMPLIES: none is
                // known to be listed twice today; if one is, its line shows the sum.
                if (at >= 0) vals[at] += v;
                else { ids.Add(id); vals.Add(v); }
            }
            foreach (var s in _sets!.Refs(set, "ImplicitStats")) Add(s, 1);
            var constant = _sets.Refs(set, "ConstantStats");
            var constantValues = _sets.I32s(set, "ConstantStatsValues");
            for (var k = 0; k < constant.Length; k++) Add(constant[k], k < constantValues.Length ? constantValues[k] : 0);
            if (_setLevels != null && _setLevel.TryGetValue((set, level), out var r))
            {
                var floats = _setLevels.Refs(r, "FloatStats");
                var resolved = _setLevels.I32s(r, "BaseResolvedValues");
                var floatValues = _setLevels.F32s(r, "FloatStatsValues");
                // CLAUDE-CHOICE(float-stats-resolved): a float stat (a spell's damage) takes BaseResolvedValues, the value the game resolved for this
                // level; FloatStatsValues, rounded, only where no resolved value is listed | IMPLIES: Arc level 1 reads "1 to 13" - the resolved numbers,
                // not an interpolation of ours.
                for (var k = 0; k < floats.Length; k++)
                    Add(floats[k], k < resolved.Length ? resolved[k] : k < floatValues.Length ? (int)Math.Round(floatValues[k], MidpointRounding.AwayFromZero) : 0);
                var more = _setLevels.Refs(r, "AdditionalStats");
                var moreValues = _setLevels.I32s(r, "AdditionalStatsValues");
                for (var k = 0; k < more.Length; k++) Add(more[k], k < moreValues.Length ? moreValues[k] : 0);
                foreach (var s in _setLevels.Refs(r, "AdditionalFlags")) Add(s, 1);
                levelRow = r;
            }
            return (ids.Select((id, k) => (id, vals[k])).ToList(), levelRow);
        }

        /// <summary>
        /// A stat set's property lines at a level: its attack damage and critical hit chance.
        /// An attack's BaseMultiplier (ten-thousandths: -2000) reads "Attack Damage: 80% of base" (the game's PercentageOfBase). Settled against
        /// poe2db (12-06): Lightning Arrow "Attack Damage: (80—250)% of base" (its first set: -2000 at level 1, 15000 at level 20); its Beam set
        /// (BaseMultiplier 0 at every level) shows no Attack Damage line; Explosive Shot's "Ammunition" and "Explosion" parts (BaseMultiplier 0, both
        /// carrying display_statset_hide_usage_stats) show none either. So a set shows the line when its own multiplier is not 0, and a first set
        /// without display_statset_hide_usage_stats shows it even at 0.
        /// CLAUDE-CHOICE(hidden-usage-damage): a set carrying display_statset_hide_usage_stats keeps its own nonzero Attack Damage (Rapid Assault's
        /// Final Strike 312%, Explosion 175% -> 546%; Snipe's Explosion; Earthquake's Aftershock) - poe2db's pages showed only such sets at 0 |
        /// IMPLIES: HYPOTHESIS until a look at one of those tooltips; if the game hides it there too, those 58 sets lose the line.
        /// </summary>
        List<string> SetProps(int r, bool attack, bool firstSet, bool hideUsage)
        {
            var props = new List<string>();
            if (r < 0 || _setLevels is null) return props;
            var crit = attack && _setLevels.I32(r, "AttackCritChance") > 0 ? _setLevels.I32(r, "AttackCritChance") : _setLevels.I32(r, "SpellCritChance");
            var baseMultiplier = _setLevels.I32(r, "BaseMultiplier");
            if (attack && (firstSet && !hideUsage || baseMultiplier != 0))
                props.Add($"{S("ItemDisplaySkillGemAttackDamageEffectiveness", "Attack Damage")}: {S("PercentageOfBase", "{0}% of base").Replace("{0}", Trim(100 + baseMultiplier / 100.0))}");
            if (crit > 0) props.Add($"{S("ItemDisplaySkillGemCriticalStrikeChance", "Critical Hit Chance")}: {Num(crit / 100.0, 2)}%");
            return props;
        }

        /// <summary>A stat set's stat lines, worded by its description file (in the files' order), tallied for the SKILL LINES check.</summary>
        List<string> StatLines(List<(string Id, int Value)> stats, string file)
        {
            if (stats.Count == 0 || Texts(file) is not { } texts) return [];
            var v = stats.Select(x => x.Value).ToArray();
            var rendered = texts.Render(stats.Select(x => x.Id).ToArray(), v, v, _c.Lookup, Unknown, fileOrder: true);
            foreach (var h in rendered.Hidden)
                if (texts.IsHidden(h)) GameHides[h] = GameHides.GetValueOrDefault(h) + 1;
                else Nowhere[h] = Nowhere.GetValueOrDefault(h) + 1;
            // "No line fits its values": the game shows no line either (one projectile, a table-only description, a quality line) - counted apart.
            foreach (var n in rendered.Notes)
                if (n.StartsWith("no line of ", StringComparison.Ordinal)) Silent++;
                else { MarkedLines++; Notes[n] = Notes.GetValueOrDefault(n) + 1; }
            Lines += rendered.Lines.Count;
            RawLines += rendered.Lines.Count(l => l.Contains('{') || l.Contains('<') || l.Contains('_'));
            return rendered.Lines;
        }

        /// <summary>The SKILL LINES check line: the lines rendered, the stats no file words (the worst 10), the marked lines, the files not found.</summary>
        public string CheckLine()
        {
            var worst = Nowhere.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Take(10).Select(kv => $"{kv.Key} x{kv.Value}");
            var notes = Notes.OrderByDescending(kv => kv.Value).Take(5).Select(kv => $"{kv.Key} x{kv.Value}");
            return $"SKILL LINES: {Lines} stat lines at {LevelsWithLines} of {GemLevels} gem levels; {RawLines} lines with a raw stat id or placeholder; " +
                   $"{MarkedLines} lines marked{(Notes.Count > 0 ? $" ({string.Join(", ", notes)})" : "")}; {Silent} descriptions with no line at their values (the game shows none: one projectile, table-only and quality-only lines); " +
                   $"{Nowhere.Values.Sum()} stat values worded by no description file ({Nowhere.Count} stats; the worst 10: {(Nowhere.Count == 0 ? "none" : string.Join(", ", worst))}); " +
                   $"{GameHides.Values.Sum()} hidden by the game (no_description, {GameHides.Count} stats)" +
                   (Unknown.Count > 0 ? $"; unknown handlers: {string.Join(", ", Unknown.Select(kv => $"{kv.Key} x{kv.Value}"))}" : "") +
                   (FilesMissing.Count > 0 ? $"; {FilesMissing.Count} description files not in the game (skill_stat_descriptions.csd used): {string.Join(", ", FilesMissing.Take(5))}{(FilesMissing.Count > 5 ? " ..." : "")}" : "") +
                   (TablesMissing.Count > 0 ? $"; TABLES NOT READ: {string.Join(", ", TablesMissing)}" : "") +
                   (FailedGems > 0 ? $"; FORMAT 2 FAILED for {FailedGems} gems (their format-1 fields kept: {string.Join(", ", _failedNames)}{(FailedGems > 5 ? " ..." : "")}; " +
                                     $"{string.Join("; ", _failures.OrderByDescending(kv => kv.Value).Take(3).Select(kv => $"{kv.Key} x{kv.Value}"))})" : "; format 2 failed for no gem") +
                   (_fileFailures.Count > 0 ? $"; DESCRIPTION FILES NOT READ: {_fileFailures.Count} ({string.Join("; ", _fileFailures.Take(3).Select(kv => $"{kv.Key}: {kv.Value}"))})" : "");
        }
    }
}
