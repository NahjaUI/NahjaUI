using System;
using System.Collections.Generic;
using System.Linq;
using NahjaUI.Core.Layout;
using NahjaUI.Game;

namespace NahjaUI.Modules.JobGauges;

/// <summary>
/// The auras of the Black Mage, at the standard size (laterals 90x180 per arc, the right arc is the mirror of the left one; tops 150x90):
/// - Thunderhead (Lv. 45, 30 s): top, at OffsetY 0. It opens every Thunder, so the aura is the status itself.
/// - Firestarter (Lv. 56, 30 s): the first lateral (the next Fire III is instant and free).
/// - Paradox (Lv. 90): the second lateral, hung 30 px further out from Firestarter (the two can be on together: Paradox in Astral Fire grants Firestarter). It is not a
///   status but a marker of the gauge, so it has no time: the drawing is full while the marker is on.
/// The desaturated drawing is always there and the part in color is cut as the time runs out (the arcs from the top down, the arch from the right toward the left).
/// The drawing helpers and the timer are the ones of the Dark Knight and the Dragoon auras.
/// </summary>
internal sealed partial class JobGaugeModule
{
    // Duration of each status (the time left over this is the part in color). Not read from the game: the bar drains from the first time the status is seen.
    private const float ThunderheadSeconds = 30f;
    private const float FirestarterSeconds = 30f;

    private static HashSet<uint>? thunderheadIds;
    private static HashSet<uint>? firestarterIds;

    private readonly AuraTimer thunderheadTimer = new();
    private readonly AuraTimer firestarterTimer = new();

    public LayoutElement ThunderheadElement { get; private set; } = null!;

    /// <summary>The first lateral: the arc of the left side (the right one is its mirror).</summary>
    public LayoutElement FirestarterElement { get; private set; } = null!;

    public LayoutElement ParadoxElement { get; private set; } = null!;

    private void RegisterThunderheadElement()
    {
        // Above the character.
        ThunderheadElement = plugin.Layout.Register("gauge.blm.thunderhead", "Black Mage Thunderhead aura", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 0,
            Width = 150,
            Height = 90
        });

        // The box is the arc of the LEFT side (its height is the size, the width follows the proportion of the image); the arc of the right side is its mirror about the middle of the screen.
        FirestarterElement = plugin.Layout.Register("gauge.blm.firestarter.left", "Black Mage Firestarter aura (left arc; the right one is its mirror)", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = -150,
            OffsetY = 120,
            Width = 90,
            Height = 180
        });

        // Hung from the first lateral, 30 px further out (the two can be on together); if Firestarter is not up, it takes its place.
        ParadoxElement = plugin.Layout.Register("gauge.blm.paradox.left", "Black Mage Paradox aura (left arc; the right one is its mirror)", new ElementLayout
        {
            AttachTo = "gauge.blm.firestarter.left",
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = -30,
            OffsetY = 0,
            Width = 90,
            Height = 180
        });
    }

    // The Paradox marker of the Black Mage gauge (the snapshot has it as a part that no row of the gauge uses).
    private static bool ParadoxActive(GameSnapshot snapshot)
        => snapshot.ExtraGauge is { JobId: 25u } extra && extra.Parts.Any(p => p.Id == "paradox" && p.Value >= 1f);

    private static bool HasStatus(UnitSnapshot player, uint statusId)
    {
        if (statusId == 0)
            return false;

        foreach (var status in player.Statuses)
        {
            if (status.Id == statusId)
                return true;
        }

        return false;
    }

    // The real statuses while playing; a sample while the page is open or the elements are unlocked, so they can be placed.
    // They work for the Thaumaturge too (isBlackMage counts the class before the job): the procs come before the job does.
    private void DrawBlackMageAuras(BlackMageAuraSettings settings, UnitSnapshot? player, uint previewJob, bool unlock, bool isBlackMage, bool paradoxActive)
    {
        var shown = previewJob == BlackMageJobId || (isBlackMage && (unlock || player is not null));
        if (!shown)
            return;

        var sample = previewJob == BlackMageJobId || unlock || player is null;

        if (settings.ShowThunderheadAura)
            DrawDragoonStatusArch(sample, player, ThunderheadElement, "thunderhead", settings.ThunderheadAuraOpacity, thunderheadTimer, ThunderheadSeconds, ref thunderheadIds, "Thunderhead");

        if (settings.ShowFirestarterAura)
            DrawDragoonStatusSide(sample, player, FirestarterElement, "firestarter", settings.FirestarterAuraOpacity, firestarterTimer, FirestarterSeconds, ref firestarterIds, "Firestarter");

        // The Paradox marker has no time: the drawing is complete while Paradox can be cast.
        if (settings.ShowParadoxAura && (sample || paradoxActive))
            DrawDarkKnightSideAura(sample, ParadoxElement, "paradox", settings.ParadoxAuraOpacity, 1f);
    }
}
