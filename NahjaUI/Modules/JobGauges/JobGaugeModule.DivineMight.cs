using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using NahjaUI.Core.Layout;
using NahjaUI.Game;

namespace NahjaUI.Modules.JobGauges;

/// <summary>
/// The aura of Divine Might of the Paladin (Royal Authority grants it for 30 seconds: the next Holy Spirit or Holy Circle is instant and stronger). One arch of
/// holy light above the character, over the one of Goring Blade (the two can be on together). It works as a timer: the desaturated arch is always there and the arch
/// in color is cut from the right toward the left while the 30 seconds run out.
/// </summary>
internal sealed partial class JobGaugeModule
{
    // The width of the arch over its height (the image is 960 x 576, like every top aura).
    private const float DivineMightAspect = 960f / 576f;

    // The duration of the status (the time left over this is the part in color).
    private const float DivineMightSeconds = 30f;

    public LayoutElement DivineMightElement { get; private set; } = null!;

    // The id is read from the English table by name, so it does not depend on the language of the game.
    private static HashSet<uint>? divineMightIds;
    private long divineMightFirstSeen;
    private bool divineMightTimeKnown;
    private float divineMightLastRemaining;

    private void RegisterDivineMightElement()
    {
        // Above the character, over the arch of Goring Blade (both can be on at once).
        DivineMightElement = plugin.Layout.Register("gauge.pld.divinemight", "Paladin Divine Might aura", new ElementLayout
        {
            AttachTo = "gauge.pld.goringblade",
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = -30,
            Width = 150,
            Height = 90
        });
    }

    // The real status while playing; a sample while the page is open or the elements are unlocked, so it can be placed.
    private void DrawDivineMightAura(PaladinGaugeSettings settings, UnitSnapshot? player, uint previewJob, bool unlock)
    {
        if (!settings.ShowDivineMightAura)
            return;

        var isPaladin = player is null || player.JobId == PaladinJobId;
        var shown = previewJob == PaladinJobId || (isPaladin && (unlock || player is not null));
        if (!shown)
            return;

        var sample = previewJob == PaladinJobId || unlock || player is null;
        var fraction = 1f;
        if (!sample)
        {
            divineMightIds ??= StatusIdsNamed("Divine Might");

            var found = false;
            foreach (var status in player!.Statuses)
            {
                if (divineMightIds.Contains(status.Id))
                {
                    fraction = TimedFraction(status.RemainingTime, DivineMightSeconds, ref divineMightFirstSeen, ref divineMightTimeKnown, ref divineMightLastRemaining);
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                divineMightFirstSeen = 0;
                divineMightTimeKnown = false;
                divineMightLastRemaining = 0f;
                return;
            }
        }

        Cover(sample, () => DrawDivineMight(settings, fraction), DivineMightElement);
    }

    // The arch keeps the proportions of its image inside the box.
    private void DrawDivineMight(PaladinGaugeSettings settings, float fraction)
    {
        if (!LayoutManager.IsShownNow(DivineMightElement)
            || !auraTextures.TryGetValue("divine_might", out var texture) || !auraTextures.TryGetValue("divine_might_gray", out var gray))
            return;

        var (pos, size) = LayoutManager.GetRect(DivineMightElement.Layout);
        if (size.X < 2f || size.Y < 2f)
            return;

        var width = MathF.Min(size.X, MathF.Round(size.Y * DivineMightAspect));
        var height = MathF.Round(width / DivineMightAspect);
        var min = new Vector2(MathF.Round(pos.X + (size.X - width) / 2f), MathF.Round(pos.Y + (size.Y - height) / 2f));

        var tint = ImGui.GetColorU32(new Vector4(1f, 1f, 1f, Math.Clamp(settings.DivineMightAuraOpacity, 0f, 1f)));
        var max = min + new Vector2(width, height);
        var drawList = ImGui.GetBackgroundDrawList();

        // The desaturated arch is always there.
        drawList.AddImage(gray.Handle, min, max, new Vector2(0f, 0f), new Vector2(1f, 1f), DepletedTint(tint));

        // The part in color is what is left of the time: it is cut from the right edge toward the left as the seconds run out.
        if (fraction <= 0f)
            return;

        var colorEnd = min.X + width * Math.Clamp(fraction, 0f, 1f);

        drawList.PushClipRect(min, new Vector2(colorEnd, max.Y), true);
        drawList.AddImage(texture.Handle, min, max, new Vector2(0f, 0f), new Vector2(1f, 1f), tint);
        drawList.PopClipRect();
    }
}
