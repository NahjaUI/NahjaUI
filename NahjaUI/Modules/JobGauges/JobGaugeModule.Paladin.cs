using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using NahjaUI.Core.Layout;
using NahjaUI.Core.Ui;
using NahjaUI.Game;
using NahjaUI.Modules.Trackers;

namespace NahjaUI.Modules.JobGauges;

/// <summary>
/// The combo pips of the Paladin, like the Warrior's: 1, 2 and 3 pips for Fast Blade, Riot Blade and Royal Authority; with Total Eclipse and Prominence
/// the combo has only two pips, each one as wide as half of the bar. It comes from the last action of the combo that the game reports.
/// </summary>
internal sealed partial class JobGaugeModule
{
    // The levels at which the second and the third step of the single-target combo (Riot Blade, Rage of Halone) and the second step of the area combo (Prominence) are learned.
    private const int PaladinSecondStepLevel = 4;
    private const int PaladinThirdStepLevel = 26;
    private const int PaladinAoeSecondStepLevel = 40;

    private static bool paladinIdsFound;
    private static uint fastBladeId;
    private static uint riotBladeId;
    private static uint totalEclipseId;

    public LayoutElement PaladinComboElement { get; private set; } = null!;

    private void RegisterPaladinComboElement()
    {
        PaladinComboElement = plugin.Layout.Register("gauge.pld.combo", "Paladin combo pips", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 246,
            Width = 156,
            Height = 6
        });
    }

    private static void FindPaladinIds()
    {
        if (paladinIdsFound)
            return;

        fastBladeId = TrackerPresets.FindAction("Fast Blade", PaladinJobId);
        riotBladeId = TrackerPresets.FindAction("Riot Blade", PaladinJobId);
        totalEclipseId = TrackerPresets.FindAction("Total Eclipse", PaladinJobId);
        paladinIdsFound = true;
    }

    // The branch of the combo comes from the last action used: Fast Blade and Riot Blade are the first two steps of three, Total Eclipse the first of two.
    private static (int Length, int Done) ReadPaladinCombo(ComboSnapshot? combo)
    {
        FindPaladinIds();

        if (combo is not { Timer: > 0f })
            return (0, 0);

        if (combo.Action == fastBladeId)
            return (3, 1);

        if (combo.Action == riotBladeId)
            return (3, 2);

        if (combo.Action == totalEclipseId)
            return (2, 1);

        return (0, 0);
    }

    // The steps used are full and the rest stay as background (no pulse: in the heat of combat a blinking pip is hard to tell from a lit one). With two pips (the area combo) each one is wider than with three.
    // "steps" are the pips of the empty outline at the player's level (0: the combo is not learned yet and nothing is drawn).
    private void DrawPaladinCombo(PaladinGaugeSettings settings, int steps, int length, int done, bool aoe)
    {
        if (steps == 0 || !settings.ShowCombo || !LayoutManager.IsShownNow(PaladinComboElement))
            return;

        if (length == 0 && !settings.ShowComboOutline)
            return;

        var slots = new Vector4?[length == 0 ? steps : length];

        // One color for the single-target combo and another one for the area combo (every pip of a combo has the same color).
        var stepColor = aoe ? settings.AoeColor : settings.ComboPipColor;
        for (var i = 0; i < done && i < slots.Length; i++)
            slots[i] = stepColor;

        // The combo can start from the right side (the player's first key is on the right).
        if (plugin.Configuration.JobGauges.ComboFromRight)
            Array.Reverse(slots);

        DrawSlots(ImGui.GetBackgroundDrawList(), PaladinComboElement, settings.ComboGapPx, GlobalColors.Current.Rounding, settings.BackgroundColor, settings.BorderColor, slots);
    }
}
