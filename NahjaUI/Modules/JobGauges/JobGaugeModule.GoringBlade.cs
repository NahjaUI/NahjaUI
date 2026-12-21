using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using NahjaUI.Core.Layout;
using NahjaUI.Game;

namespace NahjaUI.Modules.JobGauges;

/// <summary>
/// The aura of Goring Blade Ready of the Paladin (Fight or Flight lets the Paladin use Goring Blade for 30 seconds). One arch of silver blades and
/// red-orange energy above the character, like the arch of Hawk's Eye. It works as a timer: the desaturated arch is always there and the arch in color is
/// cut from the right toward the left while the 30 seconds run out.
/// </summary>
internal sealed partial class JobGaugeModule
{
    // The width of the arch over its height (the image is 960 x 576, like every top aura).
    private const float GoringBladeAspect = 960f / 576f;

    // The duration of the status (the time left over this is the part in color).
    private const float GoringBladeSeconds = 30f;

    public LayoutElement GoringBladeElement { get; private set; } = null!;

    // The id is read from the English table by name, so it does not depend on the language of the game.
    private static HashSet<uint>? goringBladeIds;
    private long goringBladeFirstSeen;
    private bool goringBladeTimeKnown;
    private float goringBladeLastRemaining;

    private void RegisterGoringBladeElement()
    {
        // Above the character, like the arches of Hawk's Eye and Freecure (the jobs never meet).
        GoringBladeElement = plugin.Layout.Register("gauge.pld.goringblade", "Paladin Goring Blade aura", new ElementLayout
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
    private void DrawGoringBladeAura(PaladinGaugeSettings settings, UnitSnapshot? player, uint previewJob, bool unlock)
    {
        if (!settings.ShowGoringBladeAura)
            return;

        var isPaladin = player is null || player.JobId == PaladinJobId;
        var shown = previewJob == PaladinJobId || (isPaladin && (unlock || player is not null));
        if (!shown)
            return;

        var sample = previewJob == PaladinJobId || unlock || player is null;
        var fraction = 1f;
        if (!sample)
        {
            goringBladeIds ??= StatusIdsNamed("Goring Blade Ready");

            var found = false;
            foreach (var status in player!.Statuses)
            {
                if (goringBladeIds.Contains(status.Id))
                {
                    fraction = TimedFraction(status.RemainingTime, GoringBladeSeconds, ref goringBladeFirstSeen, ref goringBladeTimeKnown, ref goringBladeLastRemaining);
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                goringBladeFirstSeen = 0;
                goringBladeTimeKnown = false;
                goringBladeLastRemaining = 0f;
                return;
            }
        }

        Cover(sample, () => DrawGoringBlade(settings, fraction), GoringBladeElement);
    }

    // The arch keeps the proportions of its image inside the box.
    private void DrawGoringBlade(PaladinGaugeSettings settings, float fraction)
    {
        if (!LayoutManager.IsShownNow(GoringBladeElement)
            || !auraTextures.TryGetValue("goring_blade", out var texture) || !auraTextures.TryGetValue("goring_blade_gray", out var gray))
            return;

        var (pos, size) = LayoutManager.GetRect(GoringBladeElement.Layout);
        if (size.X < 2f || size.Y < 2f)
            return;

        var width = MathF.Min(size.X, MathF.Round(size.Y * GoringBladeAspect));
        var height = MathF.Round(width / GoringBladeAspect);
        var min = new Vector2(MathF.Round(pos.X + (size.X - width) / 2f), MathF.Round(pos.Y + (size.Y - height) / 2f));

        var tint = ImGui.GetColorU32(new Vector4(1f, 1f, 1f, Math.Clamp(settings.GoringBladeAuraOpacity, 0f, 1f)));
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
