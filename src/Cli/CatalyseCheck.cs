using System.Globalization;
using PoE2PriceTool;
using PoE2PriceTool.Bases;
using PoE2PriceTool.Config;
using PoE2PriceTool.GameFiles;

/// <summary>
/// catalyse-check (round 138, the Omen of Catalysing Exaltation): on made-up crafting bases only - no config file read or written, no request sent.
/// 1. the omen's table: used with an Exalted Orb, offered on rings and amulets only; the 13 catalysts and their tags; 5x at 20% quality, 7.5x at 40%;
///    a Breach Ring's most quality 40%;
/// 2. the catalysts offered for a line: Flesh for "+# to maximum Life", Xoph's and Reaver for "Adds # to # Fire damage to Attacks", none on a body armour;
/// 3. the odds on a made-up rare Vitalic Ring making "+# to maximum Life" with a Perfect Exalted Orb: with the omen and a Flesh Catalyst the line's
///    weight is exactly 5x and the chance higher; a Breach Ring's 7.5x higher still; a Xoph's Catalyst (fire) makes it lower; the omen with no catalyst,
///    or on a body armour, says why and gives no chance.
/// </summary>
static class CatalyseCheck
{
    const string Omen = "Omen of Catalysing Exaltation";

    public static int Run(Engine e)
    {
        var bad = 0;
        void Check(string what, bool ok) { if (!ok) bad++; Console.WriteLine($"{(ok ? "OK   " : "WRONG")} {what}"); }
        static string F(double? v) => v is { } x ? x.ToString("0.000000", CultureInfo.InvariantCulture) : "-";

        // 1. The table.
        var omen = CraftCurrencies.Of(Omen);
        Check("the omen changes an Exalted Orb, its effect counted", omen is { Does: CraftDoes.Omen, Omen: OmenDoes.Catalyse, For: [CraftDoes.AddToRare] });
        Check("offered with an Exalted Orb on a Ring and an Amulet", CraftCurrencies.OmensFor(CraftDoes.AddToRare, "Ring").Contains(Omen) && CraftCurrencies.OmensFor(CraftDoes.AddToRare, "Amulet").Contains(Omen));
        Check("not offered on a Body Armour, a Belt, or a class not known", !CraftCurrencies.OmensFor(CraftDoes.AddToRare, "Body Armour").Contains(Omen)
                                                                              && !CraftCurrencies.OmensFor(CraftDoes.AddToRare, "Belt").Contains(Omen) && !CraftCurrencies.OmensFor(CraftDoes.AddToRare).Contains(Omen));
        Check("the other Exaltation omens still offered without a class", CraftCurrencies.OmensFor(CraftDoes.AddToRare).Contains("Omen of Sinistral Exaltation"));
        Check($"13 catalysts, Flesh = life, Carapace = defences ({CraftCurrencies.Catalysts.Count})", CraftCurrencies.Catalysts.Count == 13
              && CraftCurrencies.CatalystOf("Flesh Catalyst")?.Tag == "life" && CraftCurrencies.CatalystOf("Carapace Catalyst")?.Tag == "defences" && CraftCurrencies.CatalystOf("Orb of Alchemy") is null);
        Check($"5x at 20%, 7.5x at 40% ({CraftCurrencies.CatalyseWeight(20)}, {CraftCurrencies.CatalyseWeight(40)})", CraftCurrencies.CatalyseWeight(20) == 5 && CraftCurrencies.CatalyseWeight(40) == 7.5);
        Check($"most quality: Vitalic Ring {CraftCurrencies.MaxQuality("Vitalic Ring")}%, Breach Ring {CraftCurrencies.MaxQuality("Breach Ring")}%, Refined Breach Ring {CraftCurrencies.MaxQuality("Refined Breach Ring")}%, any 20%",
            CraftCurrencies.MaxQuality("Vitalic Ring") == 20 && CraftCurrencies.MaxQuality("Breach Ring") == 40 && CraftCurrencies.MaxQuality("Refined Breach Ring") == 45 && CraftCurrencies.MaxQuality("") == 20);

        // 2 and 3 need the game's modifiers and poe2db's weights.
        for (var i = 0; i < 600 && GameMods.Current is null; i++) Thread.Sleep(100);
        CraftOdds.Warm();
        if (GameMods.Current is null || ModWeights.Current is null)
        {
            Console.WriteLine($"WRONG the game's modifiers ({GameMods.Current is not null}) or poe2db's weights ({ModWeights.Current is not null}) are not read: the odds not checked");
            return 1;
        }
        static CraftingBase Ring(string baseType, string cls = "Ring") => new() { Name = "made-up " + baseType, BaseType = baseType, ItemClass = cls, Rarity = "rare", MinItemLevel = 82 };
        static CraftOutcome Making(string text, params string[] uses) => new()
        {
            Case = "best", Rarity = "rare",
            Affixes = [new AffixSpec { Text = text, UpToTier = 3, Generation = "prefix", Uses = uses.Length > 0 ? [.. uses] : null }],
        };
        const string Life = "+# to maximum Life";
        const string Fire = "Adds # to # Fire damage to Attacks";

        var vitalic = Ring("Vitalic Ring");
        Check($"catalysts for {Life}: {string.Join(", ", CraftOdds.CatalystsFor(vitalic, Making(Life), 0))}", CraftOdds.CatalystsFor(vitalic, Making(Life), 0) is ["Flesh Catalyst"]);
        var fireOnes = CraftOdds.CatalystsFor(vitalic, Making(Fire), 0);
        Check($"catalysts for {Fire}: {string.Join(", ", fireOnes)}", fireOnes.Contains("Xoph's Catalyst") && fireOnes.Contains("Reaver Catalyst") && !fireOnes.Contains("Flesh Catalyst"));
        var armour = Ring("", "Body Armour");
        armour.Attributes = "Str";
        Check("no catalyst on a body armour", CraftOdds.CatalystsFor(armour, Making(Life), 0).Count == 0);

        LineOdds? Line(CraftingBase b, params string[] uses)
        {
            var r = CraftOdds.Work(b, Making(Life, uses), null, e.Rates);
            foreach (var n in r.Notes.Where(n => n.Contains("Catalys", StringComparison.Ordinal))) Console.WriteLine($"      note: {n}");
            return r.Lines.FirstOrDefault(l => l.Index == 0);
        }
        var plain = Line(vitalic, "Perfect Exalted Orb");
        var flesh = Line(vitalic, "Perfect Exalted Orb", Omen, "Flesh Catalyst");
        Console.WriteLine($"      plain {F(plain?.Chance)} [{plain?.Pool?.Hit:0.#} of {plain?.Pool?.All:0.#}] | Flesh {F(flesh?.Chance)} [{flesh?.Pool?.Hit:0.#} of {flesh?.Pool?.All:0.#}]");
        Check("the plain line has a chance and a weight", plain is { Chance: > 0, Pool: { Hit: > 0 } });
        Check("with the omen and Flesh: the line's weight exactly 5x", plain?.Pool is { } p0 && flesh?.Pool is { } p1 && Math.Abs(p1.Hit - 5 * p0.Hit) < 1e-6 * p0.Hit);
        Check("with the omen and Flesh: the whole weight grows by 4x the life modifiers' (more than the line's 4x)", plain?.Pool is { } a0 && flesh?.Pool is { } a1 && a1.All - a0.All >= 4 * a0.Hit - 1e-6);
        Check("with the omen and Flesh: the chance is higher, below 5x", flesh?.Chance > plain?.Chance && flesh?.Chance < 5 * plain?.Chance);
        var breach = Line(Ring("Breach Ring"), "Perfect Exalted Orb", Omen, "Flesh Catalyst");
        var breachPlain = Line(Ring("Breach Ring"), "Perfect Exalted Orb");
        Console.WriteLine($"      Breach Ring plain {F(breachPlain?.Chance)} | Flesh {F(breach?.Chance)} [{breach?.Pool?.Hit:0.#} of {breach?.Pool?.All:0.#}]");
        Check("a Breach Ring's 40%: the line's weight exactly 7.5x", breachPlain?.Pool is { } b0 && breach?.Pool is { } b1 && Math.Abs(b1.Hit - 7.5 * b0.Hit) < 1e-6 * b0.Hit);
        var xoph = Line(vitalic, "Perfect Exalted Orb", Omen, "Xoph's Catalyst");
        Console.WriteLine($"      Xoph's {F(xoph?.Chance)}");
        Check("a Xoph's Catalyst (fire) makes the life line less likely", xoph?.Chance < plain?.Chance && xoph?.Pool?.Hit is { } xh && plain?.Pool?.Hit is { } ph && Math.Abs(xh - ph) < 1e-6 * ph);
        var none = Line(vitalic, "Perfect Exalted Orb", Omen);
        Console.WriteLine($"      no catalyst: {F(none?.Chance)} ({none?.Why})");
        Check("the omen with no catalyst says to pick one, no chance", none is { Chance: null } && none.Why.Contains("pick one", StringComparison.Ordinal));
        var onArmour = CraftOdds.Work(armour, Making("+# to maximum Life", "Perfect Exalted Orb", Omen, "Flesh Catalyst"), null, e.Rates).Lines.FirstOrDefault();
        Console.WriteLine($"      body armour: {F(onArmour?.Chance)} ({onArmour?.Why})");
        Check("on a body armour the omen says rings and amulets, no chance", onArmour is { Chance: null } && onArmour.Why.Contains("rings and amulets", StringComparison.Ordinal));
        Check("the Flesh line's cost counts the omen and one catalyst", CraftOdds.Work(vitalic, Making(Life, "Perfect Exalted Orb", Omen, "Flesh Catalyst"), null, e.Rates) is var w
                                                                          && w.Own.Any(x => x.Name == Omen) && w.Own.Any(x => x.Name == "Flesh Catalyst" && x.Count == 1));

        Console.WriteLine(bad == 0 ? "catalyse-check: all OK" : $"catalyse-check: {bad} WRONG");
        return bad == 0 ? 0 : 1;
    }
}
