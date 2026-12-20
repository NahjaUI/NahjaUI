using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using NahjaUI.Core.Layout;
using NahjaUI.Core.Ui;
using NahjaUI.Game;
using NahjaUI.Modules.Trackers;

namespace NahjaUI.Modules.JobGauges;

/// <summary>
/// The combo pips of the Dragoon, like the Reaper's but longer: the single-target combo has five pips (True Thrust, then Vorpal Thrust or Disembowel, then Full Thrust or Chaos Thrust,
/// then Fang and Claw or Wheeling Thrust, then Drakesbane) and the area combo three (Doom Spike, Sonic Thrust, Coerthan Torment). The two single-target lines share the pips: the
/// pip count says where you are and the color says which line (the Disembowel one has its own color from its second step). It comes from the last action of the combo that the game reports; the upgrades (Raiden Thrust, Lance Barrage, Spiral Blow,
/// Heavens' Thrust, Chaotic Spring, Draconian Fury) count like the actions they replace. The last step (Drakesbane, Coerthan Torment) ends the combo, so the pips go empty after it.
/// The pips follow the level (see claude/norma-combo-tracker-por-nivel.md): nothing before Vorpal Thrust, then 2, 3, 4 and 5 pips as the combo is learned.
/// The colors come from the game's simple gauge (see claude/norma-color-combo-tracker-por-job.md). The rest of the Dragoon gauge is the generic one.
/// </summary>
internal sealed partial class JobGaugeModule
{
    // The levels at which the single-target combo gets its steps (Vorpal Thrust, Full Thrust, Fang and Claw, Drakesbane; the other line is never longer) and the area one (Sonic Thrust, Coerthan Torment).
    private const int DragoonSecondStepLevel = 4;
    private const int DragoonThirdStepLevel = 26;
    private const int DragoonFourthStepLevel = 56;
    private const int DragoonFifthStepLevel = 64;
    private const int DragoonAoeSecondStepLevel = 62;
    private const int DragoonAoeThirdStepLevel = 72;

    private const int DragoonComboMaxSteps = 5;

    private static bool dragoonIdsFound;
    private static uint[] dragoonStep1Ids = Array.Empty<uint>();

    // The two single-target lines: A is the Vorpal Thrust one (Vorpal Thrust or Lance Barrage, Full Thrust or Heavens' Thrust, Fang and Claw) and B the Disembowel one
    // (Disembowel or Spiral Blow, Chaos Thrust or Chaotic Spring, Wheeling Thrust). They look alike until the second step, which says which one you are in.
    private static uint[] dragoonStep2AIds = Array.Empty<uint>();
    private static uint[] dragoonStep3AIds = Array.Empty<uint>();
    private static uint[] dragoonStep4AIds = Array.Empty<uint>();
    private static uint[] dragoonStep2BIds = Array.Empty<uint>();
    private static uint[] dragoonStep3BIds = Array.Empty<uint>();
    private static uint[] dragoonStep4BIds = Array.Empty<uint>();
    private static uint[] dragoonAoeStep1Ids = Array.Empty<uint>();
    private static uint[] dragoonAoeStep2Ids = Array.Empty<uint>();

    public LayoutElement DragoonComboElement { get; private set; } = null!;

    private void RegisterDragoonComboElement()
    {
        DragoonComboElement = plugin.Layout.Register("gauge.drg.combo", "Dragoon combo pips", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 195,
            Width = 240,
            Height = 6
        });
    }

    private static uint[] FindDragoonIds(params string[] names)
    {
        var ids = new uint[names.Length];
        for (var i = 0; i < names.Length; i++)
            ids[i] = TrackerPresets.FindAction(names[i], DragoonJobId);

        return ids;
    }

    private static void FindDragoonComboIds()
    {
        if (dragoonIdsFound)
            return;

        dragoonStep1Ids = FindDragoonIds("True Thrust", "Raiden Thrust");
        dragoonStep2AIds = FindDragoonIds("Vorpal Thrust", "Lance Barrage");
        dragoonStep3AIds = FindDragoonIds("Full Thrust", "Heavens' Thrust");
        dragoonStep4AIds = FindDragoonIds("Fang and Claw");
        dragoonStep2BIds = FindDragoonIds("Disembowel", "Spiral Blow");
        dragoonStep3BIds = FindDragoonIds("Chaos Thrust", "Chaotic Spring");
        dragoonStep4BIds = FindDragoonIds("Wheeling Thrust");
        dragoonAoeStep1Ids = FindDragoonIds("Doom Spike", "Draconian Fury");
        dragoonAoeStep2Ids = FindDragoonIds("Sonic Thrust");
        dragoonIdsFound = true;
    }

    private static bool IsOneOf(uint action, uint[] ids)
    {
        foreach (var id in ids)
        {
            if (id != 0 && id == action)
                return true;
        }

        return false;
    }

    // The branch of the combo comes from the last action used: the single-target combo (Aoe false) is at the step of the last button, and from its second step on the line
    // (Second true: the Disembowel one) is known; the area one has two steps that come before its last one. The steps that end the combo (Drakesbane, Coerthan Torment)
    // leave no combo behind.
    private static (bool Aoe, int Done, bool Second) ReadDragoonCombo(ComboSnapshot? combo)
    {
        FindDragoonComboIds();

        if (combo is not { Timer: > 0f })
            return (false, 0, false);

        var action = combo.Action;
        if (IsOneOf(action, dragoonStep1Ids))
            return (false, 1, false);

        if (IsOneOf(action, dragoonStep2AIds))
            return (false, 2, false);

        if (IsOneOf(action, dragoonStep3AIds))
            return (false, 3, false);

        if (IsOneOf(action, dragoonStep4AIds))
            return (false, 4, false);

        if (IsOneOf(action, dragoonStep2BIds))
            return (false, 2, true);

        if (IsOneOf(action, dragoonStep3BIds))
            return (false, 3, true);

        if (IsOneOf(action, dragoonStep4BIds))
            return (false, 4, true);

        if (IsOneOf(action, dragoonAoeStep1Ids))
            return (true, 1, false);

        if (IsOneOf(action, dragoonAoeStep2Ids))
            return (true, 2, false);

        return (false, 0, false);
    }

    /// <summary>How many pips the single-target combo has at this level: 0 (no gauge), 2, 3, 4 or 5.</summary>
    private static int DragoonStepsAtLevel(int level)
        => level < DragoonSecondStepLevel ? 0 : level < DragoonThirdStepLevel ? 2 : level < DragoonFourthStepLevel ? 3 : level < DragoonFifthStepLevel ? 4 : DragoonComboMaxSteps;

    /// <summary>How many pips the area combo has at this level: 0 until Sonic Thrust (then Doom Spike does not leave the single-target combo), 2 and 3.</summary>
    private static int DragoonAoeStepsAtLevel(int level)
        => level < DragoonAoeSecondStepLevel ? 0 : level < DragoonAoeThirdStepLevel ? 2 : 3;

    // What the combo read from the game looks like at this level: the pips of the outline (0 = nothing is drawn), the length of the combo (0 = none), the steps done and whether it is the area one.
    private static (int Steps, int Length, int Done, bool Aoe) LimitDragoonComboToLevel(int level, bool aoe, int done)
    {
        var steps = DragoonStepsAtLevel(level);
        if (steps == 0)
            return (0, 0, 0, false);

        if (done == 0)
            return (steps, 0, 0, false);

        if (aoe)
        {
            // Until the second step of the area combo is learned its first action does not switch to the area combo (the gauge stays on the single-target one).
            var aoeSteps = DragoonAoeStepsAtLevel(level);
            // The last step that can be pressed at this level ends the combo: the pips go out (the next hit starts it again).
            return aoeSteps == 0 || done >= aoeSteps ? (steps, 0, 0, false) : (steps, aoeSteps, done, true);
        }

        // Same for the single-target combo cut short by the level (two, three or four pips): the last step that can be pressed empties the pips.
        return done >= steps ? (steps, 0, 0, false) : (steps, steps, done, false);
    }

    // The pips go with the generic gauge of the Dragoon: they follow its "Active" switch. In the preview of the menu or with the elements unlocked they show the single-target
    // combo at three of five steps, and every few seconds the area one at two of three.
    private void DrawDragoonComboPips(GameSnapshot snapshot, UnitSnapshot? player, uint previewJob, bool unlock, bool isDragoon)
    {
        if (!plugin.Configuration.JobGauges.Extra.For("DRG").Enabled)
            return;

        var live = player is not null && player.JobId == DragoonJobId;
        if (!live && previewJob != DragoonJobId && !(unlock && isDragoon))
            return;

        var settings = plugin.Configuration.JobGauges.Dragoon;
        var sample = !live || unlock;
        // The preview shows each state for four seconds: the Vorpal Thrust line, the Disembowel line and the area combo.
        var phase = (int)(Environment.TickCount64 / 4000 % 3);
        var (readAoe, readDone, second) = sample ? (phase == 2, phase == 2 ? 2 : 3, phase == 1) : ReadDragoonCombo(snapshot.Combo);
        var level = sample ? 100 : (int)player!.Level;
        var (steps, length, done, aoe) = LimitDragoonComboToLevel(level, readAoe, readDone);
        Cover(sample, () => DrawDragoonCombo(settings, steps, length, done, aoe, second), DragoonComboElement);
    }

    // The steps used are full and the rest stay as background (no pulse: in the heat of combat a blinking pip is hard to tell from a lit one). "steps" are the pips of the empty outline at the player's level.
    private void DrawDragoonCombo(DragoonGaugeSettings settings, int steps, int length, int done, bool aoe, bool second)
    {
        if (steps == 0 || !settings.ShowCombo || !LayoutManager.IsShownNow(DragoonComboElement))
            return;

        if (length == 0 && !settings.ShowComboOutline)
            return;

        var slots = new Vector4?[length == 0 ? steps : length];

        // One color for each combo: the Vorpal Thrust line (it is also the one of the first step, before the line is known), the Disembowel line and the area combo (every pip of a combo has the same color).
        var stepColor = aoe ? settings.AoeColor : second ? settings.DisembowelColor : settings.ComboPipColor;
        for (var i = 0; i < done && i < slots.Length; i++)
            slots[i] = stepColor;

        // The combo can start from the right side (the player's first key is on the right).
        if (plugin.Configuration.JobGauges.ComboFromRight)
            Array.Reverse(slots);

        DrawSlots(ImGui.GetBackgroundDrawList(), DragoonComboElement, settings.ComboGapPx, GlobalColors.Current.Rounding, GlobalColors.Current.Background, GlobalColors.Current.Border, slots);
    }
}
