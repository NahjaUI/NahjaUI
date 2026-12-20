using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using NahjaUI.Core.Layout;
using NahjaUI.Core.Ui;
using NahjaUI.Game;
using NahjaUI.Modules.Trackers;

namespace NahjaUI.Modules.JobGauges;

/// <summary>
/// The combo pips of the Ninja, like the Dark Knight's: 1 and 2 pips for Spinning Edge and Gust Slash (the third step, Aeolian Edge or Armor Crush, ends the combo, so the pips go empty after it),
/// and with Death Blossom the combo has two pips (Death Blossom, Hakke Mujinsatsu). It comes from the last action of the combo that the game reports.
/// The pips follow the level (see claude/norma-combo-tracker-por-nivel.md): nothing before Gust Slash, two pips until Aeolian Edge, three from then on; Death Blossom does not switch to the area combo until Hakke Mujinsatsu is learned.
/// The colors are the gold of the frame of the game's simple gauge and an ice blue (see claude/norma-color-combo-tracker-por-job.md). The rest of the Ninja gauge is the generic one.
/// </summary>
internal sealed partial class JobGaugeModule
{
    // The levels at which the second and the third step of the single-target combo (Gust Slash, Aeolian Edge) and the second step of the area combo (Hakke Mujinsatsu) are learned.
    private const int NinjaSecondStepLevel = 4;
    private const int NinjaThirdStepLevel = 26;
    private const int NinjaAoeSecondStepLevel = 52;

    private static bool ninjaIdsFound;
    private static uint spinningEdgeId;
    private static uint gustSlashId;
    private static uint deathBlossomId;

    public LayoutElement NinjaComboElement { get; private set; } = null!;

    private void RegisterNinjaComboElement()
    {
        NinjaComboElement = plugin.Layout.Register("gauge.nin.combo", "Ninja combo pips", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 198,
            Width = 240,
            Height = 6
        });
    }

    private static void FindNinjaIds()
    {
        if (ninjaIdsFound)
            return;

        spinningEdgeId = TrackerPresets.FindAction("Spinning Edge", NinjaJobId);
        gustSlashId = TrackerPresets.FindAction("Gust Slash", NinjaJobId);
        deathBlossomId = TrackerPresets.FindAction("Death Blossom", NinjaJobId);
        ninjaIdsFound = true;
    }

    // The branch of the combo comes from the last action used: Spinning Edge and Gust Slash are the first two steps of three, Death Blossom the first of two.
    // The finishers (Aeolian Edge, Armor Crush, Hakke Mujinsatsu) leave no combo behind.
    private static (int Length, int Done) ReadNinjaCombo(ComboSnapshot? combo)
    {
        FindNinjaIds();

        if (combo is not { Timer: > 0f })
            return (0, 0);

        if (combo.Action == spinningEdgeId)
            return (3, 1);

        if (combo.Action == gustSlashId)
            return (3, 2);

        if (combo.Action == deathBlossomId)
            return (2, 1);

        return (0, 0);
    }

    // The pips go with the generic gauge of the Ninja: they follow its "Active" switch. In the preview of the menu or with the elements unlocked they show the single-target
    // combo at two of three steps, and every few seconds the area one at one of two.
    private void DrawNinjaComboPips(GameSnapshot snapshot, UnitSnapshot? player, uint previewJob, bool unlock, bool isNinja)
    {
        if (!plugin.Configuration.JobGauges.Extra.For("NIN").Enabled)
            return;

        var live = player is not null && player.JobId == NinjaJobId;
        if (!live && previewJob != NinjaJobId && !(unlock && isNinja))
            return;

        var settings = plugin.Configuration.JobGauges.Ninja;
        var sample = !live || unlock;
        var phase = (int)(Environment.TickCount64 / 4000 % 2);
        var (readLength, readDone) = sample ? (phase == 1 ? 2 : 3, phase == 1 ? 1 : 2) : ReadNinjaCombo(snapshot.Combo);
        var level = sample ? 100 : (int)player!.Level;
        var (steps, length, done, aoe) = LimitComboToLevel(level, readLength, readDone, NinjaSecondStepLevel, NinjaThirdStepLevel, NinjaAoeSecondStepLevel);
        Cover(sample, () => DrawNinjaCombo(settings, steps, length, done, aoe), NinjaComboElement);
    }

    // The steps used are full and the rest stay as background (no pulse). "steps" are the pips of the empty outline at the player's level (0: the combo is not learned yet and nothing is drawn).
    private void DrawNinjaCombo(NinjaGaugeSettings settings, int steps, int length, int done, bool aoe)
    {
        if (steps == 0 || !settings.ShowCombo || !LayoutManager.IsShownNow(NinjaComboElement))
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

        DrawSlots(ImGui.GetBackgroundDrawList(), NinjaComboElement, settings.ComboGapPx, GlobalColors.Current.Rounding, GlobalColors.Current.Background, GlobalColors.Current.Border, slots);
    }
}
