using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using NahjaUI.Core.Layout;
using NahjaUI.Game;

namespace NahjaUI.Modules.JobGauges;

/// <summary>
/// The aura of Radiant Encore Ready of the Bard (Radiant Finale grants it for 30 seconds). Two arcs of golden light and musical notes, one at each side of the
/// character, placed the furthest out of the three side auras of the Bard (Resonant Arrow, Blast Arrow and this one can all be on during the burst). It works as
/// a timer, like Sacred Sight: the desaturated arcs are always there and the arcs in color shrink from the top down while the 30 seconds run out.
/// </summary>
internal sealed partial class JobGaugeModule
{
    // The width of each arc over its height (the images are 360 x 768).
    private const float RadiantEncoreAspect = 360f / 768f;

    // The duration of the status (the time left over this is the part in color).
    private const float RadiantEncoreSeconds = 30f;

    private long radiantEncoreFirstSeen;
    private bool radiantEncoreTimeKnown;
    private float radiantEncoreLastRemaining;

    private static HashSet<uint>? radiantEncoreIds;

    public LayoutElement RadiantEncoreElement { get; private set; } = null!;

    private void RegisterRadiantEncoreElement()
    {
        // The box holds both arcs: one on its left edge, the other on its right edge. It is the widest of the three, so its arcs are the outermost ones.
        RadiantEncoreElement = plugin.Layout.Register("gauge.brd.radiantencore", "Bard Radiant Encore auras", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 120,
            Width = 480,
            Height = 180
        });
    }

    // The real status while playing; a sample while the page is open or the elements are unlocked, so it can be placed.
    private void DrawRadiantEncoreAura(BardAuraSettings settings, UnitSnapshot? player, uint previewJob, bool unlock)
    {
        if (!settings.ShowRadiantEncoreAura)
            return;

        var shown = previewJob == BardJobId || (IsBardOrArcher(player) && (unlock || player is not null));
        if (!shown)
            return;

        var sample = previewJob == BardJobId || unlock || player is null;
        var fraction = 1f;
        if (!sample)
        {
            radiantEncoreIds ??= StatusIdsNamed("Radiant Encore Ready");

            var found = false;
            foreach (var status in player!.Statuses)
            {
                if (radiantEncoreIds.Contains(status.Id))
                {
                    fraction = TimedFraction(status.RemainingTime, RadiantEncoreSeconds, ref radiantEncoreFirstSeen, ref radiantEncoreTimeKnown, ref radiantEncoreLastRemaining);
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                radiantEncoreFirstSeen = 0;
                radiantEncoreTimeKnown = false;
                radiantEncoreLastRemaining = 0f;
                return;
            }
        }

        Cover(sample, () => DrawRadiantEncore(fraction), RadiantEncoreElement);
    }

    private void DrawRadiantEncore(float fraction)
    {
        if (!LayoutManager.IsShownNow(RadiantEncoreElement)
            || !auraTextures.TryGetValue("radiant_encore_left", out var left)
            || !auraTextures.TryGetValue("radiant_encore_right", out var right)
            || !auraTextures.TryGetValue("radiant_encore_left_gray", out var leftGray)
            || !auraTextures.TryGetValue("radiant_encore_right_gray", out var rightGray))
            return;

        var (pos, size) = LayoutManager.GetRect(RadiantEncoreElement.Layout);
        if (size.X < 2f || size.Y < 2f)
            return;

        var width = MathF.Min(MathF.Round(size.Y * RadiantEncoreAspect), MathF.Round(size.X / 2f));
        var tint = ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 1f));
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
