namespace NahjaUI.Modules.JobGauges;

/// <summary>
/// What the combo pips show depends on what the character has learned. Without the second step of the single-target combo there is no combo gauge at all;
/// without its third step the combo has two pips; and until the second step of the area combo is learned its first action does not switch to the area combo
/// (the gauge stays on the single-target one).
/// </summary>
internal sealed partial class JobGaugeModule
{
    /// <summary>How many pips the combo has at this level: 0 (no gauge), 2 or 3.</summary>
    private static int ComboStepsAtLevel(int level, int secondStepLevel, int thirdStepLevel)
        => level < secondStepLevel ? 0 : level < thirdStepLevel ? 2 : 3;

    /// <summary>
    /// Adjusts the combo that was read from the game (length 3 = single target, 2 = area, 0 = none) to the level:
    /// the pips of the outline (0 = nothing is drawn), the length of the combo, the steps done and whether it is the area one.
    /// </summary>
    private static (int Steps, int Length, int Done, bool Aoe) LimitComboToLevel(int level, int length, int done, int secondStepLevel, int thirdStepLevel, int aoeSecondStepLevel)
    {
        var steps = ComboStepsAtLevel(level, secondStepLevel, thirdStepLevel);
        if (steps == 0)
            return (0, 0, 0, false);

        if (length == 2)
            return level >= aoeSecondStepLevel ? (steps, 2, done, true) : (steps, 0, 0, false);

        // When the level cuts the combo short (two pips before the third step is learned) the last step that can be pressed ends the combo: the game still reports it as a step
        // done, but the pips go out, as they do after the third hit with three pips, so it is clear that the next hit starts the combo again.
        if (length == 3)
            return done >= steps ? (steps, 0, 0, false) : (steps, steps, done, false);

        return (steps, 0, 0, false);
    }
}
