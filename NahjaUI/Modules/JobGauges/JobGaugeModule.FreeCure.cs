using System;
using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using NahjaUI.Core.Layout;
using NahjaUI.Game;

namespace NahjaUI.Modules.JobGauges;

/// <summary>
/// The aura of Freecure of the White Mage (Cure has a chance to make the next Cure II cost no MP). One soft arch of teal mist with faint leaves and vines,
/// above the character, like the arch of Thunderhead of the Black Mage. It works as a timer, like Sacred Sight: the desaturated arch is always there and
/// the arch in color is cut from the right toward the left while the 15 seconds run out (what is left in color is the left part).
/// </summary>
internal sealed partial class JobGaugeModule
{
    // The status Freecure of the game.
    private const uint FreeCureStatusId = 155;

    // The width of the arch over its height (the image is 960 x 360, like every top aura).
    private const float FreeCureAspect = 960f / 576f;

    // The duration of the status (the time left over this is the part in color).
    private const float FreeCureSeconds = 15f;

    public LayoutElement FreeCureElement { get; private set; } = null!;

    private long freeCureFirstSeen;
    private bool freeCureTimeKnown;
    private float freeCureLastRemaining;

    // The fraction of time left of an aura that works as a timer. The game sends the time of a status a little late (up to about a second): when the
    // status has just appeared, and when it is refreshed by a new proc (Hawk's Eye hit again, Freecure again) it reports no time for a moment. Meanwhile the
    // aura counts as full (for up to two seconds when it is a refresh), so it does not flash desaturated. firstSeen is the moment of the last report with time (the first sight
    // before there is one); lastRemaining is the time that report gave. A status that really ran out is not held: by the count, it had no time left.
    private static float TimedFraction(float remaining, float total, ref long firstSeen, ref bool timeKnown, ref float lastRemaining)
    {
        var now = Stopwatch.GetTimestamp();
        if (firstSeen == 0)
            firstSeen = now;

        if (remaining > 0f)
        {
            timeKnown = true;
            firstSeen = now;
            lastRemaining = remaining;
            return Math.Clamp(remaining / total, 0f, 1f);
        }

        var since = (float)Stopwatch.GetElapsedTime(firstSeen, now).TotalSeconds;
        // Never had a time: it counts as a status without a duration (full), however long it takes for the time to arrive.
        if (!timeKnown)
            return 1f;

        return since < 2f && lastRemaining - since > 0.5f ? 1f : 0f;
    }

    private void RegisterFreeCureElement()
    {
        // Hung from the arch of Divine Grace, above it (the two can be on together).
        FreeCureElement = plugin.Layout.Register("gauge.whm.freecure", "White Mage Freecure aura", new ElementLayout
        {
            AttachTo = "gauge.whm.divinegrace",
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = -30,
            Width = 150,
            Height = 90
        });
    }

    // The Conjurer has Cure too, so it shows the aura like the White Mage does (the proc comes before the job does).
    private static bool IsWhiteMageOrConjurer(UnitSnapshot? player)
        => player is null || NahjaUI.Game.GameNames.ProfileJobId(player.JobId) == WhiteMageJobId;

    // The real status while playing; a sample while the page is open or the elements are unlocked, so it can be placed.
    private void DrawFreeCureAura(WhiteMageAuraSettings settings, UnitSnapshot? player, uint previewJob, bool unlock)
    {
        if (!settings.ShowFreeCureAura)
            return;

        var isWhiteMage = IsWhiteMageOrConjurer(player);
        var shown = previewJob == WhiteMageJobId || (isWhiteMage && (unlock || player is not null));
        if (!shown)
            return;

        var sample = previewJob == WhiteMageJobId || unlock || player is null;
        var fraction = 1f;
        if (!sample)
        {
            var found = false;
            foreach (var status in player!.Statuses)
            {
                if (status.Id == FreeCureStatusId)
                {
                    fraction = TimedFraction(status.RemainingTime, FreeCureSeconds, ref freeCureFirstSeen, ref freeCureTimeKnown, ref freeCureLastRemaining);
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                freeCureFirstSeen = 0;
                freeCureTimeKnown = false;
                freeCureLastRemaining = 0f;
                return;
            }
        }

        Cover(sample, () => DrawFreeCure(settings, fraction), FreeCureElement);
    }

    // The arch keeps the proportions of its image inside the box.
    private void DrawFreeCure(WhiteMageAuraSettings settings, float fraction)
    {
        if (!LayoutManager.IsShownNow(FreeCureElement)
            || !auraTextures.TryGetValue("free_cure", out var texture) || !auraTextures.TryGetValue("free_cure_gray", out var gray))
            return;

        var (pos, size) = LayoutManager.GetRect(FreeCureElement.Layout);
        if (size.X < 2f || size.Y < 2f)
            return;

        var width = MathF.Min(size.X, MathF.Round(size.Y * FreeCureAspect));
        var height = MathF.Round(width / FreeCureAspect);
        var min = new Vector2(MathF.Round(pos.X + (size.X - width) / 2f), MathF.Round(pos.Y + (size.Y - height) / 2f));

        var tint = ImGui.GetColorU32(new Vector4(1f, 1f, 1f, Math.Clamp(settings.FreeCureAuraOpacity, 0f, 1f)));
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
