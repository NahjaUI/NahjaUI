using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using NahjaUI.Core.Layout;
using NahjaUI.Game;

namespace NahjaUI.Modules.JobGauges;

/// <summary>
/// The auras of the Atonement combo of the Paladin: Atonement Ready (ice blue), then Supplication Ready (gold) and then Sepulchre Ready (violet), 30 seconds each.
/// Each one replaces the last in the same place, so the combo reads as one aura that changes color. Two arcs, one at each side of the character. They work as a
/// timer, like Sacred Sight: the desaturated arcs are always there and the arcs in color shrink from the top down while the 30 seconds run out.
/// </summary>
internal sealed partial class JobGaugeModule
{
    // The width of each arc over its height (the images are 360 x 768).
    private const float AtonementAspect = 360f / 768f;

    // The duration of each status (the time left over this is the part in color).
    private const float AtonementSeconds = 30f;

    // The art of each step, in the order of the combo.
    private static readonly string[] AtonementArt = { "atonement", "supplication", "sepulchre" };

    // The ids are read from the English table by name, so they do not depend on the language of the game.
    private static HashSet<uint>[]? atonementIds;

    private int atonementStep = -1;
    private long atonementFirstSeen;
    private bool atonementTimeKnown;
    private float atonementLastRemaining;

    public LayoutElement AtonementElement { get; private set; } = null!;

    private void RegisterAtonementElement()
    {
        // The box holds both arcs: one on its left edge, the other on its right edge (like the auras of Sacred Sight; the two jobs never meet).
        AtonementElement = plugin.Layout.Register("gauge.pld.atonement", "Paladin Atonement auras", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 120,
            Width = 390,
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
        var step = 0;
        var fraction = 1f;
        if (!sample)
        {
            atonementIds ??= new[] { StatusIdsNamed("Atonement Ready"), StatusIdsNamed("Supplication Ready"), StatusIdsNamed("Sepulchre Ready") };

            // The furthest step on the player counts (they replace each other, but the change is not always at the same moment on screen).
            step = -1;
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
                return;
            }

            // A new step starts its own 30 seconds.
            if (step != atonementStep)
            {
                atonementStep = step;
                atonementFirstSeen = 0;
                atonementTimeKnown = false;
                atonementLastRemaining = 0f;
            }

            fraction = TimedFraction(remaining, AtonementSeconds, ref atonementFirstSeen, ref atonementTimeKnown, ref atonementLastRemaining);
        }

        var art = AtonementArt[step];
        Cover(sample, () => DrawAtonement(settings, art, fraction), AtonementElement);
    }

    private void DrawAtonement(PaladinGaugeSettings settings, string art, float fraction)
    {
        if (!LayoutManager.IsShownNow(AtonementElement)
            || !auraTextures.TryGetValue($"{art}_left", out var left)
            || !auraTextures.TryGetValue($"{art}_right", out var right)
            || !auraTextures.TryGetValue($"{art}_left_gray", out var leftGray)
            || !auraTextures.TryGetValue($"{art}_right_gray", out var rightGray))
            return;

        var (pos, size) = LayoutManager.GetRect(AtonementElement.Layout);
        if (size.X < 2f || size.Y < 2f)
            return;

        var width = MathF.Min(MathF.Round(size.Y * AtonementAspect), MathF.Round(size.X / 2f));
        var tint = ImGui.GetColorU32(new Vector4(1f, 1f, 1f, Math.Clamp(settings.AtonementAuraOpacity, 0f, 1f)));
        var end = pos + size;
        var drawList = ImGui.GetBackgroundDrawList();

        var leftMax = new Vector2(pos.X + width, end.Y);
        var rightMin = new Vector2(end.X - width, pos.Y);

        drawList.AddImage(leftGray.Handle, pos, leftMax, new Vector2(0f, 0f), new Vector2(1f, 1f), tint);
        drawList.AddImage(rightGray.Handle, rightMin, end, new Vector2(0f, 0f), new Vector2(1f, 1f), tint);

        // The part in color is what is left of the time: its top edge goes down as the seconds run out.
        var top = end.Y - size.Y * Math.Clamp(fraction, 0f, 1f);

        drawList.PushClipRect(new Vector2(pos.X, top), leftMax, true);
        drawList.AddImage(left.Handle, pos, leftMax, new Vector2(0f, 0f), new Vector2(1f, 1f), tint);
        drawList.PopClipRect();

        drawList.PushClipRect(new Vector2(rightMin.X, top), end, true);
        drawList.AddImage(right.Handle, rightMin, end, new Vector2(0f, 0f), new Vector2(1f, 1f), tint);
        drawList.PopClipRect();
    }
}
