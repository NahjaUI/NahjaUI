using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using NahjaUI.Core.Layout;
using NahjaUI.Game;

namespace NahjaUI.Modules.JobGauges;

/// <summary>
/// The four auras of the Dark Knight:
/// - Delirium (Lv. 68): the three stacks of Delirium (15 seconds), spent on Scarlet Delirium, Comeuppance and Torcleaver (the chain) or on Impalement. Two arcs at the sides of the character
///   (the right one is the mirror of the left one), with three orbs: the lit ones are the stacks left (3, 2 or 1), like Sacred Sight. Its drawing is the one of the status: two abilities can use it.
/// - Disesteem (Lv. 100): Scorn is on (30 seconds after Living Shadow). Two arcs hung from the ones of Delirium. Timer: Scorn.
/// - Salt and Darkness (Lv. 86): Salted Earth is on and Salt and Darkness is ready (the game makes its button glow). It can be used once for each Salted Earth, so the aura
///   goes away when it is used. An arch hung above the one of Dark Arts. Timer: the 15 seconds of Salted Earth.
/// - Dark Arts: an arch above the character while Dark Arts is on (Edge of Shadow and Flood of Shadow cost no MP). Its drawing is the one of the status: two abilities can use it.
/// The desaturated drawing is always there and the part in color is cut as the time runs out (the arcs from the top down, the arches from the right toward the left).
/// </summary>
internal sealed partial class JobGaugeModule
{
    // The width of each arc over its height (the images are 360 x 720) and of the arches over their height (960 x 576, like every top aura).
    private const float DeliriumAspect = 360f / 720f;
    private const float DisesteemAspect = 360f / 720f;
    private const float DarkArtsAspect = 960f / 576f;

    // The duration of Delirium, of Scorn and of the patch of Salted Earth (the time left over this is the part in color).
    private const float DeliriumSeconds = 15f;
    private const float ScornSeconds = 30f;
    private const float SaltedEarthSeconds = 15f;

    // The ids are read from the English tables by name, so they do not depend on the language of the game.
    private static HashSet<uint>? deliriumIds;
    private static HashSet<uint>? scornIds;
    private static HashSet<uint>? saltedEarthStatusIds;
    private static HashSet<uint>? saltedEarthActionIds;
    private static HashSet<uint>? saltAndDarknessActionIds;
    private static HashSet<uint>? darkArtsIds;

    private long deliriumFirstSeen;
    private bool deliriumTimeKnown;
    private float deliriumLastRemaining;

    private long scornFirstSeen;
    private bool scornTimeKnown;
    private float scornLastRemaining;

    private long saltedEarthFirstSeen;
    private bool saltedEarthTimeKnown;
    private float saltedEarthLastRemaining;

    // Dark Arts has no time in its text: if the game reports one, the longest one seen is the length (the part in color is what is left of it).
    private float darkArtsTotal;

    public LayoutElement DeliriumElement { get; private set; } = null!;

    public LayoutElement DisesteemElement { get; private set; } = null!;

    public LayoutElement SaltAndDarknessElement { get; private set; } = null!;

    public LayoutElement DarkArtsElement { get; private set; } = null!;

    private void RegisterDarkKnightAuraElements()
    {
        // The box is the arc of the LEFT side (its height is the size, the width follows the proportion of the image); the arc of the right side is its mirror about the
        // middle of the screen. The first lateral of the job is 195 px from the middle, 180 px high.
        DeliriumElement = plugin.Layout.Register("gauge.drk.delirium.left", "Dark Knight Delirium aura (left arc; the right one is its mirror)", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = -150,
            OffsetY = 120,
            Width = 90,
            Height = 180
        });

        // Hung from the one of Delirium, half a box further out (the two can be on together); if the Delirium aura is off, it takes its place.
        DisesteemElement = plugin.Layout.Register("gauge.drk.disesteem.left", "Dark Knight Disesteem aura (left arc; the right one is its mirror)", new ElementLayout
        {
            AttachTo = "gauge.drk.delirium.left",
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = -45,
            OffsetY = 0,
            Width = 90,
            Height = 180
        });

        // Above the character.
        DarkArtsElement = plugin.Layout.Register("gauge.drk.darkarts", "Dark Knight Dark Arts aura", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 0,
            Width = 150,
            Height = 90
        });

        // Hung from the one of Dark Arts, above it (the two can be on together); if the Dark Arts aura is off, it takes its place.
        SaltAndDarknessElement = plugin.Layout.Register("gauge.drk.saltanddarkness", "Dark Knight Salt and Darkness aura", new ElementLayout
        {
            AttachTo = "gauge.drk.darkarts",
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = -30,
            Width = 150,
            Height = 90
        });
    }

    // The real statuses while playing; a sample while the page is open or the elements are unlocked, so they can be placed.
    private void DrawDarkKnightAuras(DarkKnightGaugeSettings settings, GameSnapshot snapshot, UnitSnapshot? player, uint previewJob, bool unlock, bool isDarkKnight)
    {
        var shown = previewJob == DarkKnightJobId || (isDarkKnight && (unlock || player is not null));
        if (!shown)
            return;

        var sample = previewJob == DarkKnightJobId || unlock || player is null;

        if (settings.ShowDeliriumAura)
            DrawDeliriumAura(settings, player, sample);

        if (settings.ShowDisesteemAura)
            DrawDisesteemAura(settings, player, sample);

        if (settings.ShowSaltAndDarknessAura)
            DrawSaltAndDarknessAura(settings, snapshot, player, sample);

        if (settings.ShowDarkArtsAura)
            DrawDarkArtsAura(settings, snapshot, player, sample);
    }

    // Stacks of Delirium (Blood Weapon is the same effect for the Blood Gauge and has the same stacks, so it counts too).
    private void DrawDeliriumAura(DarkKnightGaugeSettings settings, UnitSnapshot? player, bool sample)
    {
        var stacks = 3;
        var fraction = 1f;
        if (!sample)
        {
            if (deliriumIds is null)
            {
                deliriumIds = StatusIdsNamed("Delirium");
                deliriumIds.UnionWith(StatusIdsNamed("Blood Weapon"));
            }

            stacks = 0;
            foreach (var status in player!.Statuses)
            {
                if (deliriumIds.Contains(status.Id))
                {
                    // The stacks are in the parameter of the status; a status that does not report them counts as the full three.
                    stacks = status.Param is >= 1 and <= 3 ? status.Param : 3;
                    fraction = TimedFraction(status.RemainingTime, DeliriumSeconds, ref deliriumFirstSeen, ref deliriumTimeKnown, ref deliriumLastRemaining);
                    break;
                }
            }
        }

        if (stacks == 0)
        {
            deliriumFirstSeen = 0;
            deliriumTimeKnown = false;
            deliriumLastRemaining = 0f;
            return;
        }

        DrawDarkKnightSideAura(sample, DeliriumElement, $"delirium_{stacks}_stacks", settings.DeliriumAuraOpacity, fraction);
    }

    private void DrawDisesteemAura(DarkKnightGaugeSettings settings, UnitSnapshot? player, bool sample)
    {
        var on = sample;
        var fraction = 1f;
        if (!sample)
        {
            scornIds ??= StatusIdsNamed("Scorn");

            on = false;
            foreach (var status in player!.Statuses)
            {
                if (scornIds.Contains(status.Id))
                {
                    fraction = TimedFraction(status.RemainingTime, ScornSeconds, ref scornFirstSeen, ref scornTimeKnown, ref scornLastRemaining);
                    on = true;
                    break;
                }
            }

            if (!on)
            {
                scornFirstSeen = 0;
                scornTimeKnown = false;
                scornLastRemaining = 0f;
            }
        }

        if (on)
            DrawDarkKnightSideAura(sample, DisesteemElement, "disesteem", settings.DisesteemAuraOpacity, fraction);
    }

    private void DrawSaltAndDarknessAura(DarkKnightGaugeSettings settings, GameSnapshot snapshot, UnitSnapshot? player, bool sample)
    {
        var on = sample;
        var fraction = 1f;
        if (!sample)
        {
            if (saltAndDarknessActionIds is null)
            {
                saltedEarthStatusIds = StatusIdsNamed("Salted Earth");
                saltedEarthActionIds = ActionIdsNamed("Salted Earth");
                saltAndDarknessActionIds = ActionIdsNamed("Salt and Darkness");

                // No tracker has to watch them: the aura reads their cooldowns itself.
                plugin.GameData.WatchAlways(saltedEarthActionIds);
                plugin.GameData.WatchAlways(saltAndDarknessActionIds);
            }

            // Salted Earth is on: the status when the game lists it (the time is the one of the status).
            var windowOn = false;
            foreach (var status in player!.Statuses)
            {
                if (saltedEarthStatusIds!.Contains(status.Id))
                {
                    fraction = TimedFraction(status.RemainingTime, SaltedEarthSeconds, ref saltedEarthFirstSeen, ref saltedEarthTimeKnown, ref saltedEarthLastRemaining);
                    windowOn = true;
                    break;
                }
            }

            // If the game does not list it as a status of the player, the first 15 seconds of the recast of Salted Earth are its patch.
            if (!windowOn)
            {
                foreach (var id in saltedEarthActionIds!)
                {
                    if (snapshot.Cooldowns.TryGetValue(id, out var cooldown) && cooldown.GroupActive && cooldown.RawElapsed >= 0f && cooldown.RawElapsed < SaltedEarthSeconds)
                    {
                        fraction = Math.Clamp((SaltedEarthSeconds - cooldown.RawElapsed) / SaltedEarthSeconds, 0f, 1f);
                        windowOn = true;
                        break;
                    }
                }
            }

            // Salt and Darkness is ready: off cooldown and glowing (the game lights the button only while the patch is there). Once it is used, the aura is gone.
            var ready = false;
            if (windowOn)
            {
                foreach (var id in saltAndDarknessActionIds!)
                {
                    if (snapshot.Cooldowns.TryGetValue(id, out var cooldown) && !cooldown.IsOnCooldown && cooldown.Highlighted)
                    {
                        ready = true;
                        break;
                    }
                }
            }

            on = windowOn && ready;
            if (!windowOn)
            {
                saltedEarthFirstSeen = 0;
                saltedEarthTimeKnown = false;
                saltedEarthLastRemaining = 0f;
            }
        }

        if (on)
            Cover(sample, () => DrawDarkKnightArch(SaltAndDarknessElement, "salt_and_darkness", settings.SaltAndDarknessAuraOpacity, fraction), SaltAndDarknessElement);
    }

    private void DrawDarkArtsAura(DarkKnightGaugeSettings settings, GameSnapshot snapshot, UnitSnapshot? player, bool sample)
    {
        var on = sample;
        var fraction = 1f;
        if (!sample)
        {
            darkArtsIds ??= StatusIdsNamed("Dark Arts");

            // The status when the game lists it; if not, the gauge knows it (the Dark Knight gauge has a flag for Dark Arts, with no time).
            var remaining = 0f;
            on = false;
            foreach (var status in player!.Statuses)
            {
                if (darkArtsIds.Contains(status.Id))
                {
                    remaining = status.RemainingTime;
                    on = true;
                    break;
                }
            }

            if (!on && snapshot.DarkKnight is { DarkArts: true })
                on = true;

            if (on && remaining > 0f)
            {
                darkArtsTotal = MathF.Max(darkArtsTotal, remaining);
                fraction = Math.Clamp(remaining / darkArtsTotal, 0f, 1f);
            }

            if (!on)
                darkArtsTotal = 0f;
        }

        if (on)
            CoverAndDrawDarkArts(sample, settings, fraction);
    }

    private void CoverAndDrawDarkArts(bool sample, DarkKnightGaugeSettings settings, float fraction)
        => Cover(sample, () => DrawDarkKnightArch(DarkArtsElement, "dark_arts", settings.DarkArtsAuraOpacity, fraction), DarkArtsElement);

    // A pair of arcs: the box is the left one and the right one is its mirror. The cover of the game's windows holds both arcs.
    private void DrawDarkKnightSideAura(bool sample, LayoutElement element, string name, float opacity, float fraction)
    {
        var (leftPos, leftSize) = LayoutManager.GetRect(element.Layout);
        var axis = MirrorAxisX(element);
        var rightMin = MathF.Round(2f * axis - (leftPos.X + leftSize.X));
        CoverBox(sample, () => DrawDarkKnightSides(element, name, opacity, fraction),
            new Vector2(MathF.Min(leftPos.X, rightMin), leftPos.Y), new Vector2(MathF.Max(leftPos.X + leftSize.X, rightMin + leftSize.X), leftPos.Y + leftSize.Y));
    }

    private void DrawDarkKnightSides(LayoutElement element, string name, float opacity, float fraction)
    {
        if (!LayoutManager.IsShownNow(element)
            || !auraTextures.TryGetValue($"{name}_left", out var left) || !auraTextures.TryGetValue($"{name}_right", out var right)
            || !auraTextures.TryGetValue($"{name}_left_gray", out var leftGray) || !auraTextures.TryGetValue($"{name}_right_gray", out var rightGray))
            return;

        var (pos, size) = LayoutManager.GetRect(element.Layout);
        if (size.X < 2f || size.Y < 2f)
            return;

        var tint = ImGui.GetColorU32(new Vector4(1f, 1f, 1f, Math.Clamp(opacity, 0f, 1f)));
        var end = pos + size;
        var drawList = ImGui.GetBackgroundDrawList();

        // The arc of the right side is the mirror of the one that was placed, about the middle of the screen (or of the aura it hangs from).
        var rightMin = new Vector2(MathF.Round(2f * MirrorAxisX(element) - end.X), pos.Y);
        var rightMax = rightMin + size;

        drawList.AddImage(leftGray.Handle, pos, end, new Vector2(1f, 0f), new Vector2(0f, 1f), DepletedTint(tint));
        drawList.AddImage(rightGray.Handle, rightMin, rightMax, new Vector2(0f, 0f), new Vector2(1f, 1f), DepletedTint(tint));

        // The part in color is what is left of the time: its top edge goes down as the seconds run out.
        var top = end.Y - size.Y * Math.Clamp(fraction, 0f, 1f);

        drawList.PushClipRect(new Vector2(pos.X, top), end, true);
        drawList.AddImage(left.Handle, pos, end, new Vector2(1f, 0f), new Vector2(0f, 1f), tint);
        drawList.PopClipRect();

        drawList.PushClipRect(new Vector2(rightMin.X, top), rightMax, true);
        drawList.AddImage(right.Handle, rightMin, rightMax, new Vector2(0f, 0f), new Vector2(1f, 1f), tint);
        drawList.PopClipRect();
    }

    // The arch keeps the proportions of its image inside the box; the part in color is cut from the right edge toward the left.
    private void DrawDarkKnightArch(LayoutElement element, string name, float opacity, float fraction)
    {
        if (!LayoutManager.IsShownNow(element) || !auraTextures.TryGetValue(name, out var texture) || !auraTextures.TryGetValue($"{name}_gray", out var gray))
            return;

        var (pos, size) = LayoutManager.GetRect(element.Layout);
        if (size.X < 2f || size.Y < 2f)
            return;

        var width = MathF.Min(size.X, MathF.Round(size.Y * DarkArtsAspect));
        var height = MathF.Round(width / DarkArtsAspect);
        var min = new Vector2(MathF.Round(pos.X + (size.X - width) / 2f), MathF.Round(pos.Y + (size.Y - height) / 2f));
        var max = min + new Vector2(width, height);

        var tint = ImGui.GetColorU32(new Vector4(1f, 1f, 1f, Math.Clamp(opacity, 0f, 1f)));
        var drawList = ImGui.GetBackgroundDrawList();

        drawList.AddImage(gray.Handle, min, max, new Vector2(0f, 0f), new Vector2(1f, 1f), DepletedTint(tint));

        if (fraction <= 0f)
            return;

        var colorEnd = min.X + width * Math.Clamp(fraction, 0f, 1f);

        drawList.PushClipRect(min, new Vector2(colorEnd, max.Y), true);
        drawList.AddImage(texture.Handle, min, max, new Vector2(0f, 0f), new Vector2(1f, 1f), tint);
        drawList.PopClipRect();
    }
}
