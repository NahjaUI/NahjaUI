using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using NahjaUI.Game;

namespace NahjaUI.Modules.JobGauges;

/// <summary>
/// One row of a generic job gauge: its name, its height and its list of colours (the game data says which colour each row uses
/// at every moment, see GaugePartSnapshot.Variant and SlotColors). Marks are fractions of a bar where a line is drawn (where a spender can be used).
/// A row of timer bars (the DoTs) can have a refresh warning: WarnSeconds is the default number of seconds left from which a bar takes the colour number
/// WarnVariant (the user can change the number, see ExtraPartSettings.WarnSeconds), and the mark is drawn at that moment of the bar. The values of the bars
/// of such a row are in seconds and Max is the duration of the effect, so the mark is exact whatever the duration is (20, 30 or 45 seconds). 0: no warning.
/// Level is the level at which the job learns the row (1: from the start). The Jobs page lists the rows in that order and shows the level of the ones learned later.
/// </summary>
internal sealed record GaugePartDef(string Id, string Label, int Height, Vector4[] Colors, string[] ColorNames, float[]? Marks = null, float WarnSeconds = 0f, int WarnVariant = 0, int Level = 1, bool Listed = true);

/// <summary>A job that uses the generic gauge: its rows from top to bottom, the windows of the game that are hidden when it is on, and a sample for the preview.</summary>
internal sealed record ExtraGaugeDef(uint JobId, string Abbr, string Name, GaugePartDef[] Parts, string[] NativeWindows, GaugePartSnapshot[] Sample);

/// <summary>
/// The gauges of the melee, physical ranged and caster jobs (Red Mage has its own). They are not one class each: every job is a list of rows
/// (bars, pips and slots) that the game data fills (GameDataProvider.BuildExtraGauge) and one module draws, with one settings page for all.
/// </summary>
internal static class ExtraGauges
{
    private static Vector4 C(float r, float g, float b) => new(r, g, b, 1f);

    private static readonly float[] Half = { 0.5f };

    public static readonly ExtraGaugeDef[] All =
    {
        new(20, "MNK", "Monk", new GaugePartDef[]
        {
            // The colors are the ones of the game's gauge (the Lodestone job guide): yellow chakra, pink Opo-opo, purple Raptor, green Coeurl; the Fury stacks are
            // diamonds (pink-red, purple and cyan), and the two Nadi are strong so they can be told apart (Lunar pink, Solar yellow).
            new("fury", "Fury", 6, new[] { C(0.93f, 0.33f, 0.50f), C(0.55f, 0.35f, 0.90f), C(0.10f, 0.90f, 0.95f) }, new[] { "Opo-opo's Fury", "Raptor's Fury", "Coeurl's Fury" }, Level: 18),
            new("chakra", "Chakra", 6, new[] { C(1f, 0.85f, 0.35f) }, new[] { "Chakra" }, Level: 15),
            new("blitz", "Beast Chakra", 6, new[] { C(1f, 0.35f, 0.65f), C(0.60f, 0.40f, 0.95f), C(0.30f, 0.90f, 0.40f) }, new[] { "Opo-opo", "Raptor", "Coeurl" }, Level: 60),
            new("nadi", "Nadi", 6, new[] { C(1f, 0.40f, 0.82f), C(1f, 0.85f, 0.10f) }, new[] { "Lunar", "Solar" }, Level: 60)
        }, new[] { "JobHudMNK0", "JobHudMNK1" }, new GaugePartSnapshot[]
        {
            new("fury", GaugePartKind.Slots, 0, 4, SlotColors: new[] { 0, 1, 2, -1 }),
            new("chakra", GaugePartKind.Pips, 3, 5),
            new("blitz", GaugePartKind.Slots, 0, 3, SlotColors: new[] { 0, 1, -1 }),
            new("nadi", GaugePartKind.Slots, 0, 2, SlotColors: new[] { 0, -1 })
        }),

        new(22, "DRG", "Dragoon", new GaugePartDef[]
        {
            // The colors of the game's gauge (the Lodestone job guide image): Life of the Dragon is red; Blood of the Dragon, which it replaces at level 70, is cyan.
            new("lotd", "Life of the Dragon", 6, new[] { C(0.88f, 0.26f, 0.26f), C(0.28f, 0.74f, 0.91f) }, new[] { "Life of the Dragon", "Blood of the Dragon" }),
            // The chevrons of the game's gauge: a glowing pink-white (measured on the Lodestone job guide image).
            new("focus", "Firstminds' Focus", 6, new[] { C(0.96f, 0.72f, 0.96f) }, new[] { "Focus" })
        }, new[] { "JobHudDRG0" }, new GaugePartSnapshot[]
        {
            new("lotd", GaugePartKind.Bar, 12000, 20000, Text: "12"),
            new("focus", GaugePartKind.Pips, 1, 2)
        }),

        new(30, "NIN", "Ninja", new GaugePartDef[]
        {
            // The colors of the game's gauge (Lodestone job guide, simple mode): the Ninki bar is violet and turns red from 50 (Ninki actions available); the Kazematoi diamonds are violet (a little darker than the pale pink-violet of the guide image, by Sandro's choice).
            new("ninki", "Ninki", 6, new[] { C(0.50f, 0.25f, 0.88f), C(0.94f, 0.31f, 0.31f) }, new[] { "Ninki (below 50)", "Ninki (50 or more, actions available)" }, Half),
            new("kazematoi", "Kazematoi", 6, new[] { C(0.66f, 0.38f, 0.92f) }, new[] { "Kazematoi" })
        }, new[] { "JobHudNIN0", "JobHudNIN1", "JobHudNIN1v70" }, new GaugePartSnapshot[]
        {
            new("ninki", GaugePartKind.Bar, 60, 100, Text: "60"),
            new("kazematoi", GaugePartKind.Pips, 3, 5)
        }),

        new(34, "SAM", "Samurai", new GaugePartDef[]
        {
            new("kenki", "Kenki", 6, new[] { C(0.90f, 0.30f, 0.30f) }, new[] { "Kenki" }, new[] { 0.25f, 0.5f }),
            new("sen", "Sen", 6, new[] { C(0.45f, 0.75f, 1f), C(0.90f, 0.90f, 0.95f), C(0.95f, 0.45f, 0.50f) }, new[] { "Setsu", "Getsu", "Ka" }),
            new("meditation", "Meditation", 6, new[] { C(1f, 0.75f, 0.30f) }, new[] { "Meditation" })
        }, new[] { "JobHudSAM0", "JobHudSAM1" }, new GaugePartSnapshot[]
        {
            new("kenki", GaugePartKind.Bar, 55, 100, Text: "55"),
            new("sen", GaugePartKind.Slots, 0, 3, SlotColors: new[] { 0, 1, -1 }),
            new("meditation", GaugePartKind.Pips, 2, 3)
        }),

        new(39, "RPR", "Reaper", new GaugePartDef[]
        {
            // Death's Design is not a bar of the gauge: it is a tracker (icon with its time) in the Rotation row.
            // The colours of the game's simple mode: the Soul gauge is a red-pink bar and the Shroud gauge a cyan one. In Enshroud the row turns into five diamonds with the seconds left:
            // the Lemure Shroud (cyan) that Void Reaping, Cross Reaping and Grim Reaping spend turns into Void Shroud (magenta), which Lemure's Slice and Lemure's Scythe spend.
            new("soul", "Soul", 6, new[] { C(1f, 0.22f, 0.48f) }, new[] { "Soul" }, Half, Level: 50),
            new("shroud", "Shroud", 6, new[] { C(0.10f, 0.88f, 1f), C(0.25f, 0.88f, 1f), C(0.90f, 0.20f, 0.95f) }, new[] { "Shroud", "Lemure Shroud (enshrouded)", "Void Shroud (enshrouded)" }, Half, Level: 80)
        }, new[] { "JobHudRRP0", "JobHudRRP1" }, new GaugePartSnapshot[]
        {
            new("soul", GaugePartKind.Bar, 50, 100, Text: "50"),
            new("shroud", GaugePartKind.Bar, 70, 100, Text: "70")
        }),

        new(41, "VPR", "Viper", new GaugePartDef[]
        {
            // The two blades of the game's Vipersight as two pips: the side the game's gauge lights is lit. The colour says the step: yellow for the starter (the game's Honed glow),
            // the finisher step says the direction: flank green, rear red.
            new("sight", "Vipersight", 6, new[] { C(1f, 0.82f, 0.30f), C(0.35f, 0.90f, 0.35f), C(0.92f, 0.25f, 0.30f), C(0.55f, 0.90f, 1f), C(1f, 0.55f, 0.15f), C(0.55f, 0.95f, 0.70f), C(1f, 0.58f, 0.58f), C(0.62f, 0.55f, 1f) }, new[] { "Starter and middle step", "Flank finisher (Hunter's)", "Rear finisher (Swiftskin's)", "Reawaken (generations left)", "AoE combo", "Vicewinder: Hunter's Coil (flank)", "Vicewinder: Swiftskin's Coil (rear)", "Vicepit (AoE twinblade)" }),
            new("ogcd", "Serpent's Tail / Twinfang / Twinblood", 6, new[] { C(0.65f, 0.48f, 0.92f) }, new[] { "Ready to use" }, Level: 55),
            new("coil", "Rattling Coil", 6, new[] { C(0.96f, 0.45f, 0.50f) }, new[] { "Rattling Coil" }, Level: 82),
            new("offering", "Serpent Offering", 6, new[] { C(0.95f, 0.35f, 0.15f), C(0.35f, 0.65f, 1f) }, new[] { "Serpent Offering (below 50)", "Serpent Offering (50 or more, Reawaken ready)" }, Half, Level: 90)
        }, new[] { "JobHudRDB0", "JobHudRDB1" }, new GaugePartSnapshot[]
        {
            new("sight", GaugePartKind.Slots, 0, 2, SlotColors: new[] { 1, 1 }, Highlights: 1 << 1),
            new("ogcd", GaugePartKind.Slots, 0, 3, SlotColors: new[] { 0, 0, 0 }, Highlights: 5),
            new("coil", GaugePartKind.Pips, 2, 3),
            new("offering", GaugePartKind.Bar, 60, 100, Text: "60", Text3: "2")
        }),

        new(23, "BRD", "Bard", new GaugePartDef[]
        {
            // The three songs as cells side by side, one per song learned (the order they are learned: Mage's Ballad, Army's Paeon, Wanderer's Minuet), as wide
            // as the other rows. Full colour: the song is ready. Emptying from the right: it is playing (45 seconds; the mark is where to leave it). Pale and
            // filling from the left, in the grey of the row ("Recharging"): it is on recast (it is full the moment the song is ready again).
            // The song that is playing pulses and shows the seconds it has left; it turns red from the mark. While the Wanderer's Minuet plays the three cells are the three
            // stacks of Pitch Perfect (three pale diamonds, red with 3 seconds left). The DoTs are not a row any more: they are the usual trackers.
            // The colours are the ones of the game's gauge.
            new("song", "Songs", 6, new[] { C(0.62f, 0.78f, 0.28f), C(0.90f, 0.42f, 0.78f), C(1f, 0.60f, 0.15f), C(0.30f, 0.30f, 0.35f), C(0.85f, 0.20f, 0.18f), C(0.70f, 0.88f, 1f) }, new[] { "Wanderer's Minuet", "Mage's Ballad", "Army's Paeon", "Recharging", "Time to leave the song (and Pitch Perfect with 3 seconds left)", "Pitch Perfect stacks" }, Level: 30),
            new("repertoire", "Repertoire", 6, new[] { C(0.70f, 0.88f, 1f) }, new[] { "Wanderer's Minuet" }, Level: 52, Listed: false),
            new("soulvoice", "Soul Voice", 6, new[] { C(0.85f, 0.20f, 0.18f), C(0.35f, 0.90f, 0.10f), C(0.72f, 1f, 0.30f) }, new[] { "Under 20 (Apex Arrow cannot be used)", "Apex Arrow", "80 or more (Blast Arrow Ready)" }, new[] { 0.2f, 0.8f }, Level: 80)
        }, new[] { "JobHudBRD0" }, new GaugePartSnapshot[]
        {
            new("song", GaugePartKind.Cells, 0, 3, Cells: new[] { new GaugeCell(0, 0.6f, true, 3f / 45f, "27"), new GaugeCell(1, 1f, true), new GaugeCell(2, 0.4f, false) }),
            new("repertoire", GaugePartKind.Pips, 2, 3),
            new("soulvoice", GaugePartKind.Bar, 40, 100, Text: "40", Text3: "2", Variant: 1)
        }),

        new(31, "MCH", "Machinist", new GaugePartDef[]
        {
            new("heat", "Heat", 6, new[] { C(1f, 0.50f, 0.20f), C(1f, 0.25f, 0.15f) }, new[] { "Heat", "Overheated (time left)" }, Half),
            new("battery", "Battery", 6, new[] { C(0.40f, 0.75f, 1f), C(0.55f, 0.90f, 1f) }, new[] { "Battery", "Automaton Queen (time left)" }, Half)
        }, new[] { "JobHudMCH0" }, new GaugePartSnapshot[]
        {
            new("heat", GaugePartKind.Bar, 60, 100, Text: "60"),
            new("battery", GaugePartKind.Bar, 40, 100, Text: "40")
        }),

        new(38, "DNC", "Dancer", new GaugePartDef[]
        {
            // The buff to keep up: it pulses in red while Standard Finish is missing.
            new("standard", "Standard Finish", 6, new[] { C(0.95f, 0.75f, 0.30f) }, new[] { "Standard Finish" }, Level: 15),
            // The four colours of the steps of the dance (lit: the step to do in the dance, the procs and the combo button that can be pressed outside it; dim: the next step of the dance).
            new("steps", "Steps and procs", 6, new[] { C(1f, 0.85f, 0.35f), C(0.45f, 0.85f, 0.50f), C(0.40f, 0.60f, 1f), C(0.90f, 0.35f, 0.30f) }, new[] { "Pirouette / Silken Flow", "Jete / Silken Symmetry", "Entrechat / Fountain combo", "Emboite / Cascade combo" }),
            new("feathers", "Feathers", 6, new[] { C(0.72f, 0.40f, 1f) }, new[] { "Feathers" }, Level: 30),
            new("esprit", "Esprit", 6, new[] { C(1f, 0.55f, 0.75f) }, new[] { "Esprit" }, Half, Level: 76)
        }, new[] { "JobHudDNC0", "JobHudDNC1" }, new GaugePartSnapshot[]
        {
            new("standard", GaugePartKind.Bar, 38, 60, Text: "38"),
            new("steps", GaugePartKind.Slots, 0, 4, SlotColors: new[] { 0, 1, 2, 3 }, Highlights: 1 << 2, Dim: 1 << 1),
            new("feathers", GaugePartKind.Pips, 3, 4),
            new("esprit", GaugePartKind.Bar, 60, 100, Text: "60")
        }),

        new(25, "BLM", "Black Mage", new GaugePartDef[]
        {
            // The colors of the game's own gauge (the Lodestone job guide, measured): Astral Fire salmon red, Umbral Ice light blue, Polyglot pink, Astral Soul soft orange.
            new("element", "Astral Fire / Umbral Ice", 6, new[] { C(0.98f, 0.45f, 0.45f), C(0.50f, 0.74f, 1f) }, new[] { "Astral Fire", "Umbral Ice" }),
            new("hearts", "Umbral Hearts", 6, new[] { C(0.95f, 0.95f, 0.90f) }, new[] { "Umbral Hearts" }, Level: 58),
            new("polyglot", "Polyglot", 6, new[] { C(0.98f, 0.58f, 0.86f) }, new[] { "Polyglot" }, Level: 70),
            new("soul", "Astral Soul", 6, new[] { C(0.97f, 0.65f, 0.30f) }, new[] { "Astral Soul" }, Level: 100)
        }, new[] { "JobHudBLM0", "JobHudBLM1" }, new GaugePartSnapshot[]
        {
            new("element", GaugePartKind.Pips, 3, 3),
            new("hearts", GaugePartKind.Pips, 2, 3),
            new("polyglot", GaugePartKind.Pips, 1, 3, 0.5f),
            new("soul", GaugePartKind.Pips, 4, 6)
        }),

        new(27, "SMN", "Summoner", new GaugePartDef[]
        {
            // The colors of the game's gauge (the Lodestone job guide image). The gems are almost white in the middle, so these are the ones of their border
            // (the stronger ones): purple Aetherflow, red Ifrit, orange Titan, green Garuda. The demi-summon bar is the teal of Bahamut, taken from the left of
            // its gradient (the right end turns almost white); Phoenix is the red-orange, Solar Bahamut the light blue and Dreadwyrm Trance (before Bahamut) the olive yellow.
            new("aetherflow", "Aetherflow", 6, new[] { C(0.72f, 0.46f, 0.88f) }, new[] { "Aetherflow" }, Level: 10),
            new("primals", "Primals ready", 6, new[] { C(0.85f, 0.25f, 0.22f), C(0.92f, 0.62f, 0.28f), C(0.30f, 0.85f, 0.25f) }, new[] { "Ifrit", "Titan", "Garuda" }, Level: 6),
            new("trance", "Trance", 6, new[] { C(0.85f, 0.25f, 0.22f), C(0.92f, 0.62f, 0.28f), C(0.30f, 0.85f, 0.25f), C(0.15f, 0.60f, 0.61f), C(0.66f, 0.22f, 0.08f), C(0.52f, 0.76f, 1f), C(0.60f, 0.56f, 0.12f) }, new[] { "Ifrit", "Titan", "Garuda", "Bahamut", "Phoenix", "Solar Bahamut", "Dreadwyrm Trance" }, Level: 6)
        }, new[] { "JobHudSMN0", "JobHudSMN1" }, new GaugePartSnapshot[]
        {
            new("aetherflow", GaugePartKind.Pips, 1, 2),
            // The text of the row is the seconds of the attunement, over the pip of the primal that is attuned (the first one in the preview).
            new("primals", GaugePartKind.Slots, 0, 3, SlotColors: new[] { 0, 1, -1 }, Text: "28", Variant: 1),
            new("trance", GaugePartKind.Bar, 18000, 30000, Text: "18")
        }),

        new(42, "PCT", "Pictomancer", new GaugePartDef[]
        {
            new("palette", "Palette", 6, new[] { C(0.95f, 0.55f, 0.80f) }, new[] { "Palette" }, Half),
            new("paint", "Paint", 6, new[] { C(0.55f, 0.80f, 1f), C(0.85f, 0.35f, 0.95f) }, new[] { "White Paint", "Black Paint" }),
            new("canvas", "Motifs and portraits", 6, new[] { C(1f, 0.70f, 0.80f), C(1f, 0.65f, 0.30f), C(0.50f, 0.80f, 1f), C(1f, 0.90f, 0.50f), C(0.70f, 0.90f, 0.70f) }, new[] { "Creature", "Weapon", "Landscape", "Moogle portrait", "Madeen portrait" })
        }, new[] { "JobHudRPM0", "JobHudRPM1" }, new GaugePartSnapshot[]
        {
            new("palette", GaugePartKind.Bar, 60, 100, Text: "60"),
            new("paint", GaugePartKind.Slots, 0, 5, SlotColors: new[] { 0, 0, 1, -1, -1 }, Highlights: 7),
            new("canvas", GaugePartKind.Slots, 0, 5, SlotColors: new[] { 0, -1, 2, -1, -1 })
        }),
    };

    public static readonly IReadOnlyDictionary<uint, ExtraGaugeDef> ByJob = All.ToDictionary(def => def.JobId);

    /// <summary>The abbreviation of the job each window of the game belongs to (the windows that are hidden when the gauge of the job is on).</summary>
    public static readonly IReadOnlyDictionary<string, string> JobOfWindow = All
        .SelectMany(def => def.NativeWindows.Select(window => (window, def.Abbr)))
        .ToDictionary(pair => pair.window, pair => pair.Abbr);

    public static readonly string[] NativeWindows = JobOfWindow.Keys.ToArray();
}
