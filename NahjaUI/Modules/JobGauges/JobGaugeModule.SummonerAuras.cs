using System;
using NahjaUI.Core.Layout;
using NahjaUI.Game;

namespace NahjaUI.Modules.JobGauges;

/// <summary>
/// The auras of the Summoner, at the standard size (the lateral is 90x180 per arc and the right arc is the mirror of the left one; the top is 150x90).
/// Two elements, each with several images: what is on screen is the form that the game gives the button.
/// - Enkindle (top, OffsetY 0): Enkindle Bahamut (Lv. 70), Enkindle Phoenix (80) and Enkindle Solar Bahamut (100). The time is the one of the demi-summon.
/// - Astral Flow (first lateral): in the trance, Deathflare (60), Rekindle (80, oGCD heal) and Sunflare (100), with the time of the demi-summon; with a primal's favor,
///   Crimson Cyclone and then Crimson Strike (86, Ifrit), Mountain Buster (86, Titan) and Slipstream (86, Garuda), without a time.
/// - Ruin IV (top, hung from Enkindle at OffsetY -30): while Further Ruin lasts (60 seconds), with its time.
/// - Searing Flash (second lateral, hung from the one of Astral Flow): while Ruby's Glimmer lasts (30 seconds), with its time.
/// The forms come from the part "auras" of the gauge (see GameDataProvider.SummonerAuras). They never coincide with each other inside one element.
/// </summary>
internal sealed partial class JobGaugeModule
{
    private static readonly string?[] SummonerEnkindleNames = { null, "enkindle_bahamut", "enkindle_phoenix", "enkindle_solar_bahamut" };
    private static readonly string?[] SummonerAstralNames = { null, "deathflare", "rekindle", "sunflare", "crimson_cyclone", "crimson_strike", "mountain_buster", "slipstream" };

    public LayoutElement SummonerEnkindleElement { get; private set; } = null!;

    /// <summary>The first lateral: the arc of the left side (the right one is its mirror).</summary>
    public LayoutElement SummonerAstralFlowElement { get; private set; } = null!;

    public LayoutElement SummonerRuinIVElement { get; private set; } = null!;

    /// <summary>The second lateral: the arc of the left side, hung from the one of Astral Flow.</summary>
    public LayoutElement SummonerSearingFlashElement { get; private set; } = null!;

    private void RegisterSummonerAuraElements()
    {
        // Above the character.
        SummonerEnkindleElement = plugin.Layout.Register("gauge.smn.enkindle", "Summoner Enkindle aura", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 0,
            Width = 150,
            Height = 90
        });

        // The box is the arc of the LEFT side; the arc of the right side is its mirror about the middle of the screen.
        SummonerAstralFlowElement = plugin.Layout.Register("gauge.smn.astralflow.left", "Summoner Astral Flow aura (left arc; the right one is its mirror)", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = -150,
            OffsetY = 120,
            Width = 90,
            Height = 180
        });

        // Hung from Enkindle, above it (the two can be on together); if the Enkindle aura is off, it takes its place.
        SummonerRuinIVElement = plugin.Layout.Register("gauge.smn.ruin4", "Summoner Ruin IV aura", new ElementLayout
        {
            AttachTo = "gauge.smn.enkindle",
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = -30,
            Width = 150,
            Height = 90
        });

        // Hung from the one of Astral Flow, further out (the two can be on together); if the Astral Flow aura is off, it takes its place.
        SummonerSearingFlashElement = plugin.Layout.Register("gauge.smn.searingflash.left", "Summoner Searing Flash aura (left arc; the right one is its mirror)", new ElementLayout
        {
            AttachTo = "gauge.smn.astralflow.left",
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = -30,
            OffsetY = 0,
            Width = 90,
            Height = 180
        });
    }

    private static bool SummonerEnkindleOn(SummonerAuraSettings s, int form) => form switch
    {
        1 => s.ShowEnkindleBahamutAura,
        2 => s.ShowEnkindlePhoenixAura,
        3 => s.ShowEnkindleSolarBahamutAura,
        _ => false
    };

    private static bool SummonerAstralOn(SummonerAuraSettings s, int form) => form switch
    {
        1 => s.ShowDeathflareAura,
        2 => s.ShowRekindleAura,
        3 => s.ShowSunflareAura,
        4 => s.ShowCrimsonCycloneAura,
        5 => s.ShowCrimsonStrikeAura,
        6 => s.ShowMountainBusterAura,
        7 => s.ShowSlipstreamAura,
        _ => false
    };

    // The real forms while playing; the first one that is switched on as a sample while the page is open or the elements are unlocked, so they can be placed.
    private void DrawSummonerAuras(SummonerAuraSettings settings, GameSnapshot snapshot, UnitSnapshot? player, uint previewJob, bool unlock, bool isSummoner)
    {
        var shown = previewJob == SummonerJobId || (isSummoner && (unlock || player is not null));
        if (!shown)
            return;

        var sample = previewJob == SummonerJobId || unlock || player is null;
        var enkindle = 0;
        var astral = 0;
        var fraction = 1f;
        var ruin = 0f;
        var searing = 0f;

        if (sample)
        {
            ruin = 1f;
            searing = 1f;

            for (var i = 1; i < SummonerEnkindleNames.Length && enkindle == 0; i++)
                enkindle = SummonerEnkindleOn(settings, i) ? i : 0;

            for (var i = 1; i < SummonerAstralNames.Length && astral == 0; i++)
                astral = SummonerAstralOn(settings, i) ? i : 0;
        }
        else if (snapshot.ExtraGauge is { JobId: 27u } extra)
        {
            foreach (var part in extra.Parts)
            {
                if (part.Id == "procs")
                {
                    ruin = Math.Clamp(part.Value, 0f, 1f);
                    searing = Math.Clamp(part.Value2, 0f, 1f);
                    continue;
                }

                if (part.Id != "auras")
                    continue;

                enkindle = part.Variant;
                astral = part.Variant2;
                fraction = part.Max > 0f ? Math.Clamp(part.Value / part.Max, 0f, 1f) : 1f;
            }
        }

        if (enkindle is > 0 and < 4 && SummonerEnkindleOn(settings, enkindle) && SummonerEnkindleNames[enkindle] is { } enkindleName)
        {
            var name = enkindleName;
            var time = fraction;
            Cover(sample, () => DrawDarkKnightArch(SummonerEnkindleElement, name, settings.EnkindleAuraOpacity, time), SummonerEnkindleElement);
        }

        if (ruin > 0f && settings.ShowRuinIVAura)
        {
            var time = ruin;
            Cover(sample, () => DrawDarkKnightArch(SummonerRuinIVElement, "ruin_iv", settings.RuinIVAuraOpacity, time), SummonerRuinIVElement);
        }

        if (searing > 0f && settings.ShowSearingFlashAura)
            DrawDarkKnightSideAura(sample, SummonerSearingFlashElement, "searing_flash_right", settings.SearingFlashAuraOpacity, searing);

        // The forms of the trance have the time of the demi-summon; the ones of the primals are on while the button has the form (no time).
        if (astral is > 0 and < 8 && SummonerAstralOn(settings, astral) && SummonerAstralNames[astral] is { } astralName)
            DrawDarkKnightSideAura(sample, SummonerAstralFlowElement, astralName, settings.AstralFlowAuraOpacity, astral <= 3 ? fraction : 1f);
    }
}
