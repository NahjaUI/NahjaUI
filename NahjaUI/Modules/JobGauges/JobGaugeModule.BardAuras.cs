using System;
using System.Collections.Generic;
using NahjaUI.Core.Layout;
using NahjaUI.Game;

namespace NahjaUI.Modules.JobGauges;

/// <summary>
/// The auras of the Bard. Each one follows a status and is the standard size (laterals 90x180 per arc with the right arc as the mirror of the left one, tops 150x90):
/// - Barrage (Lv. 38, 10 s) and Hawk's Eye (30 s) share the FIRST lateral. Both open TWO abilities (Refulgent Arrow and Shadowbite), so the aura is the status itself. Barrage
///   is spent before Hawk's Eye (it also grants it), so Barrage has priority; without it, Hawk's Eye shows.
/// - Blast Arrow Ready (Lv. 86, 10 s): the SECOND lateral, hung 30 px further out from the first one (it can be on together with them).
/// - Radiant Encore Ready (Lv. 100, 30 s): top, at OffsetY 0.
/// - Resonant Arrow Ready (Lv. 96, 30 s): top, hung from the one of Radiant Encore at OffsetY -30 (they can be on together).
/// The desaturated drawing is always there and the part in color is cut as the time runs out (the arcs from the top down, the arches from the right toward the left).
/// The drawing helpers and the timer are the ones of the Dark Knight and the Dragoon auras. All of them use the opacity of Hawk's Eye (BardAura.HawksEyeAuraOpacity).
/// </summary>
internal sealed partial class JobGaugeModule
{
    private const uint BardJobId = 23;

    // Duration of each status (the time left over this is the part in color). Not read from the game: the bars drain from the first time the status is seen.
    private const float HawksEyeSeconds = 30f;
    private const float BarrageSeconds = 10f;
    private const float BlastArrowSeconds = 10f;
    private const float RadiantEncoreSeconds = 30f;
    private const float ResonantArrowSeconds = 30f;

    private static HashSet<uint>? hawksEyeIds;
    private static HashSet<uint>? barrageIds;
    private static HashSet<uint>? blastArrowIds;
    private static HashSet<uint>? radiantEncoreIds;
    private static HashSet<uint>? resonantArrowIds;

    private readonly AuraTimer hawksEyeTimer = new();
    private readonly AuraTimer barrageTimer = new();
    private readonly AuraTimer blastArrowTimer = new();
    private readonly AuraTimer radiantEncoreTimer = new();
    private readonly AuraTimer resonantArrowTimer = new();

    /// <summary>The first lateral: the arc of the left side (the right one is its mirror). Barrage and Hawk's Eye are drawn in it.</summary>
    public LayoutElement BarrageElement { get; private set; } = null!;

    public LayoutElement BlastArrowElement { get; private set; } = null!;

    public LayoutElement RadiantEncoreElement { get; private set; } = null!;

    public LayoutElement ResonantArrowElement { get; private set; } = null!;

    private void RegisterBardAuraElements()
    {
        // The box is the arc of the LEFT side (its height is the size, the width follows the proportion of the image); the arc of the right side is its mirror about the middle of the screen.
        BarrageElement = plugin.Layout.Register("gauge.brd.barrage.left", "Bard Barrage / Hawk's Eye aura (left arc; the right one is its mirror)", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = -150,
            OffsetY = 120,
            Width = 90,
            Height = 180
        });

        // Hung from the first lateral, 30 px further out (the two can be on together); if the first is not up, it takes its place.
        BlastArrowElement = plugin.Layout.Register("gauge.brd.blastarrow.left", "Bard Blast Arrow aura (left arc; the right one is its mirror)", new ElementLayout
        {
            AttachTo = "gauge.brd.barrage.left",
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = -30,
            OffsetY = 0,
            Width = 90,
            Height = 180
        });

        // Above the character.
        RadiantEncoreElement = plugin.Layout.Register("gauge.brd.radiantencore.top", "Bard Radiant Encore aura", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 0,
            Width = 150,
            Height = 90
        });

        // Hung from the one of Radiant Encore, above it (the two can be on together); if Radiant Encore is not up, it takes its place.
        ResonantArrowElement = plugin.Layout.Register("gauge.brd.resonantarrow.top", "Bard Resonant Arrow aura", new ElementLayout
        {
            AttachTo = "gauge.brd.radiantencore.top",
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = -30,
            Width = 150,
            Height = 90
        });
    }

    // The Archer has Hawk's Eye too (Heavy Shot), so it shows the auras like the Bard does.
    private static bool IsBardOrArcher(UnitSnapshot? player)
        => player is null || NahjaUI.Game.GameNames.ProfileJobId(player.JobId) == BardJobId;

    // The real statuses while playing; a sample while the page is open or the elements are unlocked, so they can be placed.
    private void DrawBardAuras(BardAuraSettings settings, UnitSnapshot? player, uint previewJob, bool unlock)
    {
        var shown = previewJob == BardJobId || (IsBardOrArcher(player) && (unlock || player is not null));
        if (!shown)
            return;

        var sample = previewJob == BardJobId || unlock || player is null;
        var opacity = settings.HawksEyeAuraOpacity;

        if (settings.ShowBarrageAura || settings.ShowHawksEyeAura)
            DrawBarrageOrHawksEye(settings, player, sample, opacity);

        if (settings.ShowBlastArrowAura)
            DrawDragoonStatusSide(sample, player, BlastArrowElement, "blast_arrow_arc", opacity, blastArrowTimer, BlastArrowSeconds, ref blastArrowIds, "Blast Arrow Ready");

        if (settings.ShowRadiantEncoreAura)
            DrawDragoonStatusArch(sample, player, RadiantEncoreElement, "radiant_encore_top", opacity, radiantEncoreTimer, RadiantEncoreSeconds, ref radiantEncoreIds, "Radiant Encore Ready");

        if (settings.ShowResonantArrowAura)
            DrawDragoonStatusArch(sample, player, ResonantArrowElement, "resonant_arrow_top", opacity, resonantArrowTimer, ResonantArrowSeconds, ref resonantArrowIds, "Resonant Arrow Ready");
    }

    // One lane for the two: Barrage first (it lasts less and it is the one to notice), then Hawk's Eye.
    private void DrawBarrageOrHawksEye(BardAuraSettings settings, UnitSnapshot? player, bool sample, float opacity)
    {
        string? art = null;
        var fraction = 1f;

        if (sample)
        {
            // The preview shows each one for four seconds (only the one that is switched on when the other is off).
            var hawk = (int)(Environment.TickCount64 / 4000 % 2) == 1;
            hawk = settings.ShowHawksEyeAura && (!settings.ShowBarrageAura || hawk);
            art = hawk ? "hawks_eye_arc" : "barrage_arc";
        }
        else
        {
            if (settings.ShowBarrageAura)
            {
                barrageIds ??= StatusIdsNamed("Barrage");
                if (FindStatus(player!, barrageIds, out var remaining))
                {
                    art = "barrage_arc";
                    fraction = barrageTimer.Fraction(remaining, BarrageSeconds);
                }
                else
                    barrageTimer.Reset();
            }

            if (art is null && settings.ShowHawksEyeAura)
            {
                hawksEyeIds ??= StatusIdsNamed("Hawk's Eye");
                if (FindStatus(player!, hawksEyeIds, out var remaining))
                {
                    art = "hawks_eye_arc";
                    fraction = hawksEyeTimer.Fraction(remaining, HawksEyeSeconds);
                }
                else
                    hawksEyeTimer.Reset();
            }
        }

        if (art is not null)
            DrawDarkKnightSideAura(sample, BarrageElement, art, opacity, fraction);
    }
}
