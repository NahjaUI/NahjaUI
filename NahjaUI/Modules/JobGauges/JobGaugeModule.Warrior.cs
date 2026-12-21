using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures.TextureWraps;
using NahjaUI.Core.Layout;
using NahjaUI.Core.Ui;
using NahjaUI.Game;
using NahjaUI.Modules.Trackers;

namespace NahjaUI.Modules.JobGauges;

/// <summary>
/// What the Warrior shows besides the Beast Gauge: the Inner Release pips, the flash of the Beast Gauge while
/// Nascent Chaos is on, the auras of Primal Rend and Primal Ruination (each one with its own place; they empty like a timer), and the pips of the combo. Everything comes from the statuses of the player
/// and the combo of the game.
/// </summary>
internal sealed partial class JobGaugeModule
{
    private const int InnerReleaseMaxStacks = 3;

    // The longest combo (Heavy Swing, Maim, Storm's Path or Storm's Eye): the pips that the empty outline shows.
    private const int ComboMaxSteps = 3;

    // The time that Primal Rend Ready and Primal Ruination Ready last when they start: the auras empty over it.
    private const float RendMaxSeconds = 30f;
    private const float RuinationMaxSeconds = 20f;
    private const float WrathMaxSeconds = 30f;

    // The width of an aura image over its height (the images are 360 x 768).
    private const float AuraAspect = 360f / 768f;

    // ComboLength is 0 while there is no combo of the Warrior going on; ComboDone is how many of its steps have been used.
    // RendSeconds and RuinationSeconds are the time left of each proc.
    private readonly record struct WarriorState(int InnerReleaseStacks, bool NascentChaos, bool RendReady, bool RuinationReady, float RendSeconds, float RuinationSeconds, int ComboLength, int ComboDone, bool WrathReady, float WrathSeconds, int ComboSteps, bool ComboAoe, float NascentSeconds);

    private static uint innerReleaseId;
    private static uint nascentChaosId;
    // What TimedFraction (the White Mage's file) needs for each proc: the game can list a new status before its time is filled in, and the aura
    // counts as full until it is. They are the same three values for every aura that empties with a timer.
    private static long rendFirstSeen;
    private static bool rendTimeKnown;
    private static float rendLastRemaining;
    private static long ruinationFirstSeen;
    private static bool ruinationTimeKnown;
    private static float ruinationLastRemaining;
    private static long wrathFirstSeen;
    private static bool wrathTimeKnown;
    private static float wrathLastRemaining;

    private static uint primalRendReadyId;
    private static uint primalRuinationReadyId;
    private static uint wrathfulId;
    private static uint heavySwingId;
    private static uint maimId;
    private static uint overpowerId;
    private static bool warriorIdsFound;

    // The wings, in color and desaturated, loaded from the plugin once. Each one is missing from the dictionary until it is ready (nothing is drawn meanwhile).
    private static readonly string[] AuraNames =
    {
        "primal_rend_left", "primal_rend_right", "primal_ruination_left", "primal_ruination_right",
        "primal_rend_left_gray", "primal_rend_right_gray", "primal_ruination_left_gray", "primal_ruination_right_gray",
        "wrathful", "wrathful_gray", "thunderhead", "firestarter_left", "firestarter_right", "paradox_left", "paradox_right",
        "sacred_sight_1_stacks_left", "sacred_sight_1_stacks_right", "sacred_sight_2_stacks_left", "sacred_sight_2_stacks_right",
        "sacred_sight_3_stacks_left", "sacred_sight_3_stacks_right",
        "sacred_sight_1_stacks_left_gray", "sacred_sight_1_stacks_right_gray", "sacred_sight_2_stacks_left_gray", "sacred_sight_2_stacks_right_gray",
        "sacred_sight_3_stacks_left_gray", "sacred_sight_3_stacks_right_gray",
        "free_cure", "free_cure_gray", "divine_grace", "divine_grace_gray", "barrage_arc_left", "barrage_arc_right", "barrage_arc_left_gray", "barrage_arc_right_gray", "hawks_eye_arc_left", "hawks_eye_arc_right", "hawks_eye_arc_left_gray", "hawks_eye_arc_right_gray",
        "blast_arrow_arc_left", "blast_arrow_arc_right", "blast_arrow_arc_left_gray", "blast_arrow_arc_right_gray", "resonant_arrow_top", "resonant_arrow_top_gray", "radiant_encore_top", "radiant_encore_top_gray",
        "verfire_left", "verfire_right", "verstone_left", "verstone_right",
        "verfire_left_gray", "verfire_right_gray", "verstone_left_gray", "verstone_right_gray",
        "fan_dance_3_left", "fan_dance_3_right", "fan_dance_4", "last_dance", "last_dance_gray", "harpe", "harpe_gray",
        "enshroud_left", "enshroud_right", "enshroud_left_gray", "enshroud_right_gray",
        "plentiful_harvest_left", "plentiful_harvest_right", "plentiful_harvest_left_gray", "plentiful_harvest_right_gray",
        "sacrificium_left", "sacrificium_right", "sacrificium_left_gray", "sacrificium_right_gray",
        "perfectio_left", "perfectio_right", "perfectio_left_gray", "perfectio_right_gray",
        "goring_blade", "goring_blade_gray", "divine_might", "divine_might_gray",
        "atonement_1_marks_left", "atonement_1_marks_right", "atonement_2_marks_left", "atonement_2_marks_right", "atonement_3_marks_left", "atonement_3_marks_right",
        "atonement_1_marks_left_gray", "atonement_1_marks_right_gray", "atonement_2_marks_left_gray", "atonement_2_marks_right_gray", "atonement_3_marks_left_gray", "atonement_3_marks_right_gray",
        "confiteor_1_marks_left", "confiteor_1_marks_right", "confiteor_2_marks_left", "confiteor_2_marks_right", "confiteor_3_marks_left", "confiteor_3_marks_right", "confiteor_4_marks_left", "confiteor_4_marks_right",
        "confiteor_1_marks_left_gray", "confiteor_1_marks_right_gray", "confiteor_2_marks_left_gray", "confiteor_2_marks_right_gray", "confiteor_3_marks_left_gray", "confiteor_3_marks_right_gray", "confiteor_4_marks_left_gray", "confiteor_4_marks_right_gray",
        "blade_of_honor_left", "blade_of_honor_right", "blade_of_honor_left_gray", "blade_of_honor_right_gray",
        "delirium_1_stacks_left", "delirium_1_stacks_right", "delirium_2_stacks_left", "delirium_2_stacks_right", "delirium_3_stacks_left", "delirium_3_stacks_right",
        "delirium_1_stacks_left_gray", "delirium_1_stacks_right_gray", "delirium_2_stacks_left_gray", "delirium_2_stacks_right_gray", "delirium_3_stacks_left_gray", "delirium_3_stacks_right_gray",
        "disesteem_left", "disesteem_right", "disesteem_left_gray", "disesteem_right_gray",
        "salt_and_darkness", "salt_and_darkness_gray",
        "dark_arts", "dark_arts_gray",
        "nastrond_left", "nastrond_right", "nastrond_left_gray", "nastrond_right_gray", "stardiver_left", "stardiver_right", "stardiver_left_gray", "stardiver_right_gray",
        "starcross_left", "starcross_right", "starcross_left_gray", "starcross_right_gray", "rise_of_the_dragon", "rise_of_the_dragon_gray", "mirage_dive", "mirage_dive_gray",
        "prefulgence", "prefulgence_gray", "thorned_flourish", "thorned_flourish_gray",
        "raiju_1_stacks_left", "raiju_1_stacks_right", "raiju_2_stacks_left", "raiju_2_stacks_right", "raiju_3_stacks_left", "raiju_3_stacks_right",
        "raiju_1_stacks_left_gray", "raiju_1_stacks_right_gray", "raiju_2_stacks_left_gray", "raiju_2_stacks_right_gray", "raiju_3_stacks_left_gray", "raiju_3_stacks_right_gray",
        "phantom_kamaitachi_left", "phantom_kamaitachi_right", "phantom_kamaitachi_left_gray", "phantom_kamaitachi_right_gray",
        "tenri_jindo", "tenri_jindo_gray", "shadow_walker", "shadow_walker_gray"
    };

    // The width of the Primal Wrath arch over its height (the image is 960 x 576, the same proportion as its box of 150 x 90).
    private const float WrathAspect = 960f / 576f;

    // The width of each wing of Primal Rend and Primal Ruination over its height (the images are 360 x 720).
    private const float PrimalAspect = 360f / 720f;

    private readonly ConcurrentDictionary<string, IDalamudTextureWrap> auraTextures = new();
    private bool disposed;

    public LayoutElement WarriorReleaseElement { get; private set; } = null!;

    public LayoutElement WarriorRendElement { get; private set; } = null!;

    public LayoutElement WarriorRuinationElement { get; private set; } = null!;

    public LayoutElement WarriorComboElement { get; private set; } = null!;

    public LayoutElement WarriorWrathElement { get; private set; } = null!;

    private void RegisterWarriorElements()
    {
        WarriorReleaseElement = plugin.Layout.Register("gauge.war.release", "Warrior Inner Release pips", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 216,
            Width = 156,
            Height = 6
        });

        WarriorComboElement = plugin.Layout.Register("gauge.war.combo", "Warrior combo pips", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 230,
            Width = 156,
            Height = 6
        });

        // The arch of Primal Wrath: above the character, a crescent open downwards.
        WarriorWrathElement = plugin.Layout.Register("gauge.war.wrath", "Warrior Primal Wrath aura", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 0,
            Width = 150,
            Height = 90
        });

        // The box of each aura is the wing of the LEFT side (the right one is its mirror about the middle of the screen). Rend and Ruination never come together,
        // but each one has its own element.
        WarriorRendElement = plugin.Layout.Register("gauge.war.rend.left", "Warrior Primal Rend aura (left wing; the right one is its mirror)", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = -150,
            OffsetY = 120,
            Width = 90,
            Height = 180
        });

        WarriorRuinationElement = plugin.Layout.Register("gauge.war.ruination.left", "Warrior Primal Ruination aura (left wing; the right one is its mirror)", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = -150,
            OffsetY = 120,
            Width = 90,
            Height = 180
        });
    }

    private void LoadAuraTextures()
    {
        foreach (var name in AuraNames)
            LoadAura(name);
    }

    private void LoadAura(string name)
    {
        using var stream = typeof(JobGaugeModule).Assembly.GetManifestResourceStream($"Aura.{name}.png");
        if (stream is null)
            return;

        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);

        Plugin.TextureProvider.CreateFromImageAsync(bytes, name).ContinueWith(task =>
        {
            if (!task.IsCompletedSuccessfully)
                return;

            // The plugin can be disposed while the image is loading.
            if (disposed)
                task.Result.Dispose();
            else
                auraTextures[name] = task.Result;
        });
    }

    private void DisposeAuraTextures()
    {
        disposed = true;
        foreach (var texture in auraTextures.Values)
            texture.Dispose();

        auraTextures.Clear();
    }

    // The ids of the statuses and the first steps of the combos, by their English name. The statuses the trackers already know come from there (TrackerPresets keeps the confirmed ids).
    private static void FindWarriorIds()
    {
        if (warriorIdsFound)
            return;

        innerReleaseId = TrackerPresets.FindStatus("Inner Release");
        nascentChaosId = TrackerPresets.FindStatus("Nascent Chaos");
        primalRendReadyId = TrackerPresets.FindStatus("Primal Rend Ready");
        primalRuinationReadyId = TrackerPresets.FindStatus("Primal Ruination Ready");
        wrathfulId = TrackerPresets.FindStatus("Wrathful");
        heavySwingId = TrackerPresets.FindAction("Heavy Swing", WarriorJobId);
        maimId = TrackerPresets.FindAction("Maim", WarriorJobId);
        overpowerId = TrackerPresets.FindAction("Overpower", WarriorJobId);
        warriorIdsFound = true;
    }

    private static WarriorState ReadWarriorState(UnitSnapshot player, ComboSnapshot? combo)
    {
        FindWarriorIds();

        var stacks = 0;
        var nascentChaos = false;
        var nascentSeconds = 0f;
        var rend = false;
        var ruination = false;
        var wrath = false;
        var wrathSeconds = 0f;
        var rendSeconds = 0f;
        var ruinationSeconds = 0f;

        foreach (var status in player.Statuses)
        {
            if (status.Id == innerReleaseId)
                stacks = Math.Clamp((int)status.Param, 0, InnerReleaseMaxStacks);
            else if (status.Id == nascentChaosId)
            {
                nascentChaos = true;
                nascentSeconds = MathF.Max(status.RemainingTime, 0f);
            }
            else if (status.Id == wrathfulId)
            {
                wrath = true;
                wrathSeconds = TimedFraction(status.RemainingTime, WrathMaxSeconds, ref wrathFirstSeen, ref wrathTimeKnown, ref wrathLastRemaining) * WrathMaxSeconds;
            }
            else if (status.Id == primalRendReadyId)
            {
                rend = true;
                rendSeconds = TimedFraction(status.RemainingTime, RendMaxSeconds, ref rendFirstSeen, ref rendTimeKnown, ref rendLastRemaining) * RendMaxSeconds;
            }
            else if (status.Id == primalRuinationReadyId)
            {
                ruination = true;
                ruinationSeconds = TimedFraction(status.RemainingTime, RuinationMaxSeconds, ref ruinationFirstSeen, ref ruinationTimeKnown, ref ruinationLastRemaining) * RuinationMaxSeconds;
            }
        }

        // A proc that is gone forgets that its time was read, so the next one starts again from its full time.
        if (!wrath)
        {
            wrathFirstSeen = 0;
            wrathTimeKnown = false;
            wrathLastRemaining = 0f;
        }

        if (!rend)
        {
            rendFirstSeen = 0;
            rendTimeKnown = false;
            rendLastRemaining = 0f;
        }

        if (!ruination)
        {
            ruinationFirstSeen = 0;
            ruinationTimeKnown = false;
            ruinationLastRemaining = 0f;
        }

        var (readLength, readDone) = ReadWarriorCombo(combo);
        var (steps, length, done, aoe) = LimitComboToLevel((int)player.Level, readLength, readDone, 4, 26, 40);
        return new WarriorState(stacks, nascentChaos, rend, ruination, rendSeconds, ruinationSeconds, length, done, wrath, wrathSeconds, steps, aoe, nascentSeconds);
    }

    // The branch of the combo comes from the last action used: Heavy Swing and Maim are the first two steps of three, Overpower the first of two.
    private static (int Length, int Done) ReadWarriorCombo(ComboSnapshot? combo)
    {
        if (combo is not { Timer: > 0f })
            return (0, 0);

        if (combo.Action == heavySwingId)
            return (3, 1);

        if (combo.Action == maimId)
            return (3, 2);

        if (combo.Action == overpowerId)
            return (2, 1);

        return (0, 0);
    }

    // The preview: two pips, Nascent Chaos, and the two auras one after the other (in the game they never come together).
    // The Primal Wrath arch shows with the Rend wings (in the game Wrathful comes while Primal Rend Ready is still on).
    // The combo follows them: the single-target combo with the Rend aura, the area one with the Ruination aura. The aura empties during its two seconds.
    private static WarriorState WarriorStateSample()
    {
        var time = ImGui.GetTime();
        var rend = (int)(time / 2.0) % 2 == 0;
        var left = (rend ? RendMaxSeconds : RuinationMaxSeconds) * (1f - (float)(time % 2.0 / 2.0));
        return new WarriorState(2, true, rend, !rend, rend ? left : 0f, rend ? 0f : left, rend ? 3 : 2, rend ? 2 : 1, rend, left * WrathMaxSeconds / (rend ? RendMaxSeconds : RuinationMaxSeconds), 3, !rend, 24f);
    }

    // The elements of the Warrior that are on, for the box the game windows cut (see Cover).
    private LayoutElement[] WarriorCoverElements(WarriorGaugeSettings settings)
    {
        var elements = new List<LayoutElement> { WarriorElement };

        if (settings.ShowInnerRelease && settings.InnerReleaseMode != WarriorReleaseMode.Number)
            elements.Add(WarriorReleaseElement);

        if (settings.ShowCombo)
            elements.Add(WarriorComboElement);

        if (settings.ShowRendAura)
            elements.Add(WarriorRendElement);

        if (settings.ShowRuinationAura)
            elements.Add(WarriorRuinationElement);

        if (settings.ShowWrathAura)
            elements.Add(WarriorWrathElement);

        return elements.ToArray();
    }

    // The box the game windows cut: the one of the elements that are on plus the mirrored wing of each aura.
    private (Vector2 Min, Vector2 Max) WarriorCoverBounds(WarriorGaugeSettings settings)
    {
        var min = new Vector2(float.MaxValue);
        var max = new Vector2(float.MinValue);

        foreach (var element in WarriorCoverElements(settings))
        {
            var (pos, size) = LayoutManager.GetRect(element.Layout);
            min = Vector2.Min(min, pos);
            max = Vector2.Max(max, pos + size);

            if (ReferenceEquals(element, WarriorRendElement) || ReferenceEquals(element, WarriorRuinationElement))
            {
                var rightMin = MathF.Round(2f * MirrorAxisX(element) - (pos.X + size.X));
                min = Vector2.Min(min, new Vector2(rightMin, pos.Y));
                max = Vector2.Max(max, new Vector2(rightMin + size.X, pos.Y + size.Y));
            }
        }

        return (min, max);
    }

    private void DrawWarrior(WarriorGaugeSettings settings, WarriorGaugeSnapshot gauge, WarriorState state)
    {
        DrawBar(settings, WarriorElement, gauge.BeastGauge, flash: settings.ShowNascentChaosFlash && state.NascentChaos ? settings.NascentChaosFlashColor : null);

        var drawList = ImGui.GetBackgroundDrawList();

        // The seconds left of Nascent Chaos, written on the Beast Gauge.
        if (settings.ShowNascentChaosSeconds && state.NascentChaos && state.NascentSeconds > 0f && LayoutManager.IsShownNow(WarriorElement))
        {
            var (beastPos, beastSize) = LayoutManager.GetRect(WarriorElement.Layout);
            QueueText(drawList, ((int)MathF.Ceiling(state.NascentSeconds)).ToString(), settings.NascentChaosText, beastPos, beastSize);
        }

        // Inner Release: the pips, the number of stacks on the row (to the left by default) or both. With the number only there is no row: it is written on the Beast Gauge.
        if (settings.ShowInnerRelease)
        {
            if (settings.InnerReleaseMode != WarriorReleaseMode.Number)
            {
                var slots = new Vector4?[InnerReleaseMaxStacks];
                for (var i = 0; i < slots.Length; i++)
                    slots[i] = i < state.InnerReleaseStacks ? settings.InnerReleaseColor : null;

                DrawSlots(drawList, WarriorReleaseElement, settings.InnerReleaseGapPx, GlobalColors.Current.Rounding, settings.BackgroundColor, settings.BorderColor, slots);
            }

            var numberOn = settings.InnerReleaseMode == WarriorReleaseMode.Number ? WarriorElement : WarriorReleaseElement;
            if (settings.InnerReleaseMode != WarriorReleaseMode.Pips && LayoutManager.IsShownNow(numberOn)
                && !(settings.HideInnerReleaseZero && state.InnerReleaseStacks == 0))
            {
                var (releasePos, releaseSize) = LayoutManager.GetRect(numberOn.Layout);
                QueueText(drawList, state.InnerReleaseStacks.ToString(), settings.InnerReleaseText, releasePos, releaseSize);
            }
        }

        DrawCombo(drawList, settings, state);
        DrawPrimalAura(drawList, WarriorRendElement, settings.ShowRendAura && state.RendReady, "primal_rend", settings.RendAuraOpacity, state.RendSeconds / RendMaxSeconds);
        DrawPrimalAura(drawList, WarriorRuinationElement, settings.ShowRuinationAura && state.RuinationReady, "primal_ruination", settings.RuinationAuraOpacity, state.RuinationSeconds / RuinationMaxSeconds);
        DrawWrathAura(drawList, settings, state);
    }

    // The pips of the combo: the steps used are full and the rest stay as background (no pulse).
    private void DrawCombo(ImDrawListPtr drawList, WarriorGaugeSettings settings, WarriorState state)
    {
        // Heavy Swing, Maim (level 4) and Storm's Path (26); Overpower and Mythril Tempest (40): what is not learned yet has no pip (without Maim, no gauge).
        if (state.ComboSteps == 0 || !settings.ShowCombo || !LayoutManager.IsShownNow(WarriorComboElement))
            return;

        var length = state.ComboLength;
        if (length == 0 && !settings.ShowComboOutline)
            return;

        var slots = new Vector4?[length == 0 ? state.ComboSteps : length];
        for (var i = 0; i < state.ComboDone; i++)
            slots[i] = state.ComboAoe ? settings.AoeColor : settings.ComboColor;

        // The combo can start from the right side (the player's first key is on the right).
        if (plugin.Configuration.JobGauges.ComboFromRight)
            Array.Reverse(slots);

        // Each pip is as wide as the bar allows: with two of them (the area combo) they are wider than with three.
        DrawSlots(drawList, WarriorComboElement, settings.ComboGapPx, GlobalColors.Current.Rounding, settings.BackgroundColor, settings.BorderColor, slots);
    }

    // The wings of a proc (Primal Rend, or Primal Ruination, its follow-up): the box of the element is the wing of the left side and the wing of the right side is its
    // mirror about the middle of the screen (or of what the element hangs from). They work as a timer: the desaturated wings are always there and the wings in color
    // shrink from the top down while the proc runs out.
    private void DrawPrimalAura(ImDrawListPtr drawList, LayoutElement element, bool on, string proc, float opacity, float fraction)
    {
        if (!on || !LayoutManager.IsShownNow(element))
            return;

        if (!auraTextures.TryGetValue($"{proc}_left", out var left) || !auraTextures.TryGetValue($"{proc}_right", out var right)
            || !auraTextures.TryGetValue($"{proc}_left_gray", out var leftGray) || !auraTextures.TryGetValue($"{proc}_right_gray", out var rightGray))
            return;

        var (pos, size) = LayoutManager.GetRect(element.Layout);
        if (size.X < 2f || size.Y < 2f)
            return;

        var tint = ImGui.GetColorU32(new Vector4(1f, 1f, 1f, Math.Clamp(opacity, 0f, 1f)));
        var end = pos + size;

        var rightMin = new Vector2(MathF.Round(2f * MirrorAxisX(element) - end.X), pos.Y);
        var rightMax = rightMin + size;

        drawList.AddImage(leftGray.Handle, pos, end, new Vector2(0f, 0f), new Vector2(1f, 1f), tint);
        drawList.AddImage(rightGray.Handle, rightMin, rightMax, new Vector2(0f, 0f), new Vector2(1f, 1f), tint);

        // The part in color is what is left of the time: its top edge goes down as the seconds run out.
        var top = end.Y - size.Y * Math.Clamp(fraction, 0f, 1f);

        drawList.PushClipRect(new Vector2(pos.X, top), end, true);
        drawList.AddImage(left.Handle, pos, end, new Vector2(0f, 0f), new Vector2(1f, 1f), tint);
        drawList.PopClipRect();

        drawList.PushClipRect(new Vector2(rightMin.X, top), rightMax, true);
        drawList.AddImage(right.Handle, rightMin, rightMax, new Vector2(0f, 0f), new Vector2(1f, 1f), tint);
        drawList.PopClipRect();
    }

    // The arch of Primal Wrath (Wrathful, 30 seconds): one crescent above the character while the status is on. It keeps the proportions of its image inside
    // the box. Like the wings it works as a timer: the desaturated arch is always there and the part in color is cut from the right edge toward the left (like Freecure).
    private void DrawWrathAura(ImDrawListPtr drawList, WarriorGaugeSettings settings, WarriorState state)
    {
        if (!settings.ShowWrathAura || !state.WrathReady || !LayoutManager.IsShownNow(WarriorWrathElement)
            || !auraTextures.TryGetValue("wrathful", out var texture) || !auraTextures.TryGetValue("wrathful_gray", out var gray))
            return;

        var (pos, size) = LayoutManager.GetRect(WarriorWrathElement.Layout);
        if (size.X < 2f || size.Y < 2f)
            return;

        var width = MathF.Min(size.X, MathF.Round(size.Y * WrathAspect));
        var height = MathF.Round(width / WrathAspect);
        var min = new Vector2(MathF.Round(pos.X + (size.X - width) / 2f), MathF.Round(pos.Y + (size.Y - height) / 2f));

        var tint = ImGui.GetColorU32(new Vector4(1f, 1f, 1f, Math.Clamp(settings.WrathAuraOpacity, 0f, 1f)));
        var max = min + new Vector2(width, height);
        drawList.AddImage(gray.Handle, min, max, new Vector2(0f, 0f), new Vector2(1f, 1f), tint);

        // The part in color is what is left of the time: it is cut from the right edge toward the left as the seconds run out.
        var left = Math.Clamp(state.WrathSeconds / WrathMaxSeconds, 0f, 1f);
        var colorEnd = MathF.Round(min.X + width * left);
        if (colorEnd - min.X < 1f)
            return;

        drawList.PushClipRect(min, new Vector2(colorEnd, max.Y), true);
        drawList.AddImage(texture.Handle, min, max, new Vector2(0f, 0f), new Vector2(1f, 1f), tint);
        drawList.PopClipRect();
    }
}
