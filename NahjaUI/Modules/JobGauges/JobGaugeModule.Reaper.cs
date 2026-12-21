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

    // The side auras (two arcs, one at each side of the character; the images are 360 x 768). Each one is the ABILITY that is ready to press, not the buff that is tracked:
    // Enshroud (Ideal Host, 30 s), Plentiful Harvest (Immortal Sacrifice without Bloodsown Circle, 30 s), Sacrificium (Oblatio, 30 s) and Perfectio (Perfectio Parata, 30 s).
    // There are never more than two at once and they share two lanes that hang from the same point (the box of the element): the first one that is on takes the inner lane
    // (the width of the box) and, if there is already one, the next one takes the outer lane, 90 pixels wider. They work as a timer, like the Paladin's.
    private const float ReaperSideAspect = 360f / 768f;
    private const float ReaperSideSeconds = 30f;
    private const float ReaperOuterLaneExtra = 90f;

    // The slots: 0 Enshroud, 1 Sacrificium, 2 Perfectio, 3 Plentiful Harvest.
    private static readonly string[] ReaperSideArt = { "enshroud", "sacrificium", "perfectio", "plentiful_harvest" };

    // When more than two are on, the ones that matter most stay: the end of the chain first (Perfectio, Sacrificium), then Plentiful Harvest and, last, Enshroud.
    private static readonly int[] ReaperSidePriority = { 2, 1, 3, 0 };

    private static HashSet<uint>? idealHostIds;
    private static HashSet<uint>? oblatioIds;
    private static HashSet<uint>? perfectioParataIds;
    private static HashSet<uint>? immortalSacrificeIds;
    private static HashSet<uint>? bloodsownCircleIds;

    // The state of the timer of each aura: 0 Enshroud, 1 Sacrificium, 2 Perfectio, 3 Plentiful Harvest.
    private readonly long[] reaperFirstSeen = new long[4];
    private readonly bool[] reaperTimeKnown = new bool[4];
    private readonly float[] reaperLastRemaining = new float[4];

    // The lane each slot has now (0 inner, 1 outer, -1 off). It is kept while the aura lasts, so it does not jump when another one comes and goes.
    private readonly int[] reaperLane = { -1, -1, -1, -1 };

    public LayoutElement ReaperComboElement { get; private set; } = null!;

    public LayoutElement EnhancedHarpeElement { get; private set; } = null!;

    // The box of the side auras (the inner lane): the outer lane hangs from the same point and is 90 pixels wider.
    public LayoutElement ReaperInnerAuraElement { get; private set; } = null!;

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
        EnhancedHarpeElement = plugin.Layout.Register("gauge.rpr.enhancedharpe", "Reaper aura (Enhanced Harpe)", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 0,
            Width = 150,
            Height = 90
        });

        // The side auras: one box, 390 wide (the inner lane); the outer lane is drawn from the same point, 90 pixels wider.
        ReaperInnerAuraElement = plugin.Layout.Register("gauge.rpr.aura1", "Reaper side auras (Plentiful Harvest / Ideal Host / Sacrificium / Perfectio)", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 120,
            Width = 390,
            Height = 180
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

    // The aura above the character: only Enhanced Harpe now (the next Harpe is instant). A timer, like Last Dance. A sample while the page is open or the elements are unlocked, so it can be placed.
    private void DrawEnhancedHarpeAura(ReaperGaugeSettings settings, UnitSnapshot? player, uint previewJob, bool unlock, bool isReaper)
    {
        if (!settings.ShowEnhancedHarpeAura)
            return;

        var shown = previewJob == ReaperJobId || (isReaper && (unlock || player is not null));
        if (!shown)
            return;

        var sample = previewJob == ReaperJobId || unlock || player is null;
        var fraction = 1f;
        var on = sample;

        if (!sample)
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

        if (on)
            Cover(sample, () => DrawEnhancedHarpeArch(settings, "harpe", fraction), EnhancedHarpeElement);
    }

    // The side auras of the Reaper, at most two at once: the first one that is on takes the inner lane and the next one the outer lane. The art is the ability to press,
    // the buff is only what is tracked. With more than two on, the ones that matter most stay (ReaperSidePriority).
    private void DrawReaperSideAuras(ReaperGaugeSettings settings, UnitSnapshot? player, uint previewJob, bool unlock, bool isReaper)
    {
        var enabled = new[] { settings.ShowIdealHostAura, settings.ShowSacrificiumAura, settings.ShowPerfectioParataAura, settings.ShowPlentifulHarvestAura };
        if (!enabled[0] && !enabled[1] && !enabled[2] && !enabled[3])
            return;

        var shown = previewJob == ReaperJobId || (isReaper && (unlock || player is not null));
        if (!shown)
            return;

        var sample = previewJob == ReaperJobId || unlock || player is null;
        var active = new bool[4];
        var fractions = new[] { 1f, 1f, 1f, 1f };

        if (sample)
        {
            // The preview shows two at a time (one in each lane) and changes them every four seconds, so both lanes can be placed.
            var arts = new List<int>(4);
            for (var i = 0; i < 4; i++)
            {
                if (enabled[i])
                    arts.Add(i);
            }

            var first = (int)(Environment.TickCount64 / 4000 % arts.Count);
            active[arts[first]] = true;
            if (arts.Count > 1)
                active[arts[(first + 1) % arts.Count]] = true;

            for (var i = 0; i < 4; i++)
                reaperLane[i] = -1;

            // The lane of the sample: the first one in the list order is the inner one.
            var lane = 0;
            for (var i = 0; i < 4; i++)
            {
                if (active[i])
                    reaperLane[i] = lane++;
            }
        }
        else
        {
            idealHostIds ??= StatusIdsNamed("Ideal Host");
            oblatioIds ??= StatusIdsNamed("Oblatio");
            perfectioParataIds ??= StatusIdsNamed("Perfectio Parata");
            immortalSacrificeIds ??= StatusIdsNamed("Immortal Sacrifice");
            bloodsownCircleIds ??= StatusIdsNamed("Bloodsown Circle");

            var ids = new[] { idealHostIds, oblatioIds, perfectioParataIds, immortalSacrificeIds };
            var times = new float[4];

            for (var i = 0; i < 4; i++)
                active[i] = enabled[i] && TryStatusTime(player!, ids[i], out times[i]);

            // Plentiful Harvest can be used: Immortal Sacrifice is on and Bloodsown Circle is not.
            if (active[3] && HasAnyStatus(player!, bloodsownCircleIds))
                active[3] = false;

            // At most two: the ones that matter most.
            var kept = 0;
            foreach (var slot in ReaperSidePriority)
            {
                if (!active[slot])
                    continue;

                if (kept >= 2)
                    active[slot] = false;
                else
                    kept++;
            }

            // The lanes: the ones that are on keep theirs; a new one takes the first free lane; alone, an aura is always the inner one.
            var used = new bool[2];
            for (var i = 0; i < 4; i++)
            {
                if (!active[i])
                {
                    reaperLane[i] = -1;
                    ResetReaperTimer(i);
                }
                else if (kept == 1)
                {
                    reaperLane[i] = 0;
                }
            }

            if (kept == 2)
            {
                for (var i = 0; i < 4; i++)
                {
                    if (active[i] && reaperLane[i] >= 0)
                        used[reaperLane[i]] = true;
                }

                for (var i = 0; i < 4; i++)
                {
                    if (!active[i] || reaperLane[i] >= 0)
                        continue;

                    reaperLane[i] = used[0] ? 1 : 0;
                    used[reaperLane[i]] = true;
                }
            }

            for (var i = 0; i < 4; i++)
            {
                if (active[i])
                    fractions[i] = ReaperTimer(i, times[i]);
            }
        }

        for (var i = 0; i < 4; i++)
        {
            if (!active[i] || reaperLane[i] < 0)
                continue;

            var art = ReaperSideArt[i];
            var fraction = fractions[i];
            var outer = reaperLane[i] == 1;
            Cover(sample, () => DrawReaperSide(settings, art, fraction, outer), ReaperInnerAuraElement);
        }
    }

    // The time of the status in the list of the player, if it is on.
    private static bool TryStatusTime(UnitSnapshot player, HashSet<uint> ids, out float remaining)
    {
        foreach (var status in player.Statuses)
        {
            if (ids.Contains(status.Id))
            {
                remaining = status.RemainingTime;
                return true;
            }
        }

        remaining = 0f;
        return false;
    }

    private float ReaperTimer(int slot, float remaining)
        => TimedFraction(remaining, ReaperSideSeconds, ref reaperFirstSeen[slot], ref reaperTimeKnown[slot], ref reaperLastRemaining[slot]);

    private void ResetReaperTimer(int slot)
    {
        reaperFirstSeen[slot] = 0;
        reaperTimeKnown[slot] = false;
        reaperLastRemaining[slot] = 0f;
    }

    // Two arcs, one at each side of the character: the desaturated arcs are always there and the arcs in color shrink from the top down while the seconds run out.
    // The outer lane is the same box, 45 pixels wider at each side.
    private void DrawReaperSide(ReaperGaugeSettings settings, string art, float fraction, bool outer)
    {
        if (!LayoutManager.IsShownNow(ReaperInnerAuraElement)
            || !auraTextures.TryGetValue($"{art}_left", out var left)
            || !auraTextures.TryGetValue($"{art}_right", out var right)
            || !auraTextures.TryGetValue($"{art}_left_gray", out var leftGray)
            || !auraTextures.TryGetValue($"{art}_right_gray", out var rightGray))
            return;

        var (pos, size) = LayoutManager.GetRect(ReaperInnerAuraElement.Layout);
        if (size.X < 2f || size.Y < 2f)
            return;

        if (outer)
        {
            pos.X -= ReaperOuterLaneExtra / 2f;
            size.X += ReaperOuterLaneExtra;
        }

        var width = MathF.Min(MathF.Round(size.Y * ReaperSideAspect), MathF.Round(size.X / 2f));
        var tint = ImGui.GetColorU32(new Vector4(1f, 1f, 1f, Math.Clamp(settings.EnhancedHarpeAuraOpacity, 0f, 1f)));
        var end = pos + size;
        var drawList = ImGui.GetBackgroundDrawList();

        var leftMax = new Vector2(pos.X + width, end.Y);
        var rightMin = new Vector2(end.X - width, pos.Y);

        drawList.AddImage(leftGray.Handle, pos, leftMax, new Vector2(1f, 0f), new Vector2(0f, 1f), DepletedTint(tint));
        drawList.AddImage(rightGray.Handle, rightMin, end, new Vector2(0f, 0f), new Vector2(1f, 1f), DepletedTint(tint));

        // The part in color is what is left of the time: its top edge goes down as the seconds run out.
        var top = end.Y - size.Y * Math.Clamp(fraction, 0f, 1f);

        drawList.PushClipRect(new Vector2(pos.X, top), leftMax, true);
        drawList.AddImage(left.Handle, pos, leftMax, new Vector2(1f, 0f), new Vector2(0f, 1f), tint);
        drawList.PopClipRect();

        drawList.PushClipRect(new Vector2(rightMin.X, top), end, true);
        drawList.AddImage(right.Handle, rightMin, end, new Vector2(0f, 0f), new Vector2(1f, 1f), tint);
        drawList.PopClipRect();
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

        drawList.AddImage(gray.Handle, min, max, new Vector2(0f, 0f), new Vector2(1f, 1f), DepletedTint(tint));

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
        var (readLength, readDone) = sample ? (phase == 3 ? (2, 1) : (3, 2)) : ReadReaperCombo(snapshot.Combo);
        // Waxing Slice (level 5), Infernal Slice (30) and Nightmare Scythe (45): what is not learned yet has no pip.
        var (steps, length, done, aoe) = LimitComboToLevel(sample ? 100 : (int)player!.Level, readLength, readDone, 5, 30, 45);
        var reaver = sample ? (phase == 1 ? 1 : phase == 2 ? 1 | 4 : -1) : ReadReaperReaver(player!);
        Cover(sample, () => DrawReaperCombo(settings, steps, length, done, aoe, reaver), ReaperComboElement);
    }

    // The steps used are full and the rest stay as background (no pulse: in the heat of combat a blinking pip is hard to tell from a lit one). With two pips (the area combo) each one is wider than with three.
    private void DrawReaperCombo(ReaperGaugeSettings settings, int steps, int length, int done, bool aoe, int reaver)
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
            if (plugin.Configuration.JobGauges.ComboFromRight)
                Array.Reverse(reaverSlots);

            DrawSlots(ImGui.GetBackgroundDrawList(), ReaperComboElement, settings.ComboGapPx, GlobalColors.Current.Rounding, GlobalColors.Current.Background, GlobalColors.Current.Border, reaverSlots);
            return;
        }

        if (steps == 0 || (length == 0 && !settings.ShowComboOutline))
            return;

        // The area combo has its own color.
        var stepColor = aoe ? settings.AoeColor : settings.ComboColor;
        var slots = new Vector4?[length == 0 ? steps : length];
        for (var i = 0; i < done && i < slots.Length; i++)
            slots[i] = stepColor;

        // The combo can start from the right side (the player's first key is on the right).
        if (plugin.Configuration.JobGauges.ComboFromRight)
            Array.Reverse(slots);

        DrawSlots(ImGui.GetBackgroundDrawList(), ReaperComboElement, settings.ComboGapPx, GlobalColors.Current.Rounding, GlobalColors.Current.Background, GlobalColors.Current.Border, slots);
    }
}
