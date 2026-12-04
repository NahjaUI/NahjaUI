using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using NahjaUI.Core.Layout;
using NahjaUI.Game;

namespace NahjaUI.Modules.JobGauges;

/// <summary>
/// The aura of Blast Arrow Ready of the Bard (Apex Arrow becomes Blast Arrow for 10 seconds). Two arcs of violet crystal, one at each side of the character,
/// placed a little further out than the ones of Resonant Arrow, which can be on at the same time. It works as a timer, like Sacred Sight: the desaturated arcs
/// are always there and the arcs in color shrink from the top down while the 10 seconds run out.
/// </summary>
internal sealed partial class JobGaugeModule
{
    // The width of each arc over its height (the images are 360 x 768).
    private const float BlastArrowAspect = 360f / 768f;

    // The duration of the status (the time left over this is the part in color).
    private const float BlastArrowSeconds = 10f;

    private long blastArrowFirstSeen;
    private bool blastArrowTimeKnown;
    private float blastArrowLastRemaining;

    private static HashSet<uint>? blastArrowIds;

    public LayoutElement BlastArrowElement { get; private set; } = null!;

    private void RegisterBlastArrowElement()
    {
        // The box holds both arcs: one on its left edge, the other on its right edge. It is wider than the one of Resonant Arrow, so the arcs are outside of it.
        BlastArrowElement = plugin.Layout.Register("gauge.brd.blastarrow", "Bard Blast Arrow auras", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 120,
            Width = 390,
            Height = 180
        });
    }

    // The real status while playing; a sample while the page is open or the elements are unlocked, so it can be placed.
    private void DrawBlastArrowAura(BardAuraSettings settings, UnitSnapshot? player, uint previewJob, bool unlock)
    {
        if (!settings.ShowBlastArrowAura)
            return;

        var shown = previewJob == BardJobId || (IsBardOrArcher(player) && (unlock || player is not null));
        if (!shown)
            return;

        var sample = previewJob == BardJobId || unlock || player is null;
        var fraction = 1f;
        if (!sample)
        {
            blastArrowIds ??= StatusIdsNamed("Blast Arrow Ready");

            var found = false;
            foreach (var status in player!.Statuses)
            {
                if (blastArrowIds.Contains(status.Id))
                {
                    fraction = TimedFraction(status.RemainingTime, BlastArrowSeconds, ref blastArrowFirstSeen, ref blastArrowTimeKnown, ref blastArrowLastRemaining);
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                blastArrowFirstSeen = 0;
                blastArrowTimeKnown = false;
                blastArrowLastRemaining = 0f;
                return;
            }
        }

        Cover(sample, () => DrawBlastArrow(fraction), BlastArrowElement);
    }

    private void DrawBlastArrow(float fraction)
    {
        if (!LayoutManager.IsShownNow(BlastArrowElement)
            || !auraTextures.TryGetValue("blast_arrow_left", out var left)
            || !auraTextures.TryGetValue("blast_arrow_right", out var right)
            || !auraTextures.TryGetValue("blast_arrow_left_gray", out var leftGray)
            || !auraTextures.TryGetValue("blast_arrow_right_gray", out var rightGray))
            return;

        var (pos, size) = LayoutManager.GetRect(BlastArrowElement.Layout);
        if (size.X < 2f || size.Y < 2f)
            return;

        var width = MathF.Min(MathF.Round(size.Y * BlastArrowAspect), MathF.Round(size.X / 2f));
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
