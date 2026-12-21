using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using NahjaUI.Core.Layout;
using NahjaUI.Game;

namespace NahjaUI.Modules.JobGauges;

/// <summary>
/// The aura of the Atonement combo of the Paladin: ONE image for the whole combo, on while Atonement Ready, Supplication Ready or Sepulchre Ready is on (the three
/// steps are the same button, so the aura only says that there is still a step to press). Two arcs, one at each side of the character (the right one is the mirror of
/// the left one), with three swords of light as marks: the lit ones are the steps left to press (3, 2 or 1). It works as a timer, like Sacred Sight: the desaturated arcs are always there and the arcs in color shrink from the top down while the 30 seconds
/// of the step run out, and each new step starts its own 30 seconds.
/// </summary>
internal sealed partial class JobGaugeModule
{
    // The width of each arc over its height (the images are 360 x 720).
    private const float AtonementAspect = 360f / 720f;

    // The duration of each status (the time left over this is the part in color).
    private const float AtonementSeconds = 30f;

    // The ids are read from the English table by name, so they do not depend on the language of the game.
    private static HashSet<uint>[]? atonementIds;

    private int atonementStep = -1;
    private long atonementFirstSeen;
    private bool atonementTimeKnown;
    private float atonementLastRemaining;

    // The length of the step that is on: the time its status had when it appeared (each step has its own duration; 30 seconds until it is known).
    private float atonementTotal;

    public LayoutElement AtonementElement { get; private set; } = null!;

    private void RegisterAtonementElement()
    {
        // The box is the arc of the LEFT side (its height is the size, the width follows the proportion of the image); the arc of the right side is its mirror about the
        // middle of the screen. It hangs from the Confiteor aura, half a box further out (the two can be on together in the burst); if the Confiteor aura is off, it takes its place.
        AtonementElement = plugin.Layout.Register("gauge.pld.atonement.left", "Paladin Atonement aura (left arc; the right one is its mirror)", new ElementLayout
        {
            AttachTo = "gauge.pld.confiteor.left",
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = -45,
            OffsetY = 0,
            Width = 90,
            Height = 180
        });
    }

    // The real status while playing; a sample (Atonement) while the page is open or the elements are unlocked, so it can be placed.
    private void DrawAtonementAura(PaladinGaugeSettings settings, UnitSnapshot? player, uint previewJob, bool unlock)
    {
        if (!settings.ShowAtonementAura)
            return;

        var isPaladin = player is null || player.JobId == PaladinJobId;
        var shown = previewJob == PaladinJobId || (isPaladin && (unlock || player is not null));
        if (!shown)
            return;

        var sample = previewJob == PaladinJobId || unlock || player is null;
        var fraction = 1f;

        // The swords lit are the steps still to press (3 with Atonement Ready, 2 with Supplication Ready, 1 with Sepulchre Ready), like the stacks of Sacred Sight.
        var marks = 3;
        if (!sample)
        {
            atonementIds ??= new[] { StatusIdsNamed("Atonement Ready"), StatusIdsNamed("Supplication Ready"), StatusIdsNamed("Sepulchre Ready") };

            // The furthest step on the player counts (they replace each other, but the change is not always at the same moment on screen).
            var step = -1;
            var remaining = 0f;
            foreach (var status in player!.Statuses)
            {
                for (var i = atonementIds.Length - 1; i > step; i--)
                {
                    if (atonementIds[i].Contains(status.Id))
                    {
                        step = i;
                        remaining = status.RemainingTime;
                        break;
                    }
                }
            }

            if (step < 0)
            {
                atonementStep = -1;
                atonementFirstSeen = 0;
                atonementTimeKnown = false;
                atonementLastRemaining = 0f;
                atonementTotal = 0f;
                return;
            }

            marks = Math.Clamp(3 - step, 1, 3);

            // A new step starts its own 30 seconds.
            if (step != atonementStep)
            {
                atonementStep = step;
                atonementFirstSeen = 0;
                atonementTimeKnown = false;
                atonementLastRemaining = 0f;
                atonementTotal = 0f;
            }

            // The timer follows the status of the step on, whatever its duration: the part in color starts full with the time it had when it appeared.
            if (remaining > atonementTotal)
                atonementTotal = MathF.Min(MathF.Ceiling(remaining), 120f);

            fraction = TimedFraction(remaining, atonementTotal > 0f ? atonementTotal : AtonementSeconds, ref atonementFirstSeen, ref atonementTimeKnown, ref atonementLastRemaining);
        }

        // The cover of the game's windows holds both arcs.
        var (leftPos, leftSize) = LayoutManager.GetRect(AtonementElement.Layout);
        var rightMin = MathF.Round(2f * MirrorAxisX(AtonementElement) - (leftPos.X + leftSize.X));
        CoverBox(sample, () => DrawAtonement(settings, marks, fraction), new Vector2(MathF.Min(leftPos.X, rightMin), leftPos.Y), new Vector2(MathF.Max(leftPos.X + leftSize.X, rightMin + leftSize.X), leftPos.Y + leftSize.Y));
    }

    private void DrawAtonement(PaladinGaugeSettings settings, int marks, float fraction)
    {
        if (!LayoutManager.IsShownNow(AtonementElement)
            || !auraTextures.TryGetValue($"atonement_{marks}_marks_left", out var left)
            || !auraTextures.TryGetValue($"atonement_{marks}_marks_right", out var right)
            || !auraTextures.TryGetValue($"atonement_{marks}_marks_left_gray", out var leftGray)
            || !auraTextures.TryGetValue($"atonement_{marks}_marks_right_gray", out var rightGray))
            return;

        var (pos, size) = LayoutManager.GetRect(AtonementElement.Layout);
        if (size.X < 2f || size.Y < 2f)
            return;

        var tint = ImGui.GetColorU32(new Vector4(1f, 1f, 1f, Math.Clamp(settings.AtonementAuraOpacity, 0f, 1f)));
        var end = pos + size;
        var drawList = ImGui.GetBackgroundDrawList();

        // The arc of the right side is the mirror of the one that was placed, about the middle of the screen.
        var leftMax = end;
        var rightMin = new Vector2(MathF.Round(2f * MirrorAxisX(AtonementElement) - end.X), pos.Y);
        var rightMax = rightMin + size;

        drawList.AddImage(leftGray.Handle, pos, leftMax, new Vector2(1f, 0f), new Vector2(0f, 1f), DepletedTint(tint));
        drawList.AddImage(rightGray.Handle, rightMin, rightMax, new Vector2(0f, 0f), new Vector2(1f, 1f), DepletedTint(tint));

        // The part in color is what is left of the time: its top edge goes down as the seconds run out.
        var top = end.Y - size.Y * Math.Clamp(fraction, 0f, 1f);

        drawList.PushClipRect(new Vector2(pos.X, top), leftMax, true);
        drawList.AddImage(left.Handle, pos, leftMax, new Vector2(1f, 0f), new Vector2(0f, 1f), tint);
        drawList.PopClipRect();

        drawList.PushClipRect(new Vector2(rightMin.X, top), rightMax, true);
        drawList.AddImage(right.Handle, rightMin, rightMax, new Vector2(0f, 0f), new Vector2(1f, 1f), tint);
        drawList.PopClipRect();
    }
}
