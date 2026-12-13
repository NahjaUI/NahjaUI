using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using NahjaUI.Core.Layout;
using NahjaUI.Core.Ui;
using NahjaUI.Game;
using NahjaUI.Modules.Trackers;

namespace NahjaUI.Modules.JobGauges;

/// <summary>
/// The combo pips of the Dark Knight, like the Paladin's: 1, 2 and 3 pips for Hard Slash, Syphon Strike and Souleater; with Unleash the combo has only two
/// pips (Unleash, Stalwart Soul), each one as wide as half of the bar. It comes from the last action of the combo that the game reports.
/// The colors come from the game's simple gauge (see claude/norma-color-combo-tracker-por-job.md).
/// </summary>
internal sealed partial class JobGaugeModule
{
    // The levels at which the second and the third step of the single-target combo (Syphon Strike, Souleater) and the second step of the area combo (Stalwart Soul) are learned.
    private const int DarkKnightSecondStepLevel = 2;
    private const int DarkKnightThirdStepLevel = 26;
    private const int DarkKnightAoeSecondStepLevel = 40;

    private static bool darkKnightIdsFound;
    private static uint hardSlashId;
    private static uint syphonStrikeId;
    private static uint unleashId;

    public LayoutElement DarkComboElement { get; private set; } = null!;

    private void RegisterDarkKnightComboElement()
    {
        DarkComboElement = plugin.Layout.Register("gauge.drk.combo", "Dark Knight combo pips", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 218,
            Width = 240,
            Height = 6
        });
    }

    private static void FindDarkKnightIds()
    {
        if (darkKnightIdsFound)
            return;

        hardSlashId = TrackerPresets.FindAction("Hard Slash", DarkKnightJobId);
        syphonStrikeId = TrackerPresets.FindAction("Syphon Strike", DarkKnightJobId);
        unleashId = TrackerPresets.FindAction("Unleash", DarkKnightJobId);
        darkKnightIdsFound = true;
    }

    // The branch of the combo comes from the last action used: Hard Slash and Syphon Strike are the first two steps of three, Unleash the first of two.
    private static (int Length, int Done) ReadDarkKnightCombo(ComboSnapshot? combo)
    {
        FindDarkKnightIds();

        if (combo is not { Timer: > 0f })
            return (0, 0);

        if (combo.Action == hardSlashId)
            return (3, 1);

        if (combo.Action == syphonStrikeId)
            return (3, 2);

        if (combo.Action == unleashId)
            return (2, 1);

        return (0, 0);
    }

    // The steps used are full and the rest stay as background (no pulse). "steps" are the pips of the empty outline at the player's level (0: the combo is not learned yet and nothing is drawn).
    private void DrawDarkKnightCombo(DarkKnightGaugeSettings settings, int steps, int length, int done, bool aoe)
    {
        if (steps == 0 || !settings.ShowCombo || !LayoutManager.IsShownNow(DarkComboElement))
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

        DrawSlots(ImGui.GetBackgroundDrawList(), DarkComboElement, settings.ComboGapPx, GlobalColors.Current.Rounding, settings.BackgroundColor, settings.BorderColor, slots);
    }
}
