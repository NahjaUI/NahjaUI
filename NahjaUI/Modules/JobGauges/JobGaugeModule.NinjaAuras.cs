using System;
using System.Collections.Generic;
using NahjaUI.Core.Layout;
using NahjaUI.Game;

namespace NahjaUI.Modules.JobGauges;

/// <summary>
/// The auras of the Ninja. Each one follows a status:
/// - Phantom Kamaitachi Ready (Lv. 82): one use, 30 seconds after Bunshin. Two arcs at the sides of the character (the right one is the mirror of the left one), hung from the ones of Raiju.
/// - Raiju Ready (Lv. 90): up to three stacks, each one for a Forked Raiju or a Fleeting Raiju. It opens TWO abilities, so the aura is the status itself (not one ability). Two arcs at the sides, the first lateral;
///   three knots of light that go out from the top down as the stacks are spent (3, 2 or 1).
/// - Tenri Jindo Ready (Lv. 100): one use, after Ten Chi Jin. An arch above the character.
/// - Shadow Walker (Suiton): the status that lets you use what needs Hidden (Kunai's Bane). Its text names no ability, so the aura is the status. An arch hung above the one of Tenri Jindo.
/// The desaturated drawing is always there and the part in color is cut as the time runs out (the arcs from the top down, the arches from the right toward the left).
/// The drawing helpers and the timer are the ones of the Dark Knight and the Dragoon auras.
/// </summary>
internal sealed partial class JobGaugeModule
{
    // Duration of each status (the time left over this is the part in color). Not read from the game: the bars drain from the first time the status is seen.
    private const float RaijuReadySeconds = 30f;
    private const float PhantomKamaitachiReadySeconds = 30f;
    private const float TenriJindoReadySeconds = 30f;
    private const float ShadowWalkerSeconds = 20f;

    private static HashSet<uint>? raijuReadyIds;
    private static HashSet<uint>? phantomKamaitachiReadyIds;
    private static HashSet<uint>? tenriJindoReadyIds;
    private static HashSet<uint>? shadowWalkerIds;

    private readonly AuraTimer raijuTimer = new();
    private readonly AuraTimer phantomTimer = new();
    private readonly AuraTimer tenriTimer = new();
    private readonly AuraTimer shadowWalkerTimer = new();

    public LayoutElement RaijuElement { get; private set; } = null!;

    public LayoutElement PhantomKamaitachiElement { get; private set; } = null!;

    public LayoutElement TenriJindoElement { get; private set; } = null!;

    public LayoutElement ShadowWalkerElement { get; private set; } = null!;

    private void RegisterNinjaAuraElements()
    {
        // The box is the arc of the LEFT side (its height is the size, the width follows the proportion of the image); the arc of the right side is its mirror about the middle of the screen.
        // The first lateral of the job is 195 px from the middle, 180 px high.
        RaijuElement = plugin.Layout.Register("gauge.nin.raiju.left", "Ninja Raiju aura (left arc; the right one is its mirror)", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = -150,
            OffsetY = 120,
            Width = 90,
            Height = 180
        });

        // Hung from the one of Raiju, 30 px further out (the two can be on together); if Raiju is not up, it takes its place.
        PhantomKamaitachiElement = plugin.Layout.Register("gauge.nin.phantom.left", "Ninja Phantom Kamaitachi aura (left arc; the right one is its mirror)", new ElementLayout
        {
            AttachTo = "gauge.nin.raiju.left",
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = -30,
            OffsetY = 0,
            Width = 90,
            Height = 180
        });

        // Above the character.
        TenriJindoElement = plugin.Layout.Register("gauge.nin.tenri", "Ninja Tenri Jindo aura", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 0,
            Width = 150,
            Height = 90
        });

        // Hung from the one of Tenri Jindo, above it (the two can be on together); if Tenri Jindo is not up, it takes its place.
        ShadowWalkerElement = plugin.Layout.Register("gauge.nin.shadowwalker", "Ninja Shadow Walker aura", new ElementLayout
        {
            AttachTo = "gauge.nin.tenri",
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = -30,
            Width = 150,
            Height = 90
        });
    }

    // The real statuses while playing; a sample while the page is open or the elements are unlocked, so they can be placed.
    private void DrawNinjaAuras(NinjaGaugeSettings settings, UnitSnapshot? player, uint previewJob, bool unlock, bool isNinja)
    {
        var shown = previewJob == NinjaJobId || (isNinja && (unlock || player is not null));
        if (!shown)
            return;

        var sample = previewJob == NinjaJobId || unlock || player is null;

        if (settings.ShowRaijuAura)
            DrawRaijuAura(settings, player, sample);

        if (settings.ShowPhantomKamaitachiAura)
            DrawDragoonStatusSide(sample, player, PhantomKamaitachiElement, "phantom_kamaitachi", settings.PhantomKamaitachiAuraOpacity, phantomTimer, PhantomKamaitachiReadySeconds, ref phantomKamaitachiReadyIds, "Phantom Kamaitachi Ready");

        if (settings.ShowTenriJindoAura)
            DrawDragoonStatusArch(sample, player, TenriJindoElement, "tenri_jindo", settings.TenriJindoAuraOpacity, tenriTimer, TenriJindoReadySeconds, ref tenriJindoReadyIds, "Tenri Jindo Ready");

        if (settings.ShowShadowWalkerAura)
            DrawDragoonStatusArch(sample, player, ShadowWalkerElement, "shadow_walker", settings.ShadowWalkerAuraOpacity, shadowWalkerTimer, ShadowWalkerSeconds, ref shadowWalkerIds, "Shadow Walker");
    }

    // The stacks of Raiju Ready are in the parameter of the status (3, 2 or 1); a status that does not report them counts as the full three.
    private void DrawRaijuAura(NinjaGaugeSettings settings, UnitSnapshot? player, bool sample)
    {
        var stacks = 3;
        var fraction = 1f;

        if (!sample)
        {
            raijuReadyIds ??= StatusIdsNamed("Raiju Ready");
            stacks = 0;

            foreach (var status in player!.Statuses)
            {
                if (raijuReadyIds.Contains(status.Id))
                {
                    stacks = status.Param is >= 1 and <= 3 ? status.Param : 3;
                    fraction = raijuTimer.Fraction(status.RemainingTime, RaijuReadySeconds);
                    break;
                }
            }

            if (stacks == 0)
            {
                raijuTimer.Reset();
                return;
            }
        }

        DrawDarkKnightSideAura(sample, RaijuElement, $"raiju_{stacks}_stacks", settings.RaijuAuraOpacity, fraction);
    }
}
