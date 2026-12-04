using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using NahjaUI.Core.Layout;
using NahjaUI.Core.Ui;
using NahjaUI.Game;
using NahjaUI.Modules.Trackers;

namespace NahjaUI.Modules.JobGauges;

/// <summary>
/// The combo pips of the Reaper, like the Paladin's: 1, 2 and 3 pips for Slice, Waxing Slice and Infernal Slice; with Spinning Scythe and Nightmare Scythe
/// the combo has only two pips, each one as wide as half of the bar. It comes from the last action of the combo that the game reports.
/// With Soul Reaver or Executioner on, the combo gives way to two pips of another colour: left Gallows, right Gibbet, lit when it is the enhanced one.
/// Enshrouded does the same with Cross Reaping (left, rear like Gallows) and Void Reaping (right, flank like Gibbet), in a third colour.
/// The rest of the Reaper gauge (Soul and Shroud) is the generic one.
/// </summary>
internal sealed partial class JobGaugeModule
{
    // The longest combo (Slice, Waxing Slice, Infernal Slice): the pips that the empty outline shows.
    private const int ReaperComboMaxSteps = 3;

    private static bool reaperIdsFound;
    private static uint sliceId;
    private static uint waxingSliceId;
    private static uint spinningScytheId;

    // Soul Reaver (Blood Stalk, Grim Swathe) and Executioner (Gluttony): the next button is Gibbet, Gallows or Guillotine. Enhanced Gallows / Enhanced Gibbet say which of the two is the right one.
    private static HashSet<uint>? reaverIds;
    private static HashSet<uint>? enhancedGallowsIds;
    private static HashSet<uint>? enhancedGibbetIds;
    private static HashSet<uint>? enshroudedIds;
    private static HashSet<uint>? enhancedCrossIds;
    private static HashSet<uint>? enhancedVoidIds;

    // The width of the Enhanced Harpe arch over its height (the image is 960 x 360, like every top aura) and the duration of the status (the time left over this is the part in color).
    private const float EnhancedHarpeAspect = 960f / 360f;
    private const float EnhancedHarpeSeconds = 10f;

    private static HashSet<uint>? enhancedHarpeIds;
    private long enhancedHarpeFirstSeen;
    private bool enhancedHarpeTimeKnown;
    private float enhancedHarpeLastRemaining;

    // Ideal Host (Plentiful Harvest gives it; the next Enshroud costs no Shroud): 30 seconds. It goes after Plentiful Harvest and before Enhanced Harpe.
    private const float IdealHostSeconds = 30f;

    private static HashSet<uint>? idealHostIds;
    private long idealHostFirstSeen;
    private bool idealHostTimeKnown;
    private float idealHostLastRemaining;

    // Perfectio Parata (Communio gives it only if Perfectio Occulta, the hidden buff of Plentiful Harvest, is on; it lets you use Perfectio): 30 seconds. It goes first of all.
    private const float PerfectioParataSeconds = 30f;

    private static HashSet<uint>? perfectioParataIds;
    private long perfectioParataFirstSeen;
    private bool perfectioParataTimeKnown;
    private float perfectioParataLastRemaining;

    // Plentiful Harvest can be used (Immortal Sacrifice on, Bloodsown Circle off): 30 seconds, the life of Immortal Sacrifice. It has the box of Enhanced Harpe and goes first.
    private const float PlentifulHarvestSeconds = 30f;

    private static HashSet<uint>? immortalSacrificeIds;
    private static HashSet<uint>? bloodsownCircleIds;
    private long plentifulHarvestFirstSeen;
    private bool plentifulHarvestTimeKnown;
    private float plentifulHarvestLastRemaining;

    public LayoutElement ReaperComboElement { get; private set; } = null!;

    public LayoutElement EnhancedHarpeElement { get; private set; } = null!;

    private void RegisterReaperComboElement()
    {
        ReaperComboElement = plugin.Layout.Register("gauge.rpr.combo", "Reaper combo pips", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 244,
            Width = 240,
            Height = 6
        });

        // Above the character, like the arch of Thunderhead (the two jobs never meet).
        EnhancedHarpeElement = plugin.Layout.Register("gauge.rpr.enhancedharpe", "Reaper aura (Perfectio Parata / Plentiful Harvest / Ideal Host / Enhanced Harpe)", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 0,
            Width = 150,
            Height = 90
        });
    }

    private static void FindReaperIds()
    {
        if (reaperIdsFound)
            return;

        sliceId = TrackerPresets.FindAction("Slice", ReaperJobId);
        waxingSliceId = TrackerPresets.FindAction("Waxing Slice", ReaperJobId);
        spinningScytheId = TrackerPresets.FindAction("Spinning Scythe", ReaperJobId);
        reaperIdsFound = true;
    }

    // The branch of the combo comes from the last action used: Slice and Waxing Slice are the first two steps of three, Spinning Scythe the first of two.
    private static (int Length, int Done) ReadReaperCombo(ComboSnapshot? combo)
    {
        FindReaperIds();

        if (combo is not { Timer: > 0f })
            return (0, 0);

        if (combo.Action == sliceId)
            return (3, 1);

        if (combo.Action == waxingSliceId)
            return (3, 2);

        if (combo.Action == spinningScytheId)
            return (2, 1);

        return (0, 0);
    }

    // The aura above the character: Perfectio Parata goes first, then Ideal Host (the buff that Plentiful Harvest gives), then Plentiful Harvest (Immortal Sacrifice on and Bloodsown Circle off,
    // so the ability can be used), then Enhanced Harpe: the reverse of the order of the menu (the order of learning). All of them are timers, like Last Dance. A sample while the page is open or the elements are unlocked, so it can be placed
    // (with several on, it shows one after the other).
    private void DrawEnhancedHarpeAura(ReaperGaugeSettings settings, UnitSnapshot? player, uint previewJob, bool unlock, bool isReaper)
    {
        if (!settings.ShowEnhancedHarpeAura && !settings.ShowPlentifulHarvestAura && !settings.ShowIdealHostAura && !settings.ShowPerfectioParataAura)
            return;

        var shown = previewJob == ReaperJobId || (isReaper && (unlock || player is not null));
        if (!shown)
            return;

        var sample = previewJob == ReaperJobId || unlock || player is null;
        var fraction = 1f;
        var art = "enhanced_harpe";
        var on = sample;

        if (sample)
        {
            var arts = new List<string>(4);
            if (settings.ShowEnhancedHarpeAura)
                arts.Add("enhanced_harpe");
            if (settings.ShowPlentifulHarvestAura)
                arts.Add("plentiful_harvest");
            if (settings.ShowIdealHostAura)
                arts.Add("ideal_host");
            if (settings.ShowPerfectioParataAura)
                arts.Add("perfectio_parata");

            art = arts[(int)(Environment.TickCount64 / 4000 % arts.Count)];
        }
        else
        {
            // Perfectio Parata: the buff of Communio.
            if (settings.ShowPerfectioParataAura)
            {
                perfectioParataIds ??= StatusIdsNamed("Perfectio Parata");

                foreach (var status in player!.Statuses)
                {
                    if (perfectioParataIds.Contains(status.Id))
                    {
                        fraction = TimedFraction(status.RemainingTime, PerfectioParataSeconds, ref perfectioParataFirstSeen, ref perfectioParataTimeKnown, ref perfectioParataLastRemaining);
                        art = "perfectio_parata";
                        on = true;
                        break;
                    }
                }

                if (!on)
                {
                    perfectioParataFirstSeen = 0;
                    perfectioParataTimeKnown = false;
                    perfectioParataLastRemaining = 0f;
                }
            }

            // Ideal Host: the buff of Plentiful Harvest.
            if (!on && settings.ShowIdealHostAura)
            {
                idealHostIds ??= StatusIdsNamed("Ideal Host");

                foreach (var status in player!.Statuses)
                {
                    if (idealHostIds.Contains(status.Id))
                    {
                        fraction = TimedFraction(status.RemainingTime, IdealHostSeconds, ref idealHostFirstSeen, ref idealHostTimeKnown, ref idealHostLastRemaining);
                        art = "ideal_host";
                        on = true;
                        break;
                    }
                }

                if (!on)
                {
                    idealHostFirstSeen = 0;
                    idealHostTimeKnown = false;
                    idealHostLastRemaining = 0f;
                }
            }

            // Plentiful Harvest: Immortal Sacrifice is on and Bloodsown Circle is not.
            if (!on && settings.ShowPlentifulHarvestAura)
            {
                immortalSacrificeIds ??= StatusIdsNamed("Immortal Sacrifice");
                bloodsownCircleIds ??= StatusIdsNamed("Bloodsown Circle");

                if (!HasAnyStatus(player!, bloodsownCircleIds))
                {
                    foreach (var status in player!.Statuses)
                    {
                        if (immortalSacrificeIds.Contains(status.Id))
                        {
                            fraction = TimedFraction(status.RemainingTime, PlentifulHarvestSeconds, ref plentifulHarvestFirstSeen, ref plentifulHarvestTimeKnown, ref plentifulHarvestLastRemaining);
                            art = "plentiful_harvest";
                            on = true;
                            break;
                        }
                    }
                }

                if (!on)
                {
                    plentifulHarvestFirstSeen = 0;
                    plentifulHarvestTimeKnown = false;
                    plentifulHarvestLastRemaining = 0f;
                }
            }

            if (!on && settings.ShowEnhancedHarpeAura)
            {
                enhancedHarpeIds ??= StatusIdsNamed("Enhanced Harpe");

                foreach (var status in player!.Statuses)
                {
                    if (enhancedHarpeIds.Contains(status.Id))
                    {
                        fraction = TimedFraction(status.RemainingTime, EnhancedHarpeSeconds, ref enhancedHarpeFirstSeen, ref enhancedHarpeTimeKnown, ref enhancedHarpeLastRemaining);
                        on = true;
                        break;
                    }
                }

                if (!on)
                {
                    enhancedHarpeFirstSeen = 0;
                    enhancedHarpeTimeKnown = false;
                    enhancedHarpeLastRemaining = 0f;
                }
            }
        }

        if (on)
            Cover(sample, () => DrawEnhancedHarpeArch(settings, art, fraction), EnhancedHarpeElement);
    }

    // The desaturated arch is always there and the arch in color is cut from the right toward the left while the seconds run out. Both arches have the same size.
    private void DrawEnhancedHarpeArch(ReaperGaugeSettings settings, string art, float fraction)
    {
        if (!LayoutManager.IsShownNow(EnhancedHarpeElement)
            || !auraTextures.TryGetValue(art, out var texture) || !auraTextures.TryGetValue($"{art}_gray", out var gray))
            return;

        var (pos, size) = LayoutManager.GetRect(EnhancedHarpeElement.Layout);
        if (size.X < 2f || size.Y < 2f)
            return;

        var width = MathF.Min(size.X, MathF.Round(size.Y * EnhancedHarpeAspect));
        var height = MathF.Round(width / EnhancedHarpeAspect);
        var min = new Vector2(MathF.Round(pos.X + (size.X - width) / 2f), MathF.Round(pos.Y + (size.Y - height) / 2f));

        var tint = ImGui.GetColorU32(new Vector4(1f, 1f, 1f, Math.Clamp(settings.EnhancedHarpeAuraOpacity, 0f, 1f)));
        var max = min + new Vector2(width, height);
        var drawList = ImGui.GetBackgroundDrawList();

        drawList.AddImage(gray.Handle, min, max, new Vector2(0f, 0f), new Vector2(1f, 1f), tint);

        if (fraction <= 0f)
            return;

        var colorEnd = min.X + width * Math.Clamp(fraction, 0f, 1f);

        drawList.PushClipRect(min, new Vector2(colorEnd, max.Y), true);
        drawList.AddImage(texture.Handle, min, max, new Vector2(0f, 0f), new Vector2(1f, 1f), tint);
        drawList.PopClipRect();
    }

    private static bool HasAnyStatus(UnitSnapshot player, HashSet<uint> ids)
    {
        foreach (var status in player.Statuses)
        {
            if (ids.Contains(status.Id))
                return true;
        }

        return false;
    }

    // While Soul Reaver or Executioner is on, or while Enshrouded, the combo is not the next button: two pips, the left one for Gallows (Cross Reaping in Enshroud, the rear one) and the right
    // one for Gibbet (Void Reaping, the flank one). The pip of the one that is enhanced is lit (1 left, 2 right); when neither is enhanced both buttons are right and both pips are lit (3).
    // Enshrouded adds 4 (another colour). -1: neither.
    private static int ReadReaperReaver(UnitSnapshot player)
    {
        if (reaverIds is null)
        {
            reaverIds = StatusIdsNamed("Soul Reaver");
            reaverIds.UnionWith(StatusIdsNamed("Executioner"));
            enhancedGallowsIds = StatusIdsNamed("Enhanced Gallows");
            enhancedGibbetIds = StatusIdsNamed("Enhanced Gibbet");
            enshroudedIds = StatusIdsNamed("Enshrouded");
            enhancedCrossIds = StatusIdsNamed("Enhanced Cross Reaping");
            enhancedVoidIds = StatusIdsNamed("Enhanced Void Reaping");
        }

        // In Enshroud the buttons of Soul Reaver are replaced by Void Reaping and Cross Reaping.
        if (HasAnyStatus(player, enshroudedIds!))
        {
            if (HasAnyStatus(player, enhancedCrossIds!))
                return 1 | 4;

            return (HasAnyStatus(player, enhancedVoidIds!) ? 2 : 3) | 4;
        }

        if (!HasAnyStatus(player, reaverIds))
            return -1;

        if (HasAnyStatus(player, enhancedGallowsIds!))
            return 1;

        return HasAnyStatus(player, enhancedGibbetIds!) ? 2 : 3;
    }

    // The pips go with the generic gauge of the Reaper: they follow its "Active" switch. In the preview of the menu or with the elements unlocked they show two of three steps.
    private void DrawReaperComboPips(GameSnapshot snapshot, UnitSnapshot? player, uint previewJob, bool unlock, bool isReaper)
    {
        if (!plugin.Configuration.JobGauges.Extra.For("RPR").Enabled)
            return;

        var live = player is not null && player.JobId == ReaperJobId;
        if (!live && previewJob != ReaperJobId && !(unlock && isReaper))
            return;

        var settings = plugin.Configuration.JobGauges.Reaper;
        var sample = !live || unlock;
        // The preview shows each state for four seconds: the combo, then Soul Reaver, Enshroud (with the left pip lit) and the area combo.
        var phase = (int)(Environment.TickCount64 / 4000 % 4);
        var (length, done) = sample ? (phase == 3 ? (2, 1) : (3, 2)) : ReadReaperCombo(snapshot.Combo);
        var reaver = sample ? (phase == 1 ? 1 : phase == 2 ? 1 | 4 : -1) : ReadReaperReaver(player!);
        Cover(sample, () => DrawReaperCombo(settings, length, done, reaver), ReaperComboElement);
    }

    // The steps used are full and the rest stay as background (no pulse: in the heat of combat a blinking pip is hard to tell from a lit one). With two pips (the area combo) each one is wider than with three.
    private void DrawReaperCombo(ReaperGaugeSettings settings, int length, int done, int reaver)
    {
        if (!settings.ShowCombo || !LayoutManager.IsShownNow(ReaperComboElement))
            return;

        // Soul Reaver or Enshroud: two pips in their own colour (the left one for Gallows or Cross Reaping, the right one for Gibbet or Void Reaping), instead of the combo.
        if (reaver >= 0)
        {
            var reaverColor = (reaver & 4) != 0 ? settings.EnshroudColor : settings.ReaverColor;
            var reaverSlots = new Vector4?[2];
            reaverSlots[0] = (reaver & 1) != 0 ? reaverColor : null;
            reaverSlots[1] = (reaver & 2) != 0 ? reaverColor : null;
            DrawSlots(ImGui.GetBackgroundDrawList(), ReaperComboElement, settings.ComboGapPx, GlobalColors.Current.Rounding, GlobalColors.Current.Background, GlobalColors.Current.Border, reaverSlots);
            return;
        }

        if (length == 0 && !settings.ShowComboOutline)
            return;

        // Two steps is the area combo: its own color.
        var stepColor = length == 2 ? settings.AoeColor : settings.ComboColor;
        var slots = new Vector4?[length == 0 ? ReaperComboMaxSteps : length];
        for (var i = 0; i < done && i < slots.Length; i++)
            slots[i] = stepColor;

        DrawSlots(ImGui.GetBackgroundDrawList(), ReaperComboElement, settings.ComboGapPx, GlobalColors.Current.Rounding, GlobalColors.Current.Background, GlobalColors.Current.Border, slots);
    }
}
