using System;
using System.Numerics;
using NahjaUI.Core.Layout;
using NahjaUI.Core.Ui;
using NahjaUI.Modules.HudBars;

namespace NahjaUI.Modules.JobGauges;

/// <summary>The settings of every job gauge (White Mage, Warrior and Paladin for now).</summary>
[Serializable]
public class JobGaugesSettings
{
    /// <summary>The pips of every combo (Paladin, Warrior, Reaper) fill from the right side, so the first step is the one on the right (for a hotbar whose first key is the rightmost one).</summary>
    public bool ComboFromRight { get; set; }

    public WhiteMageGaugeSettings WhiteMage { get; set; } = new();

    public WarriorGaugeSettings Warrior { get; set; } = new();

    public PaladinGaugeSettings Paladin { get; set; } = new();

    /// <summary>The combo pips of the Reaper (the rest of its gauge is the generic one, see Extra).</summary>
    public ReaperGaugeSettings Reaper { get; set; } = new();

    /// <summary>The combo pips of the Dragoon (the rest of its gauge is the generic one, see Extra).</summary>
    public DragoonGaugeSettings Dragoon { get; set; } = new();

    /// <summary>The combo pips of the Ninja (the rest of its gauge is the generic one, see Extra).</summary>
    public NinjaGaugeSettings Ninja { get; set; } = new();

    public DarkKnightGaugeSettings DarkKnight { get; set; } = new();

    public GunbreakerGaugeSettings Gunbreaker { get; set; } = new();

    public RedMageGaugeSettings RedMage { get; set; } = new();

    public ScholarGaugeSettings Scholar { get; set; } = new();

    /// <summary>The MP bar of the Summoner (the rest of its gauge is the generic one, see Extra).</summary>
    public SummonerGaugeSettings Summoner { get; set; } = new();

    public AstrologianGaugeSettings Astrologian { get; set; } = new();

    public SageGaugeSettings Sage { get; set; } = new();

    /// <summary>The Thunderhead aura of the Black Mage (the rest of its gauge is the generic one, see Extra).</summary>
    public BlackMageAuraSettings BlackMage { get; set; } = new();

    /// <summary>The auras of the Summoner (Enkindle and Astral Flow, in all their forms; the rest of its gauge is the generic one, see Extra).</summary>
    public SummonerAuraSettings SummonerAura { get; set; } = new();

    /// <summary>The Sacred Sight aura of the White Mage.</summary>
    public WhiteMageAuraSettings WhiteMageAura { get; set; } = new();

    /// <summary>The Hawk's Eye aura of the Bard (the rest of its gauge is the generic one, see Extra).</summary>
    public BardAuraSettings BardAura { get; set; } = new();

    /// <summary>The Threefold Fan Dance and Fourfold Fan Dance auras of the Dancer (the rest of its gauge is the generic one, see Extra).</summary>
    public DancerAuraSettings Dancer { get; set; } = new();

    /// <summary>The jobs that use the generic gauge (melee, physical ranged and casters), by abbreviation.</summary>
    public ExtraGaugesSettings Extra { get; set; } = new();

    public LimitBreakGaugeSettings LimitBreak { get; set; } = new();

    /// <summary>The Limit Break gauge of PvP: its own bar, with its own position and look.</summary>
    public LimitBreakGaugeSettings LimitBreakPvp { get; set; } = new();

    public FrontlineGaugeSettings Frontline { get; set; } = new();
}

/// <summary>
/// The White Mage gauge: up to three lilies (one more every 20 seconds) and up to three blood lilies
/// (earned by healing with lilies, spent on Afflatus Misery). Position and size of each row belong to the layout system.
/// </summary>
[Serializable]
public class WhiteMageGaugeSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>Color the MP bar while there is less than 2400 MP (what Raise costs): there is not enough to raise someone.</summary>
    public bool ColorMpBar { get; set; } = true;

    /// <summary>The same red as the MP bar of the Dark Knight and the Red Mage.</summary>
    public Vector4 MpLowColor { get; set; } = GlobalColors.DefaultMpLow;

    /// <summary>PvP: color the MP bar while there is less than 2000 MP: Recuperate and Purify cannot be cast.</summary>
    public bool ColorMpBarPvp { get; set; } = true;

    public Vector4 MpLowColorPvp { get; set; } = GlobalColors.DefaultMpLow;

    public bool ShowBloodLilies { get; set; } = true;

    /// <summary>How the blood lilies are shown: a number on the lilies (the default), their own row of pips, or both.</summary>
    public WhiteMageBloodMode BloodLilyMode { get; set; } = WhiteMageBloodMode.Number;

    /// <summary>The number of blood lilies is not written while there are none.</summary>
    public bool HideBloodZero { get; set; } = true;

    /// <summary>The number of blood lilies written on the lilies: place, offsets, size, font and color.</summary>
    public FrameTextSettings BloodText { get; set; } = new() { Anchor = AnchorPoint.Left, OffsetX = 6, TextSize = 9 };

    /// <summary>The number of blood lilies changes colour when they are at their maximum (on by default), as the Rattling Coil of the Viper (yellow by default).</summary>
    public bool ColorBloodNumberAtMax { get; set; } = true;

    public Vector4 BloodNumberMaxColor { get; set; } = ExtraPartSettings.DefaultMaxColor;

    /// <summary>The lilies change colour when there are three (the next one would be wasted).</summary>
    public bool ColorFullLilies { get; set; } = true;

    public Vector4 LilyFullColor { get; set; } = new(0.72f, 0.48f, 1f, 1f);

    /// <summary>The lilies change colour when the three blood lilies are there (Afflatus Misery can be used). It goes before the colour of the three lilies.</summary>
    public bool ColorLiliesWhenBloodFull { get; set; } = true;

    public Vector4 LilyBloodFullColor { get; set; } = new(0.95f, 0.30f, 0.30f, 1f);

    /// <summary>The seconds until the next lily, written on the lily that is filling up.</summary>
    public bool ShowTimer { get; set; }

    /// <summary>Space between pips for the rows that have no value of their own (configs saved before each row had its own). Not shown in the editor.</summary>
    public int GapPx { get; set; } = 3;

    /// <summary>Space between the lilies, in pixels. Null until the user chooses one (then the old shared value is used).</summary>
    public int? LilyGapPx { get; set; }

    /// <summary>Space between the blood lilies, in pixels. Null until the user chooses one (then the old shared value is used).</summary>
    public int? BloodLilyGapPx { get; set; }

    /// <summary>The number or timer on the gauge: place on the bar, offsets, size, font and color (same controls as every other text).</summary>
    public FrameTextSettings Text { get; set; } = new() { Anchor = AnchorPoint.Center, TextSize = 8 };

    public Vector4 LilyColor { get; set; } = new(0.62f, 0.86f, 1f, 1f);

    public Vector4 BloodLilyColor { get; set; } = new(0.95f, 0.35f, 0.55f, 1f);

    private Vector4 backgroundColorValue = NahjaUI.Core.Ui.Theme.BarBackground;
    public bool CustomBackground { get; set; }

    // The background color of Appearance, unless "Custom" is on. What is saved is the color in use.
    public Vector4 BackgroundColor
    {
        get => CustomBackground ? backgroundColorValue : NahjaUI.Core.Ui.GlobalColors.Current.Background;
        set => backgroundColorValue = value;
    }

    private Vector4 borderColorValue = NahjaUI.Core.Ui.Theme.BarBorder;
    public bool CustomBorder { get; set; }

    // The border color of Appearance, unless "Custom" is on. What is saved is the color in use.
    public Vector4 BorderColor
    {
        get => CustomBorder ? borderColorValue : NahjaUI.Core.Ui.GlobalColors.Current.Border;
        set => borderColorValue = value;
    }
}

/// <summary>
/// A gauge that is one bar from 0 to 100 with a spender at 50 (Warrior's Beast Gauge, Paladin's Oath Gauge). The mark at
/// the halfway point is where one spender can be used. Position and size belong to the layout system.
/// </summary>
[Serializable]
public class BarGaugeSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>Write the number (0 to 100) on the bar.</summary>
    public bool ShowNumber { get; set; } = true;

    /// <summary>Draw a thin mark at 50, where one spender can be used.</summary>
    public bool ShowThreshold { get; set; } = true;

    /// <summary>Change colour while there is enough gauge (50 or more) for a spender.</summary>
    public bool HighlightWhenReady { get; set; } = true;



    /// <summary>The number or timer on the gauge: place on the bar, offsets, size, font and color (same controls as every other text).</summary>
    public FrameTextSettings Text { get; set; } = new() { Anchor = AnchorPoint.Center, TextSize = 9 };

    public Vector4 BarColor { get; set; } = new(0.85f, 0.25f, 0.22f, 1f);

    public Vector4 ReadyColor { get; set; } = new(1f, 0.62f, 0.20f, 1f);

    private Vector4 backgroundColorValue = NahjaUI.Core.Ui.Theme.BarBackground;
    public bool CustomBackground { get; set; }

    // The background color of Appearance, unless "Custom" is on. What is saved is the color in use.
    public Vector4 BackgroundColor
    {
        get => CustomBackground ? backgroundColorValue : NahjaUI.Core.Ui.GlobalColors.Current.Background;
        set => backgroundColorValue = value;
    }

    private Vector4 borderColorValue = NahjaUI.Core.Ui.Theme.BarBorder;
    public bool CustomBorder { get; set; }

    // The border color of Appearance, unless "Custom" is on. What is saved is the color in use.
    public Vector4 BorderColor
    {
        get => CustomBorder ? borderColorValue : NahjaUI.Core.Ui.GlobalColors.Current.Border;
        set => borderColorValue = value;
    }

    public Vector4 ThresholdColor { get; set; } = new(0f, 0f, 0f, 0.9f);
}

/// <summary>
/// The Warrior gauge: the Beast Gauge (Fell Cleave and Decimation cost 50), the glow of the gauge while Nascent Chaos is on, the Inner Release
/// pips and the auras of Primal Rend, Primal Ruination and Primal Wrath.
/// </summary>
[Serializable]
public class WarriorGaugeSettings : BarGaugeSettings
{
    // Orange while there is not enough gauge for a spender and red when there is (the same order as the auras: orange comes before red).
    public WarriorGaugeSettings()
    {
        BarColor = new Vector4(1f, 0.62f, 0.20f, 1f);
        ReadyColor = new Vector4(0.85f, 0.25f, 0.22f, 1f);
    }

    /// <summary>Flash the fill of the Beast Gauge to another color and back while Nascent Chaos is on (the next Fell Cleave is Inner Chaos).</summary>
    public bool ShowNascentChaosFlash { get; set; } = true;

    public Vector4 NascentChaosFlashColor { get; set; } = new(1f, 1f, 1f, 1f);

    /// <summary>The seconds left of Nascent Chaos, written on the Beast Gauge while it is on (place, offsets, size, font and color of its own).</summary>
    public bool ShowNascentChaosSeconds { get; set; } = true;

    public FrameTextSettings NascentChaosText { get; set; } = new() { Anchor = AnchorPoint.Right, OffsetX = -6, TextSize = 9 };

    /// <summary>Inner Release: three pips (one for each stack), the number of stacks written on its row, or both.</summary>
    public bool ShowInnerRelease { get; set; } = true;

    public WarriorReleaseMode InnerReleaseMode { get; set; } = WarriorReleaseMode.Pips;

    /// <summary>The number of stacks is not written while there are none.</summary>
    public bool HideInnerReleaseZero { get; set; } = true;

    public FrameTextSettings InnerReleaseText { get; set; } = new() { Anchor = AnchorPoint.Left, OffsetX = 6, TextSize = 9 };

    public int InnerReleaseGapPx { get; set; } = 2;

    public Vector4 InnerReleaseColor { get; set; } = new(0.92f, 0.25f, 0.18f, 1f);

    /// <summary>The wings on both sides of the character while Primal Rend can be used.</summary>
    public bool ShowRendAura { get; set; } = true;

    public float RendAuraOpacity { get; set; } = 1f;

    /// <summary>The wings on both sides of the character while Primal Ruination can be used (it never comes together with Primal Rend, but each one has its own place).</summary>
    public bool ShowRuinationAura { get; set; } = true;

    public float RuinationAuraOpacity { get; set; } = 1f;

    /// <summary>The arch above the character while Wrathful is on (Primal Wrath can be used).</summary>
    public bool ShowWrathAura { get; set; } = true;

    public float WrathAuraOpacity { get; set; } = 1f;

    /// <summary>The steps of the combo you are in: three pips after Heavy Swing, two after Overpower. The steps used are lit.</summary>
    public bool ShowCombo { get; set; } = true;

    /// <summary>Show the empty pips while there is no combo (the branch is not known until the first hit).</summary>
    public bool ShowComboOutline { get; set; }

    public int ComboGapPx { get; set; } = 2;

    /// <summary>The color of every pip of the single-target combo (Heavy Swing, Maim, Storm's Path or Storm's Eye).</summary>
    public Vector4 ComboColor { get; set; } = new(0.30f, 0.60f, 0.88f, 1f);

    /// <summary>The color of the pips of the area combo (Overpower, Mythril Tempest).</summary>
    public Vector4 AoeColor { get; set; } = new(0.90f, 0.38f, 0.28f, 1f);
}

/// <summary>The aura of the White Mage: two flame arcs at both sides of the character while Sacred Sight is on (Glare IV x3 after Presence of Mind). Its sigils are the stacks left. No timer.</summary>
[Serializable]
public class WhiteMageAuraSettings
{
    public bool ShowSacredSightAura { get; set; } = true;

    public float SacredSightAuraOpacity { get; set; } = 1f;

    /// <summary>The arch of mist above the character while Freecure is on (the next Cure II costs no MP). No timer.</summary>
    public bool ShowFreeCureAura { get; set; } = true;

    public float FreeCureAuraOpacity { get; set; } = 1f;

    /// <summary>The arch above the character while Divine Grace is on (Temperance grants it for 30 seconds: Divine Caress can follow). It works as a timer.</summary>
    public bool ShowDivineGraceAura { get; set; } = true;

    public float DivineGraceAuraOpacity { get; set; } = 1f;
}

/// <summary>The auras of the Dancer procs. Threefold Fan Dance (Fan Dance III) is two green feather arcs at both sides of the character; Fourfold Fan Dance (Fan Dance IV) is one blue arch of wings above it. No timer.</summary>
[Serializable]
public class DancerAuraSettings
{
    public bool ShowThreefoldAura { get; set; } = true;

    public float ThreefoldAuraOpacity { get; set; } = 1f;

    public bool ShowFourfoldAura { get; set; } = true;

    public float FourfoldAuraOpacity { get; set; } = 1f;

    /// <summary>The arch of Last Dance Ready (30 seconds, from Standard Finish or Finishing Move): the part in color is the time left.</summary>
    public bool ShowLastDanceAura { get; set; } = true;

    public float LastDanceAuraOpacity { get; set; } = 1f;
}

/// <summary>The auras of the Bard: an arch of feathers above the character while Hawk's Eye is on (30 seconds) and an arch of arrows in the same place while Barrage is on (10 seconds). The part in color is the time left.</summary>
[Serializable]
public class BardAuraSettings
{
    public bool ShowHawksEyeAura { get; set; } = true;

    public float HawksEyeAuraOpacity { get; set; } = 1f;

    public bool ShowBarrageAura { get; set; } = true;

    /// <summary>The two green arcs at both sides of the character while Resonant Arrow Ready is on (30 seconds). The part in color is the time left.</summary>
    public bool ShowResonantArrowAura { get; set; } = true;

    /// <summary>The two violet arcs at both sides of the character while Blast Arrow Ready is on (10 seconds). The part in color is the time left.</summary>
    public bool ShowBlastArrowAura { get; set; } = true;

    /// <summary>The two golden arcs with musical notes at both sides of the character while Radiant Encore Ready is on (30 seconds). The part in color is the time left.</summary>
    public bool ShowRadiantEncoreAura { get; set; } = true;
}

/// <summary>
/// The auras of the Summoner. Enkindle (top, an arch above the character) and Astral Flow (the first lateral, a pair of arcs) change with what is summoned: the form
/// that the game gives the button is the aura. Deathflare, Rekindle and Sunflare (Astral Flow in the trance) and the three Enkindle have the time of the demi-summon;
/// the ones of the primals (Crimson Cyclone, Crimson Strike, Mountain Buster, Slipstream) are on while the button has that form.
/// </summary>
[Serializable]
public class SummonerAuraSettings
{
    public bool ShowEnkindleBahamutAura { get; set; } = true;

    public bool ShowEnkindlePhoenixAura { get; set; } = true;

    public bool ShowEnkindleSolarBahamutAura { get; set; } = true;

    public float EnkindleAuraOpacity { get; set; } = 1f;

    public bool ShowDeathflareAura { get; set; } = true;

    public bool ShowRekindleAura { get; set; } = true;

    public bool ShowSunflareAura { get; set; } = true;

    public bool ShowCrimsonCycloneAura { get; set; } = true;

    public bool ShowCrimsonStrikeAura { get; set; } = true;

    public bool ShowMountainBusterAura { get; set; } = true;

    public bool ShowSlipstreamAura { get; set; } = true;

    public float AstralFlowAuraOpacity { get; set; } = 1f;

    public bool ShowRuinIVAura { get; set; } = true;

    public float RuinIVAuraOpacity { get; set; } = 1f;

    public bool ShowSearingFlashAura { get; set; } = true;

    public float SearingFlashAuraOpacity { get; set; } = 1f;

    public bool AnyEnkindle => ShowEnkindleBahamutAura || ShowEnkindlePhoenixAura || ShowEnkindleSolarBahamutAura;

    public bool AnyAstralFlow => ShowDeathflareAura || ShowRekindleAura || ShowSunflareAura || ShowCrimsonCycloneAura || ShowCrimsonStrikeAura || ShowMountainBusterAura || ShowSlipstreamAura;

    public void SetAll(bool on)
    {
        ShowEnkindleBahamutAura = ShowEnkindlePhoenixAura = ShowEnkindleSolarBahamutAura = on;
        ShowDeathflareAura = ShowRekindleAura = ShowSunflareAura = on;
        ShowCrimsonCycloneAura = ShowCrimsonStrikeAura = ShowMountainBusterAura = ShowSlipstreamAura = on;
        ShowRuinIVAura = ShowSearingFlashAura = on;
    }
}

/// <summary>The aura of the Black Mage: an arch above the character while Thunderhead is on (the next Thunder is instant). It has no timer: it is there or it is not.</summary>
[Serializable]
public class BlackMageAuraSettings
{
    public bool ShowThunderheadAura { get; set; } = true;

    public float ThunderheadAuraOpacity { get; set; } = 1f;

    /// <summary>The two fire arcs at both sides of the character while Firestarter is on (the next Fire III is instant and free). 30 s timer.</summary>
    public bool ShowFirestarterAura { get; set; } = true;

    public float FirestarterAuraOpacity { get; set; } = 1f;

    /// <summary>The two arcs of ember and frost at both sides of the character (hung from Firestarter) while the Paradox marker of the gauge is on (Paradox can be cast). No timer.</summary>
    public bool ShowParadoxAura { get; set; } = true;

    public float ParadoxAuraOpacity { get; set; } = 1f;

    /// <summary>
    /// The MP bar changes color while in Astral Fire, from the highest cost to the lowest: yellow when the MP no longer reaches for Fire II / High Fire II (the area filler is over),
    /// orange when it no longer reaches for Fire (the finisher is next) and red when it no longer reaches for Flare either (ice is next). Read from the cost that the game gives.
    /// </summary>
    public bool ColorMpBar { get; set; } = true;

    /// <summary>Not enough for Fire (orange). It was yellow until the colors of the three states were put in order of cost (see Plugin.SwapBlackMageMpColors).</summary>
    public Vector4 MpWarningColor { get; set; } = new(0.97f, 0.52f, 0.18f, 1f);

    public Vector4 MpEmptyColor { get; set; } = GlobalColors.DefaultMpLow;

    /// <summary>Not enough for Fire II / High Fire II (yellow).</summary>
    public Vector4 MpAreaColor { get; set; } = new(0.98f, 0.75f, 0.20f, 1f);

    /// <summary>The colors of Fire and Fire II were swapped once (Fire was yellow and Fire II orange; see Plugin.SwapBlackMageMpColors).</summary>
    public bool MpColorsSwapped { get; set; }
}

/// <summary>
/// The combo pips of the Dragoon: up to five for the single-target combo (True Thrust, Vorpal Thrust or Disembowel, Full Thrust or Chaos Thrust, Fang and Claw or Wheeling Thrust, Drakesbane)
/// and three for the area combo (Doom Spike, Sonic Thrust, Coerthan Torment). The steps used are lit, the rest stay as background.
/// </summary>
[Serializable]
public class DragoonGaugeSettings
{
    public bool ShowCombo { get; set; } = true;

    /// <summary>Show the empty pips while there is no combo (the branch is not known until the first hit).</summary>
    public bool ShowComboOutline { get; set; } = true;

    public int ComboGapPx { get; set; } = 3;

    /// <summary>The color of the pips of the single-target combo: the cyan of the Blood of the Dragon bar in the game's simple gauge.</summary>
    public Vector4 ComboPipColor { get; set; } = new(0.28f, 0.74f, 0.91f, 1f);

    /// <summary>The color of the pips of the Disembowel line (Disembowel or Spiral Blow, Chaos Thrust or Chaotic Spring, Wheeling Thrust), from its second step on: a green-teal next to the cyan of the Vorpal Thrust line.</summary>
    public Vector4 DisembowelColor { get; set; } = new(0.33f, 0.88f, 0.60f, 1f);

    /// <summary>The color of the pips of the area combo: an indigo, so it is not mistaken for the cyan combo, the red of Life of the Dragon or the pink of Firstminds' Focus.</summary>
    public Vector4 AoeColor { get; set; } = new(0.47f, 0.40f, 0.96f, 1f);

    /// <summary>The two arcs at the sides of the character while Nastrond Ready is on (30 seconds after Geirskogul): Nastrond can be used once. The part in color is the time left.</summary>
    public bool ShowNastrondAura { get; set; } = true;

    public float NastrondAuraOpacity { get; set; } = 1f;

    /// <summary>The two arcs, hung from the ones of Nastrond, while Stardiver can be used (Life of the Dragon is on and its cooldown is ready). The part in color is the time left of Life of the Dragon.</summary>
    public bool ShowStardiverAura { get; set; } = true;

    public float StardiverAuraOpacity { get; set; } = 1f;

    /// <summary>The same arcs as Stardiver (they never coincide) while Starcross Ready is on (20 seconds after Stardiver): Starcross can be used.</summary>
    public bool ShowStarcrossAura { get; set; } = true;

    public float StarcrossAuraOpacity { get; set; } = 1f;

    /// <summary>An arch above the character while Dragon's Flight is on (30 seconds after Dragonfire Dive): Rise of the Dragon can be used once.</summary>
    public bool ShowRiseOfTheDragonAura { get; set; } = true;

    public float RiseOfTheDragonAuraOpacity { get; set; } = 1f;

    /// <summary>An arch hung above the one of Rise of the Dragon while Dive Ready is on (15 seconds after Jump or High Jump): Mirage Dive can be used once.</summary>
    public bool ShowMirageDiveAura { get; set; } = true;

    public float MirageDiveAuraOpacity { get; set; } = 1f;
}

/// <summary>
/// The combo pips of the Ninja: three for the single-target combo (Spinning Edge, Gust Slash, Aeolian Edge or Armor Crush) and two for the area combo (Death Blossom, Hakke Mujinsatsu).
/// The steps used are lit, the rest stay as background.
/// </summary>
[Serializable]
public class NinjaGaugeSettings
{
    public bool ShowCombo { get; set; } = true;

    /// <summary>Show the empty pips while there is no combo (the branch is not known until the first hit).</summary>
    public bool ShowComboOutline { get; set; } = true;

    public int ComboGapPx { get; set; } = 3;

    /// <summary>The color of the pips of the single-target combo: the gold of the frame of the game's gauges (the Ninki and Kazematoi bars are violet and red, so the combo stays apart).</summary>
    public Vector4 ComboPipColor { get; set; } = new(0.82f, 0.69f, 0.44f, 1f);

    /// <summary>The color of the pips of the area combo: an ice blue, from the ice of the Suiton and Huton jutsu; it is not mistaken for the gold combo or for the violet and red bars.</summary>
    public Vector4 AoeColor { get; set; } = new(0.44f, 0.72f, 0.91f, 1f);

    /// <summary>The two arcs at the sides of the character while Raiju Ready is on (Lv. 90): one knot of light for each stack (3, 2 or 1) that can be spent on Forked Raiju or Fleeting Raiju.</summary>
    public bool ShowRaijuAura { get; set; } = true;

    public float RaijuAuraOpacity { get; set; } = 1f;

    /// <summary>The two arcs, hung from the ones of Raiju, while Phantom Kamaitachi Ready is on (Lv. 82, 30 seconds after Bunshin): Phantom Kamaitachi can be used once.</summary>
    public bool ShowPhantomKamaitachiAura { get; set; } = true;

    public float PhantomKamaitachiAuraOpacity { get; set; } = 1f;

    /// <summary>An arch above the character while Tenri Jindo Ready is on (Lv. 100, after Ten Chi Jin): Tenri Jindo can be used once.</summary>
    public bool ShowTenriJindoAura { get; set; } = true;

    public float TenriJindoAuraOpacity { get; set; } = 1f;

    /// <summary>An arch hung above the one of Tenri Jindo while Shadow Walker is on (after Suiton): what needs Hidden (Kunai's Bane) can be used.</summary>
    public bool ShowShadowWalkerAura { get; set; } = true;

    public float ShadowWalkerAuraOpacity { get; set; } = 1f;
}

/// <summary>The combo pips of the Reaper, like the Paladin's: three pips after Slice, two after Spinning Scythe. The steps used are lit, the rest stay as background.</summary>
[Serializable]
public class ReaperGaugeSettings
{
    public bool ShowCombo { get; set; } = true;

    /// <summary>Show the empty pips while there is no combo (the branch is not known until the first hit).</summary>
    public bool ShowComboOutline { get; set; } = true;

    public int ComboGapPx { get; set; } = 3;

    /// <summary>The color of the three pips of the single target combo (gold: the Reaper's icons are all teal, green and pink, so this one stays apart).</summary>
    public Vector4 ComboColor { get; set; } = new(1f, 0.78f, 0.25f, 1f);

    /// <summary>The color of the two pips of the area combo (green, like the icons of Spinning Scythe and Nightmare Scythe).</summary>
    public Vector4 AoeColor { get; set; } = new(0.25f, 0.85f, 0.35f, 1f);

    /// <summary>The color of the two pips while Soul Reaver or Executioner is on (the next button is Gibbet, Gallows or Guillotine, not the combo). Teal, like the icons of Gibbet and Gallows.</summary>
    public Vector4 ReaverColor { get; set; } = new(0.18f, 0.75f, 0.72f, 1f);

    /// <summary>The color of the two pips while Enshrouded (the next button is Void Reaping or Cross Reaping). Pink magenta, like their icons and the Void Shroud.</summary>
    public Vector4 EnshroudColor { get; set; } = new(0.95f, 0.25f, 0.65f, 1f);

    /// <summary>
    /// The arch above the character while Enhanced Harpe is on (Hell's Ingress and Hell's Egress give it; 10 seconds): the next Harpe is instant. The part in color is the time left.
    /// Off by default: it is not relevant enough to ask for the eyes of the player.
    /// </summary>
    public bool ShowEnhancedHarpeAura { get; set; } = false;

    /// <summary>The opacity of every aura of the Reaper (the arch of Harpe and the side ones).</summary>
    public float EnhancedHarpeAuraOpacity { get; set; } = 1f;

    /// <summary>
    /// The side aura of Plentiful Harvest (the ability): Immortal Sacrifice is on and Bloodsown Circle is not (30 seconds, the life of Immortal Sacrifice). Outer lane.
    /// </summary>
    public bool ShowPlentifulHarvestAura { get; set; } = true;

    /// <summary>
    /// The side aura of Enshroud (the ability), tracked with Ideal Host, the buff that Plentiful Harvest gives (30 seconds): the next Enshroud costs no Shroud. Inner lane.
    /// The name of the setting is the old one, kept so the saved profiles keep their choice.
    /// </summary>
    public bool ShowIdealHostAura { get; set; } = true;

    /// <summary>
    /// The side aura of Sacrificium (the ability), tracked with Oblatio, the buff that Enshroud gives from level 92 (30 seconds). Inner lane.
    /// </summary>
    public bool ShowSacrificiumAura { get; set; } = true;

    /// <summary>
    /// The side aura of Perfectio (the ability), tracked with Perfectio Parata (30 seconds): Communio gives it if Perfectio Occulta, the hidden buff of Plentiful Harvest, is on.
    /// Inner lane. The name of the setting is the old one, kept so the saved profiles keep their choice.
    /// </summary>
    public bool ShowPerfectioParataAura { get; set; } = true;
}

/// <summary>The Paladin gauge: the Oath Gauge. Holy Sheltron and Intervention cost 50.</summary>
[Serializable]
public class PaladinGaugeSettings : BarGaugeSettings
{
    public PaladinGaugeSettings()
    {
        BarColor = new Vector4(0.30f, 0.52f, 0.95f, 1f);
        ReadyColor = new Vector4(0.72f, 0.86f, 1f, 1f);
    }

    /// <summary>The steps of the combo you are in: three pips after Fast Blade, two after Total Eclipse. The last pip pulses: it is the finisher.</summary>
    public bool ShowCombo { get; set; } = true;

    /// <summary>Show the empty pips while there is no combo (the branch is not known until the first hit).</summary>
    public bool ShowComboOutline { get; set; } = true;

    public int ComboGapPx { get; set; } = 3;

    /// <summary>The color of the pips of the single-target combo (Fast Blade, Riot Blade, Royal Authority): one color for all of them, between the ones of the three icons (indigo and silver).</summary>
    public Vector4 ComboPipColor { get; set; } = new(0.50f, 0.52f, 0.90f, 1f);

    /// <summary>The color of the pips of the area combo (Total Eclipse, Prominence), taken from the icon of Total Eclipse.</summary>
    public Vector4 AoeColor { get; set; } = new(0.16f, 0.66f, 0.78f, 1f);

    /// <summary>The arch above the character while Goring Blade Ready is on (30 seconds after Fight or Flight). The part in color is the time left.</summary>
    public bool ShowGoringBladeAura { get; set; } = true;

    public float GoringBladeAuraOpacity { get; set; } = 1f;

    /// <summary>The arch above the character while Divine Might is on (the next Holy Spirit or Holy Circle is instant and stronger). 30 seconds.</summary>
    public bool ShowDivineMightAura { get; set; } = true;

    public float DivineMightAuraOpacity { get; set; } = 1f;

    /// <summary>The two arcs at the sides of the character while Atonement Ready, Supplication Ready or Sepulchre Ready is on (30 seconds each, one aura for the whole combo).</summary>
    public bool ShowAtonementAura { get; set; } = true;

    public float AtonementAuraOpacity { get; set; } = 1f;

    /// <summary>The two arcs at the sides of the character along the Confiteor combo (Confiteor Ready, Blade of Faith, Blade of Truth and Blade of Valor, one aura) and with Blade of Honor Ready (another aura), 30 seconds each.</summary>
    public bool ShowConfiteorAura { get; set; } = true;

    public float ConfiteorAuraOpacity { get; set; } = 1f;
}

/// <summary>
/// The Dark Knight gauge: Blood (a bar like the Warrior's, Bloodspiller and Living Shadow cost 50) and, under it, the Darkside time
/// left (a bar that empties, 60 seconds at most). While Dark Arts is active the Darkside bar gets a frame.
/// </summary>
[Serializable]
public class DarkKnightGaugeSettings : BarGaugeSettings
{
    public DarkKnightGaugeSettings()
    {
        BarColor = new Vector4(0.72f, 0.14f, 0.34f, 1f);
        ReadyColor = new Vector4(1f, 0.42f, 0.55f, 1f);
    }

    /// <summary>The steps of the combo you are in: three pips after Hard Slash, two after Unleash.</summary>
    public bool ShowCombo { get; set; } = true;

    /// <summary>Show the empty pips while there is no combo (the branch is not known until the first hit).</summary>
    public bool ShowComboOutline { get; set; } = true;

    public int ComboGapPx { get; set; } = 3;

    /// <summary>The color of the pips of the single-target combo (Hard Slash, Syphon Strike, Souleater): the magenta of the Darkside bar in the game's simple gauge.</summary>
    public Vector4 ComboPipColor { get; set; } = new(0.69f, 0.17f, 0.59f, 1f);

    /// <summary>The color of the pips of the area combo (Unleash, Stalwart Soul): the violet of the Blood Gauge in the game's simple gauge, a little bluer so it is not mistaken for the Darkside bar.</summary>
    public Vector4 AoeColor { get; set; } = new(0.44f, 0.28f, 1f, 1f);

    /// <summary>The two arcs at the sides of the character while Delirium is on (three stacks, 15 seconds): Scarlet Delirium, Comeuppance, Torcleaver or Impalement. The lit orbs are the stacks left; the part in color is the time left.</summary>
    public bool ShowDeliriumAura { get; set; } = true;

    public float DeliriumAuraOpacity { get; set; } = 1f;

    /// <summary>The two arcs, hung from the ones of Delirium, at the sides of the character while Scorn is on (30 seconds after Living Shadow): Disesteem can be used. The part in color is the time left.</summary>
    public bool ShowDisesteemAura { get; set; } = true;

    public float DisesteemAuraOpacity { get; set; } = 1f;

    /// <summary>The arch, hung above the one of Dark Arts, while Salted Earth is on and Salt and Darkness is ready (the game makes the button glow). The part in color is the time of Salted Earth.</summary>
    public bool ShowSaltAndDarknessAura { get; set; } = true;

    public float SaltAndDarknessAuraOpacity { get; set; } = 1f;

    /// <summary>The arch above the character while Dark Arts is on (Edge of Shadow and Flood of Shadow cost no MP). The drawing is the one of the status, not of one of the two abilities.</summary>
    public bool ShowDarkArtsAura { get; set; } = true;

    public float DarkArtsAuraOpacity { get; set; } = 1f;

    /// <summary>Marks on the MP bar every 3000 MP: everything that costs MP for the Dark Knight (Edge of Shadow, Flood of Shadow, The Blackest Night) costs exactly 3000.</summary>
    public bool ShowMpMarks { get; set; } = true;

    /// <summary>Color the MP bar while there is less than 3000 MP and no Dark Arts (nothing that costs MP can be used).</summary>
    public bool ColorMpBar { get; set; } = true;

    public Vector4 MpLowColor { get; set; } = GlobalColors.DefaultMpLow;

    /// <summary>Color the MP bar from 9000 MP up (the maximum is 10000): the MP is about to cap, so spend it.</summary>
    public bool ColorMpOvercap { get; set; } = true;

    public Vector4 MpOvercapColor { get; set; } = GlobalColors.DefaultMpCap;

    /// <summary>Show the Darkside time bar. Off by default: the Darkside is an upkeep, and an upkeep is a quiet tracker in the Rotation row (like Surging Tempest).</summary>
    public bool ShowDarksideBar { get; set; } = false;

    /// <summary>Write the seconds left on the Darkside bar.</summary>
    public bool ShowDarksideSeconds { get; set; } = true;

    /// <summary>Write the seconds left of Living Shadow on the Darkside bar (the game shows them next to its Darkside gauge).</summary>
    public bool ShowLivingShadow { get; set; } = true;

    /// <summary>The Living Shadow seconds: placed on the right of the Darkside bar by default.</summary>
    public FrameTextSettings LivingShadowText { get; set; } = new() { Anchor = AnchorPoint.Right, OffsetX = -6, TextSize = 9, CustomColor = true, Color = new Vector4(0.90f, 0.55f, 1f, 1f) };

    /// <summary>The seconds of Darkside on its bar: its own place, size, offsets and color (the number of the Blood bar is <c>Text</c>).</summary>
    public FrameTextSettings DarksideText { get; set; } = new() { Anchor = AnchorPoint.Center, TextSize = 9 };

    /// <summary>Frame the Darkside bar while Dark Arts is active.</summary>
    public bool ShowDarkArts { get; set; } = true;

    public Vector4 DarksideColor { get; set; } = new(0.55f, 0.32f, 0.88f, 1f);

    public Vector4 DarkArtsColor { get; set; } = new(0.90f, 0.55f, 1f, 1f);
}

/// <summary>The Gunbreaker gauge: the Cartridges, up to three pips side by side.</summary>
[Serializable]
public class GunbreakerGaugeSettings
{
    public bool Enabled { get; set; } = true;

    public int GapPx { get; set; } = 3;



    public Vector4 CartridgeColor { get; set; } = new(0.95f, 0.62f, 0.20f, 1f);

    private Vector4 backgroundColorValue = NahjaUI.Core.Ui.Theme.BarBackground;
    public bool CustomBackground { get; set; }

    // The background color of Appearance, unless "Custom" is on. What is saved is the color in use.
    public Vector4 BackgroundColor
    {
        get => CustomBackground ? backgroundColorValue : NahjaUI.Core.Ui.GlobalColors.Current.Background;
        set => backgroundColorValue = value;
    }

    private Vector4 borderColorValue = NahjaUI.Core.Ui.Theme.BarBorder;
    public bool CustomBorder { get; set; }

    // The border color of Appearance, unless "Custom" is on. What is saved is the color in use.
    public Vector4 BorderColor
    {
        get => CustomBorder ? borderColorValue : NahjaUI.Core.Ui.GlobalColors.Current.Border;
        set => borderColorValue = value;
    }
}

/// <summary>The MP bar of the Summoner: it turns red below 2400 MP, the cost of Resurrection.</summary>
[Serializable]
public class SummonerGaugeSettings
{
    public bool ColorMpBar { get; set; } = true;

    public Vector4 MpLowColor { get; set; } = GlobalColors.DefaultMpLow;
}

/// <summary>The Scholar gauge: the Aetherflow stacks (three pips) and the Faerie Gauge (a bar; while the Seraph is out it shows her time left).</summary>
[Serializable]
public class ScholarGaugeSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>Color the MP bar while there is less than 2400 MP (what Resurrection costs): there is not enough to raise someone.</summary>
    public bool ColorMpBar { get; set; } = true;

    public Vector4 MpLowColor { get; set; } = GlobalColors.DefaultMpLow;

    /// <summary>Write the Faerie Gauge value (or the seconds of the Seraph) on the bar.</summary>
    public bool ShowNumber { get; set; } = true;

    public int GapPx { get; set; } = 3;



    public FrameTextSettings Text { get; set; } = new() { Anchor = AnchorPoint.Center, TextSize = 9 };

    public Vector4 AetherflowColor { get; set; } = new(0.45f, 0.85f, 0.55f, 1f);

    public Vector4 FaerieColor { get; set; } = new(0.55f, 0.95f, 0.85f, 1f);

    public Vector4 SeraphColor { get; set; } = new(1f, 0.88f, 0.55f, 1f);

    private Vector4 backgroundColorValue = NahjaUI.Core.Ui.Theme.BarBackground;
    public bool CustomBackground { get; set; }

    // The background color of Appearance, unless "Custom" is on. What is saved is the color in use.
    public Vector4 BackgroundColor
    {
        get => CustomBackground ? backgroundColorValue : NahjaUI.Core.Ui.GlobalColors.Current.Background;
        set => backgroundColorValue = value;
    }

    private Vector4 borderColorValue = NahjaUI.Core.Ui.Theme.BarBorder;
    public bool CustomBorder { get; set; }

    // The border color of Appearance, unless "Custom" is on. What is saved is the color in use.
    public Vector4 BorderColor
    {
        get => CustomBorder ? borderColorValue : NahjaUI.Core.Ui.GlobalColors.Current.Border;
        set => borderColorValue = value;
    }
}

/// <summary>The Astrologian gauge: the three cards drawn (Astral or Umbral Draw) and the Crown card (Lord or Lady of Crowns).</summary>
[Serializable]
public class AstrologianGaugeSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>Color the MP bar while there is less than 2400 MP (what Ascend costs): there is not enough to raise someone.</summary>
    public bool ColorMpBar { get; set; } = true;

    public Vector4 MpLowColor { get; set; } = GlobalColors.DefaultMpLow;

    /// <summary>Show the Crown card (Lord or Lady of Crowns).</summary>
    public bool ShowCrown { get; set; } = true;

    public int GapPx { get; set; } = 3;



    public Vector4 AstralColor { get; set; } = NahjaUI.Core.Ui.Theme.Gold;

    public Vector4 UmbralColor { get; set; } = new(0.45f, 0.62f, 1f, 1f);

    public Vector4 LordColor { get; set; } = new(0.95f, 0.35f, 0.35f, 1f);

    public Vector4 LadyColor { get; set; } = new(0.50f, 0.95f, 0.60f, 1f);

    private Vector4 backgroundColorValue = NahjaUI.Core.Ui.Theme.BarBackground;
    public bool CustomBackground { get; set; }

    // The background color of Appearance, unless "Custom" is on. What is saved is the color in use.
    public Vector4 BackgroundColor
    {
        get => CustomBackground ? backgroundColorValue : NahjaUI.Core.Ui.GlobalColors.Current.Background;
        set => backgroundColorValue = value;
    }

    private Vector4 borderColorValue = NahjaUI.Core.Ui.Theme.BarBorder;
    public bool CustomBorder { get; set; }

    // The border color of Appearance, unless "Custom" is on. What is saved is the color in use.
    public Vector4 BorderColor
    {
        get => CustomBorder ? borderColorValue : NahjaUI.Core.Ui.GlobalColors.Current.Border;
        set => borderColorValue = value;
    }
}

/// <summary>The Sage gauge: the Addersgall stacks (one more every 20 seconds) and the Addersting stacks (earned by letting Addersgall overflow).</summary>
[Serializable]
public class SageGaugeSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>Color the MP bar while there is less than 2400 MP (what Egeiro costs): there is not enough to raise someone.</summary>
    public bool ColorMpBar { get; set; } = true;

    public Vector4 MpLowColor { get; set; } = GlobalColors.DefaultMpLow;

    public bool ShowAddersting { get; set; } = true;

    /// <summary>The seconds until the next Addersgall, written on the stack that is filling up.</summary>
    public bool ShowTimer { get; set; } = true;

    public int GapPx { get; set; } = 3;



    public FrameTextSettings Text { get; set; } = new() { Anchor = AnchorPoint.Center, TextSize = 9 };

    public Vector4 AddersgallColor { get; set; } = new(0.40f, 0.85f, 0.75f, 1f);

    public Vector4 AdderstingColor { get; set; } = new(0.85f, 0.35f, 0.55f, 1f);

    private Vector4 backgroundColorValue = NahjaUI.Core.Ui.Theme.BarBackground;
    public bool CustomBackground { get; set; }

    // The background color of Appearance, unless "Custom" is on. What is saved is the color in use.
    public Vector4 BackgroundColor
    {
        get => CustomBackground ? backgroundColorValue : NahjaUI.Core.Ui.GlobalColors.Current.Background;
        set => backgroundColorValue = value;
    }

    private Vector4 borderColorValue = NahjaUI.Core.Ui.Theme.BarBorder;
    public bool CustomBorder { get; set; }

    // The border color of Appearance, unless "Custom" is on. What is saved is the color in use.
    public Vector4 BorderColor
    {
        get => CustomBorder ? borderColorValue : NahjaUI.Core.Ui.GlobalColors.Current.Border;
        set => borderColorValue = value;
    }
}

/// <summary>
/// The Red Mage gauge: White Mana and Black Mana (two bars from 0 to 100) and the Mana Stacks (three pips).
/// The melee combo needs 50 of each. Position and size of each row belong to the layout system.
/// </summary>
[Serializable]
public class RedMageGaugeSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>Color the MP bar while there is less than 2400 MP (what Verraise costs): there is not enough to raise someone.</summary>
    public bool ColorMpBar { get; set; } = true;

    /// <summary>The same red as the Dark Knight's MP bar.</summary>
    public Vector4 MpLowColor { get; set; } = GlobalColors.DefaultMpLow;

    /// <summary>The two flame arcs at the sides of the character while Verfire Ready or Verstone Ready is on (see JobGaugeModule.RedMage).</summary>
    public bool ShowProcAuras { get; set; } = true;

    public float ProcAuraOpacity { get; set; } = 1f;

    /// <summary>The arch above the character while Vice of Thorns can be used (Thorned Flourish, 30 s after Embolden). The part in color is the time left.</summary>
    public bool ShowViceOfThornsAura { get; set; } = true;

    /// <summary>The arch above the character while Prefulgence can be used (Prefulgence Ready, 30 s after Manafication). Vice of Thorns hangs above this one.</summary>
    public bool ShowPrefulgenceAura { get; set; } = true;

    /// <summary>The opacity of the two arches (Prefulgence and Vice of Thorns).</summary>
    public float BurstAuraOpacity { get; set; } = 1f;

    /// <summary>Write the numbers on the bars.</summary>
    public bool ShowNumbers { get; set; } = true;

    /// <summary>Draw a thin mark on each bar where it has the mana for the melee combo (20, 35 or 50, by level).</summary>
    public bool ShowThreshold { get; set; } = true;

    /// <summary>Show the Mana Stacks (three pips), from level 68.</summary>
    public bool ShowStacks { get; set; } = true;

    /// <summary>A mana bar changes color while it has the mana for the melee combo (20, 35 or 50 by level), so it can be seen without the number.</summary>
    public bool ColorWhenReady { get; set; } = true;

    /// <summary>The White Mana bar, while it has the mana the melee combo needs: almost pure white, like the game's gauge.</summary>
    public Vector4 WhiteReadyColor { get; set; } = new(1f, 0.98f, 0.96f, 1f);

    /// <summary>The Black Mana bar, while it has the mana the melee combo needs: the saturated blue of the game's gauge.</summary>
    public Vector4 BlackReadyColor { get; set; } = new(0.33f, 0.42f, 0.92f, 1f);

    /// <summary>The mana that is more than 30 ahead of the other one is painted in the color of the other mana (the gauge is unbalanced: the other one is the one to build), so both bars are the same color. Each keeps its shade by the mana for the melee combo.</summary>
    public bool ColorWhenAhead { get; set; } = true;

    public int GapPx { get; set; } = 3;



    /// <summary>The number or timer on the gauge: place on the bar, offsets, size, font and color (same controls as every other text).</summary>
    public FrameTextSettings Text { get; set; } = new() { Anchor = AnchorPoint.Center, TextSize = 8 };

    /// <summary>Off: the Black Mana bar writes its number like the White Mana one (the text above). On: it has its own text (place, size, color).</summary>
    public bool SeparateBlackText { get; set; }

    /// <summary>The number of the Black Mana bar, used only while <see cref="SeparateBlackText"/> is on.</summary>
    public FrameTextSettings BlackText { get; set; } = new() { Anchor = AnchorPoint.Center, TextSize = 8 };

    public Vector4 WhiteColor { get; set; } = new(0.82f, 0.78f, 0.72f, 1f);

    public Vector4 BlackColor { get; set; } = new(0.40f, 0.45f, 0.78f, 1f);

    /// <summary>The gold of the lit diamonds of the game's Mana Stack gauge (Simple Mode of the Lodestone job guide: pale gold core ~248, 232, 160, amber rim ~224, 145, 78), with more saturation than the image so it is not mistaken for the White Mana bar above it.</summary>
    public Vector4 StackColor { get; set; } = new(0.98f, 0.76f, 0.18f, 1f);

    /// <summary>
    /// The Mana Stacks tell what to press after the melee combo. The stack color while they are being earned (1 to 2 pips); with the three of them, the color of the
    /// mana that is lower (Black: Verflare, White: Verholy; gold if they are equal); and after Verflare / Verholy they count down in the color of the one cast:
    /// 2 pips (Scorch next) and 1 pip (Resolution next), until the combo ends.
    /// </summary>
    public bool StackHints { get; set; } = true;

    /// <summary>While Magicked Swordplay is on (the three free steps of the melee combo that Manafication gives), the three pips are painted in <see cref="SwordplayColor"/> and one is lost with each stack spent. With the last one, the pips go back to the Mana Stacks of the game.</summary>
    public bool SwordplayStacks { get; set; } = true;

    /// <summary>The pink red of the lit diamonds of the game's standard Mana Stack gauge (Lodestone job guide, Advanced mode image: the body of the diamonds is ~211, 104, 111). It is not the gold of the stacks that are earned, nor the blue or the white of the mana bars.</summary>
    public Vector4 SwordplayColor { get; set; } = new(0.83f, 0.41f, 0.44f, 1f);

    /// <summary>The gold Mana Stack color of the first version has been applied once (kept only so old settings files still read; it does nothing now).</summary>
    public bool StackColorApplied { get; set; }

    /// <summary>The pink red Mana Stack color of the second version has been applied once (kept only so old settings files still read; it does nothing now).</summary>
    public bool StackColorRedApplied { get; set; }

    /// <summary>The strong gold of the Mana Stacks that are earned and the pink red of Magicked Swordplay have been applied once over the saved colors.</summary>
    public bool StackColorsGoldApplied { get; set; }

    /// <summary>The mana colors of the 2026-12-13 design (paler before the combo mana, the colors of the game's gauge after it) have been applied once over the saved ones.</summary>
    public bool ManaColorsApplied { get; set; }

    private Vector4 backgroundColorValue = NahjaUI.Core.Ui.Theme.BarBackground;
    public bool CustomBackground { get; set; }

    // The background color of Appearance, unless "Custom" is on. What is saved is the color in use.
    public Vector4 BackgroundColor
    {
        get => CustomBackground ? backgroundColorValue : NahjaUI.Core.Ui.GlobalColors.Current.Background;
        set => backgroundColorValue = value;
    }

    private Vector4 borderColorValue = NahjaUI.Core.Ui.Theme.BarBorder;
    public bool CustomBorder { get; set; }

    // The border color of Appearance, unless "Custom" is on. What is saved is the color in use.
    public Vector4 BorderColor
    {
        get => CustomBorder ? borderColorValue : NahjaUI.Core.Ui.GlobalColors.Current.Border;
        set => borderColorValue = value;
    }

    public Vector4 ThresholdColor { get; set; } = new(0f, 0f, 0f, 0.9f);

}

/// <summary>
/// The Limit Break gauge of the party (the same for every job): up to three bars side by side, each one filling from the left.
/// A full bar is a Limit Break level. Position and size belong to the layout system.
/// </summary>
[Serializable]
public class LimitBreakGaugeSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>Write the level (LB1, LB2, LB3) over the gauge while at least one bar is full.</summary>
    public bool ShowLevel { get; set; } = true;

    public int GapPx { get; set; } = 3;



    /// <summary>The number or timer on the gauge: place on the bar, offsets, size, font and color (same controls as every other text).</summary>
    public FrameTextSettings Text { get; set; } = new() { Anchor = AnchorPoint.Center, TextSize = 8 };

    /// <summary>The bar that is filling up.</summary>
    public Vector4 FillColor { get; set; } = new(0.95f, 0.55f, 0.20f, 1f);

    /// <summary>A full bar (a level you can use).</summary>
    public Vector4 FullColor { get; set; } = NahjaUI.Core.Ui.Theme.Gold;

    /// <summary>The border of a full bar: it shows at a glance that the level can be used. White, like the border of a selected frame.</summary>
    public Vector4 ReadyFrameColor { get; set; } = new(1f, 1f, 1f, 1f);

    private Vector4 backgroundColorValue = NahjaUI.Core.Ui.Theme.BarBackground;
    public bool CustomBackground { get; set; }

    // The background color of Appearance, unless "Custom" is on. What is saved is the color in use.
    public Vector4 BackgroundColor
    {
        get => CustomBackground ? backgroundColorValue : NahjaUI.Core.Ui.GlobalColors.Current.Background;
        set => backgroundColorValue = value;
    }

    private Vector4 borderColorValue = NahjaUI.Core.Ui.Theme.BarBorder;
    public bool CustomBorder { get; set; }

    // The border color of Appearance, unless "Custom" is on. What is saved is the color in use.
    public Vector4 BorderColor
    {
        get => CustomBorder ? borderColorValue : NahjaUI.Core.Ui.GlobalColors.Current.Border;
        set => borderColorValue = value;
    }
}

/// <summary>The gauge of the Frontline window of the game (PvP): one bar from 0 to its maximum, with the number on it.</summary>
[Serializable]
public class FrontlineGaugeSettings : BarGaugeSettings
{
    public FrontlineGaugeSettings()
    {
        // There is no spender at 50 here.
        ShowThreshold = false;
        HighlightWhenReady = false;
        // The same orange as the filling bar of the Limit Break.
        BarColor = new Vector4(0.95f, 0.55f, 0.20f, 1f);
    }
}

/// <summary>The settings of the generic gauges: one entry for each job, created the first time it is needed.</summary>
[Serializable]
public class ExtraGaugesSettings
{
    /// <summary>The Umbral Hearts of the Black Mage were changed once from the old blue to the white of the game's own gauge (see Plugin.WhitenUmbralHearts).</summary>
    public bool UmbralHeartsWhitened { get; set; }

    /// <summary>The Astral Fire, Umbral Ice, Polyglot and Astral Soul colors of the Black Mage were changed once to the ones of the game's own gauge (see Plugin.ApplyBlackMageGameColors).</summary>
    public bool BlackMageGameColorsApplied { get; set; }

    public System.Collections.Generic.Dictionary<string, ExtraGaugeJobSettings> Jobs { get; set; } = new();

    public ExtraGaugeJobSettings For(string abbreviation)
    {
        if (!Jobs.TryGetValue(abbreviation, out var settings))
        {
            settings = new ExtraGaugeJobSettings();
            Jobs[abbreviation] = settings;
        }

        return settings;
    }
}

/// <summary>How the blood lilies of the White Mage are shown.</summary>
public enum WhiteMageBloodMode
{
    Number,
    Pips,
    Both
}

/// <summary>How the stacks of Inner Release of the Warrior are shown.</summary>
public enum WarriorReleaseMode
{
    Pips,
    Number,
    Both
}

/// <summary>How the Rattling Coil stacks of the Viper are shown when the Serpent Offering bar is there.</summary>
/// <summary>How a count that can be a number instead of pips is shown (the Umbral Hearts and the Polyglot of the Black Mage): its own row of pips (the default), a number on another bar, or both.</summary>
public enum PartNumberMode
{
    Pips,
    Number,
    Both,
    /// <summary>A number on the player's MP bar (the default of the Umbral Hearts). It is last so that the saved numbers of the others do not change meaning.</summary>
    NumberOnMana
}

public enum VprCoilMode
{
    Number,
    Pips,
    Both
}

/// <summary>What the user can change in one row of a generic gauge: to show it, its colours (the ones that were not changed follow the default) and its look.</summary>
[Serializable]
public class ExtraPartSettings
{
    public bool Show { get; set; } = true;

    /// <summary>The numbers and seconds written on the row: place, offsets, size, font and colour (same controls as every other text).</summary>
    public FrameTextSettings Text { get; set; } = new() { Anchor = AnchorPoint.Center, TextSize = 9 };

    /// <summary>A second text on the row (the seconds of Ready to Reawaken on the Serpent Offering bar): its own place, size, font and colour.</summary>
    public FrameTextSettings Text2 { get; set; } = new() { Anchor = AnchorPoint.Right, OffsetX = -6, TextSize = 9 };

    /// <summary>A third text on the row (the Rattling Coil stacks on the Serpent Offering bar), on the left.</summary>
    public FrameTextSettings Text3 { get; set; } = new() { Anchor = AnchorPoint.Left, OffsetX = 6, TextSize = 9 };

    private Vector4 backgroundColorValue = NahjaUI.Core.Ui.Theme.BarBackground;
    public bool CustomBackground { get; set; }

    // The background color of Appearance, unless "Custom" is on. What is saved is the color in use.
    public Vector4 BackgroundColor
    {
        get => CustomBackground ? backgroundColorValue : NahjaUI.Core.Ui.GlobalColors.Current.Background;
        set => backgroundColorValue = value;
    }

    private Vector4 borderColorValue = NahjaUI.Core.Ui.Theme.BarBorder;
    public bool CustomBorder { get; set; }

    // The border color of Appearance, unless "Custom" is on. What is saved is the color in use.
    public Vector4 BorderColor
    {
        get => CustomBorder ? borderColorValue : NahjaUI.Core.Ui.GlobalColors.Current.Border;
        set => borderColorValue = value;
    }

    public Vector4 MarkColor { get; set; } = new(0f, 0f, 0f, 0.9f);

    /// <summary>Draw the fixed marks of the bar (the one at 50 where a spender can be used), if it has any. The marks of a refresh warning (the DoTs) are not affected.</summary>
    public bool ShowMarks { get; set; } = true;

    /// <summary>Space between the pips or slots of this row, in pixels. Null while the user has not chosen one (the job's old value is used, 3 by default).</summary>
    public int? GapPx { get; set; }

    /// <summary>The DoT bars of the Bard: the seconds left from which a bar changes colour (time to refresh). Null: 6.</summary>
    public float? WarnSeconds { get; set; }

    /// <summary>The Vipersight of the Viper: the two pips of every pair change places (Steel Fangs on the right, Reaving Fangs on the left), as some players have their game's gauge.</summary>
    public bool SwapSides { get; set; }

    /// <summary>The number of Rattling Coil stacks changes colour when they are at their maximum (on by default), to the colour below (yellow by default).</summary>
    public bool ColorAtMax { get; set; } = true;

    public Vector4 MaxColor { get; set; } = DefaultMaxColor;

    /// <summary>The yellow of the number at the maximum stacks.</summary>
    public static readonly Vector4 DefaultMaxColor = new(1f, 0.82f, 0.30f, 1f);

    /// <summary>The Rattling Coil of the Viper, once the Serpent Offering bar is there: a number on that bar (default), the row of pips only, or both. Before that level it is always the pips.</summary>
    public VprCoilMode CoilMode { get; set; } = VprCoilMode.Number;

    /// <summary>The Serpent Offering row of the Viper: no number for the Rattling Coil stacks while there are none.</summary>
    public bool HideCoilZero { get; set; }

    /// <summary>The Umbral Hearts and the Polyglot of the Black Mage: pips (the default of the Polyglot), a number on the player's MP bar (the default of the Umbral Hearts), a number on the Astral Fire / Umbral Ice bar, or both (the number on the pips).</summary>
    public PartNumberMode NumberMode { get; set; } = PartNumberMode.Pips;

    /// <summary>The number of this row is not written while there are none.</summary>
    public bool HideNumberZero { get; set; } = true;

    /// <summary>The Polyglot number changes colour at its maximum (it is gained slowly and is wasted at the maximum), as the blood lilies of the White Mage.</summary>
    public bool NumberColorAtMax { get; set; } = true;

    public Vector4 NumberMaxColor { get; set; } = DefaultMaxColor;

    /// <summary>The number of this row written on the bar: place, offsets, size, font and colour. Hearts on the left and Polyglot on the right (set once by ExtraGaugeJobSettings.Part).</summary>
    public FrameTextSettings NumberText { get; set; } = new() { Anchor = AnchorPoint.Left, OffsetX = 6, TextSize = 9 };

    /// <summary>The place of the number was set once for its row (Polyglot on the right).</summary>
    public bool NumberTextPlaced { get; set; }

    /// <summary>The place of the row's text was set once for its row (the stacks of the Summoner's primals go above the pip).</summary>
    public bool TextPlaced { get; set; }

    /// <summary>The Astral Soul of the Black Mage on the Astral Fire bar: while you are in Astral Fire and have at least one stack, that bar draws the Soul (its six pips) instead of the
    /// Astral Fire stacks, and the Soul row is not there (its place is given back). The stacks end when Astral Fire ends, so the two are never needed at the same time.</summary>
    public bool OnElementBar { get; set; }

    /// <summary>The Astral Fire row of the Black Mage: while the Soul is drawn on this bar (see OnElementBar), the Astral Fire stacks are written as a number in the middle when they are 1 or 2 (at 3 nothing is written).</summary>
    public bool FireStacksOnSoul { get; set; } = true;

    /// <summary>The colours the user changed, by index of the row's list of colours.</summary>
    public System.Collections.Generic.Dictionary<int, Vector4> Colors { get; set; } = new();
}

/// <summary>The settings of the generic gauge of one job. Position and size of each row belong to the layout system.</summary>
[Serializable]
public class ExtraGaugeJobSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>Space between pips or slots for the rows that have no value of their own (configs saved before each row had its own). Not shown in the editor any more.</summary>
    public int GapPx { get; set; } = 3;

    public System.Collections.Generic.Dictionary<string, ExtraPartSettings> Parts { get; set; } = new();

    public ExtraPartSettings Part(string id)
    {
        if (!Parts.TryGetValue(id, out var part))
        {
            part = new ExtraPartSettings();
            Parts[id] = part;

            // The Umbral Hearts of a row nobody has saved yet: a number in the middle of the MP bar (the ones already saved keep what they chose).
            if (id == "hearts")
            {
                part.NumberMode = PartNumberMode.NumberOnMana;
                part.NumberText.Anchor = AnchorPoint.Center;
                part.NumberText.OffsetX = 0;
            }
        }

        // The stacks of the Summoner's primals go above the pip of the primal (the text had no use in that row before), once.
        if (!part.TextPlaced)
        {
            part.TextPlaced = true;
            if (id == "primals")
            {
                part.Text.Anchor = AnchorPoint.Top;
                part.Text.OffsetY = -12;
            }
        }

        // The number of the Polyglot goes on the right of the bar (the Umbral Hearts on the left, the default), once.
        if (!part.NumberTextPlaced)
        {
            part.NumberTextPlaced = true;
            if (id == "polyglot")
            {
                part.NumberText.Anchor = AnchorPoint.Right;
                part.NumberText.OffsetX = -6;
            }
        }

        return part;
    }

    /// <summary>The colour of a row: the one the user chose or, when they did not, the default of the job's definition.</summary>
    internal Vector4 ColorOf(GaugePartDef def, int index)
    {
        index = Math.Clamp(index, 0, def.Colors.Length - 1);
        return Part(def.Id).Colors.TryGetValue(index, out var color) ? color : def.Colors[index];
    }
}
