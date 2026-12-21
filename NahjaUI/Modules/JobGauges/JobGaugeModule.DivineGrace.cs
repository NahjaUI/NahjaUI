using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using NahjaUI.Core.Layout;
using NahjaUI.Game;

namespace NahjaUI.Modules.JobGauges;

/// <summary>
/// The aura of Divine Grace of the White Mage (Temperance grants it for 30 seconds: Divine Caress can follow it). One arch of light above the character, under the
/// one of Freecure (the two can be on together). It works as a timer: the desaturated arch is always there and the arch in color is cut from the right toward the
/// left while the 30 seconds run out.
/// </summary>
internal sealed partial class JobGaugeModule
{
    // The width of the arch over its height (the image is 960 x 360, like every top aura).
    private const float DivineGraceAspect = 960f / 576f;

    // The duration of the status (the time left over this is the part in color).
    private const float DivineGraceSeconds = 30f;

    public LayoutElement DivineGraceElement { get; private set; } = null!;

    // The id is read from the English table by name, so it does not depend on the language of the game.
    private static HashSet<uint>? divineGraceIds;
    private long divineGraceFirstSeen;
    private bool divineGraceTimeKnown;
    private float divineGraceLastRemaining;

    private void RegisterDivineGraceElement()
    {
        // Above the character, under the arch of Freecure (both can be on at once).
        DivineGraceElement = plugin.Layout.Register("gauge.whm.divinegrace", "White Mage Divine Grace aura", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 0,
            Width = 150,
            Height = 90
        });
    }

    // The real status while playing; a sample while the page is open or the elements are unlocked, so it can be placed.
    private void DrawDivineGraceAura(WhiteMageAuraSettings settings, UnitSnapshot? player, uint previewJob, bool unlock)
    {
        if (!settings.ShowDivineGraceAura)
            return;

        var isWhiteMage = player is null || player.JobId == WhiteMageJobId;
        var shown = previewJob == WhiteMageJobId || (isWhiteMage && (unlock || player is not null));
        if (!shown)
            return;

        var sample = previewJob == WhiteMageJobId || unlock || player is null;
        var fraction = 1f;
        if (!sample)
        {
            divineGraceIds ??= StatusIdsNamed("Divine Grace");

            var found = false;
            foreach (var status in player!.Statuses)
            {
                if (divineGraceIds.Contains(status.Id))
                {
                    fraction = TimedFraction(status.RemainingTime, DivineGraceSeconds, ref divineGraceFirstSeen, ref divineGraceTimeKnown, ref divineGraceLastRemaining);
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                divineGraceFirstSeen = 0;
                divineGraceTimeKnown = false;
                divineGraceLastRemaining = 0f;
                return;
            }
        }

        Cover(sample, () => DrawDivineGrace(settings, fraction), DivineGraceElement);
    }

    // The arch keeps the proportions of its image inside the box.
    private void DrawDivineGrace(WhiteMageAuraSettings settings, float fraction)
    {
        if (!LayoutManager.IsShownNow(DivineGraceElement)
            || !auraTextures.TryGetValue("divine_grace", out var texture) || !auraTextures.TryGetValue("divine_grace_gray", out var gray))
            return;

        var (pos, size) = LayoutManager.GetRect(DivineGraceElement.Layout);
        if (size.X < 2f || size.Y < 2f)
            return;

        var width = MathF.Min(size.X, MathF.Round(size.Y * DivineGraceAspect));
        var height = MathF.Round(width / DivineGraceAspect);
        var min = new Vector2(MathF.Round(pos.X + (size.X - width) / 2f), MathF.Round(pos.Y + (size.Y - height) / 2f));

        var tint = ImGui.GetColorU32(new Vector4(1f, 1f, 1f, Math.Clamp(settings.DivineGraceAuraOpacity, 0f, 1f)));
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
