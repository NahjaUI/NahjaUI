using System;
using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using NahjaUI.Core.Layout;
using NahjaUI.Game;
using NahjaUI.Modules.Trackers;

namespace NahjaUI.Modules.JobGauges;

/// <summary>
/// The auras of Verfire Ready and Verstone Ready of the Red Mage. Two flame arcs, one at each side of the character: the box is the LEFT arc and the right one is its
/// mirror about the middle of the screen (the same standard as the other jobs). With only one of the two procs on, both
/// arcs are of that proc; with both on, Verstone is the left arc and Verfire the right one. Each works as a timer, like Sacred Sight: the desaturated arc is
/// always there and the arc in color shrinks from the top down while the 30 seconds run out. Until the game gives the time, the arc is entirely in color.
/// </summary>
internal sealed partial class JobGaugeModule
{
    // The width of the arc over its height (the images are 360 x 720, the standard).
    private const float RedMageAuraAspect = 360f / 720f;

    // The duration of both statuses.
    private const float RedMageProcSeconds = 30f;

    // How much of its brightness the desaturated Verstone keeps (1 = the image as it is). Lower it to make the spent time stand out more.
    private const float VerstoneGrayLevel = 0.45f;

    private static uint verfireReadyId;
    private static uint verstoneReadyId;
    private static bool redMageProcIdsFound;

    private long verfireFirstSeen;
    private bool verfireTimeKnown;
    private float verfireLastRemaining;
    private long verstoneFirstSeen;
    private bool verstoneTimeKnown;
    private float verstoneLastRemaining;

    // The two arches above the character: Prefulgence (Prefulgence Ready, 30 s after Manafication) and Vice of Thorns (Thorned Flourish, 30 s after Embolden).
    // Their images are 960 x 576, like every top aura. The part in color is cut from the right edge toward the left as the 30 seconds run out.
    private const float RedMageArchAspect = 960f / 576f;
    private const float RedMageBurstSeconds = 30f;

    private static uint prefulgenceReadyId;
    private static uint thornedFlourishId;
    private static bool redMageBurstIdsFound;

    private long prefulgenceFirstSeen;
    private bool prefulgenceTimeKnown;
    private float prefulgenceLastRemaining;
    private long thornedFirstSeen;
    private bool thornedTimeKnown;
    private float thornedLastRemaining;

    public LayoutElement RedProcAurasElement { get; private set; } = null!;

    public LayoutElement RedPrefulgenceElement { get; private set; } = null!;

    public LayoutElement RedThornedElement { get; private set; } = null!;

    private void RegisterRedMageAuraElement()
    {
        // The box is the arc of the LEFT side (its height is the size, the width follows the proportion of the image): the arc of the right side is its mirror about the
        // middle of the screen, so there is only one thing to place. The first lateral of the job is 195 px from the middle, 180 px high.
        RedProcAurasElement = plugin.Layout.Register("gauge.rdm.procauras.left", "Red Mage Verfire and Verstone auras (left arc; the right one is its mirror)", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = -150,
            OffsetY = 120,
            Width = 90,
            Height = 180
        });

        // Above the character.
        RedPrefulgenceElement = plugin.Layout.Register("gauge.rdm.prefulgence", "Red Mage Prefulgence aura", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = -60,
            Width = 150,
            Height = 90
        });

        // Hung from the one of Prefulgence, above it (both can be on together after Embolden and Manafication); if the Prefulgence aura is off, it takes its place.
        RedThornedElement = plugin.Layout.Register("gauge.rdm.thornedflourish", "Red Mage Vice of Thorns aura", new ElementLayout
        {
            AttachTo = "gauge.rdm.prefulgence",
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = -50,
            Width = 150,
            Height = 90
        });
    }

    // The real statuses while playing; a sample (both on) while the page is open or the elements are unlocked, so it can be placed.
    private void DrawRedMageProcAuras(RedMageGaugeSettings settings, UnitSnapshot? player, uint previewJob, bool unlock, bool isRedMage)
    {
        if (!settings.ShowProcAuras)
            return;

        var shown = previewJob == RedMageJobId || (isRedMage && (unlock || player is not null));
        if (!shown)
            return;

        var sample = previewJob == RedMageJobId || unlock || player is null;

        // The part of the time left of each proc (1 = all of it), or -1 while that proc is not on.
        var verfire = 1f;
        var verstone = 1f;
        if (!sample)
        {
            if (!redMageProcIdsFound)
            {
                verfireReadyId = TrackerPresets.FindStatus("Verfire Ready");
                verstoneReadyId = TrackerPresets.FindStatus("Verstone Ready");
                redMageProcIdsFound = true;
            }

            verfire = -1f;
            verstone = -1f;
            foreach (var status in player!.Statuses)
            {
                if (verfireReadyId != 0 && status.Id == verfireReadyId)
                    verfire = TimedFraction(status.RemainingTime, RedMageProcSeconds, ref verfireFirstSeen, ref verfireTimeKnown, ref verfireLastRemaining);
                else if (verstoneReadyId != 0 && status.Id == verstoneReadyId)
                    verstone = TimedFraction(status.RemainingTime, RedMageProcSeconds, ref verstoneFirstSeen, ref verstoneTimeKnown, ref verstoneLastRemaining);
            }

            if (verfire < 0f)
            {
                verfireFirstSeen = 0;
                verfireTimeKnown = false;
                verfireLastRemaining = 0f;
            }

            if (verstone < 0f)
            {
                verstoneFirstSeen = 0;
                verstoneTimeKnown = false;
                verstoneLastRemaining = 0f;
            }

            if (verfire < 0f && verstone < 0f)
                return;
        }

        // The cover of the game's windows holds both arcs.
        var (leftPos, leftSize) = LayoutManager.GetRect(RedProcAurasElement.Layout);
        var rightMinX = MathF.Round(2f * MirrorAxisX(RedProcAurasElement) - (leftPos.X + leftSize.X));
        CoverBox(sample, () => DrawRedMageProcArcs(settings, verfire, verstone),
            new Vector2(MathF.Min(leftPos.X, rightMinX), leftPos.Y), new Vector2(MathF.Max(leftPos.X + leftSize.X, rightMinX + leftSize.X), leftPos.Y + leftSize.Y));
    }

    private void DrawRedMageProcArcs(RedMageGaugeSettings settings, float verfire, float verstone)
    {
        if (!LayoutManager.IsShownNow(RedProcAurasElement))
            return;

        // Only Verstone: its two arcs. Only Verfire: its two arcs. Both: Verstone on the left and Verfire on the right.
        var leftIsVerstone = verstone >= 0f;
        var rightIsVerfire = verfire >= 0f;
        var leftName = leftIsVerstone ? "verstone" : "verfire";
        var rightName = rightIsVerfire ? "verfire" : "verstone";
        var leftFraction = leftIsVerstone ? verstone : verfire;
        var rightFraction = rightIsVerfire ? verfire : verstone;

        if (!auraTextures.TryGetValue($"{leftName}_left", out var left)
            || !auraTextures.TryGetValue($"{leftName}_left_gray", out var leftGray)
            || !auraTextures.TryGetValue($"{rightName}_right", out var right)
            || !auraTextures.TryGetValue($"{rightName}_right_gray", out var rightGray))
            return;

        var (pos, size) = LayoutManager.GetRect(RedProcAurasElement.Layout);
        if (size.X < 2f || size.Y < 2f)
            return;

        var tint = ImGui.GetColorU32(new Vector4(1f, 1f, 1f, Math.Clamp(settings.ProcAuraOpacity, 0f, 1f)));
        var end = pos + size;
        var drawList = ImGui.GetBackgroundDrawList();

        // The arc of the right side is the mirror of the one that was placed, about the middle of the screen.
        var leftMax = end;
        var rightMin = new Vector2(MathF.Round(2f * MirrorAxisX(RedProcAurasElement) - end.X), pos.Y);
        var rightMax = rightMin + size;
        var uv0 = new Vector2(0f, 0f);
        var uv1 = new Vector2(1f, 1f);

        // The desaturated Verstone is almost white, so it hardly differs from the arc in color: its gray copy is drawn darker so the time that ran out is seen.
        var opacity = Math.Clamp(settings.ProcAuraOpacity, 0f, 1f);
        var leftGrayTint = leftName == "verstone" ? ImGui.GetColorU32(new Vector4(VerstoneGrayLevel, VerstoneGrayLevel, VerstoneGrayLevel, opacity)) : tint;
        var rightGrayTint = rightName == "verstone" ? ImGui.GetColorU32(new Vector4(VerstoneGrayLevel, VerstoneGrayLevel, VerstoneGrayLevel, opacity)) : tint;
        drawList.AddImage(leftGray.Handle, pos, leftMax, uv0, uv1, leftGrayTint);
        drawList.AddImage(rightGray.Handle, rightMin, rightMax, uv0, uv1, rightGrayTint);

        // The part in color is what is left of the time of each proc: its top edge goes down as the seconds run out.
        var leftTop = end.Y - size.Y * Math.Clamp(leftFraction, 0f, 1f);
        drawList.PushClipRect(new Vector2(pos.X, leftTop), leftMax, true);
        drawList.AddImage(left.Handle, pos, leftMax, uv0, uv1, tint);
        drawList.PopClipRect();

        var rightTop = end.Y - size.Y * Math.Clamp(rightFraction, 0f, 1f);
        drawList.PushClipRect(new Vector2(rightMin.X, rightTop), rightMax, true);
        drawList.AddImage(right.Handle, rightMin, rightMax, uv0, uv1, tint);
        drawList.PopClipRect();
    }

    // Prefulgence and Vice of Thorns: one arch each, while their statuses are on. A sample (both on) while the page is open or the elements are unlocked.
    private void DrawRedMageBurstAuras(RedMageGaugeSettings settings, UnitSnapshot? player, uint previewJob, bool unlock, bool isRedMage)
    {
        var shown = previewJob == RedMageJobId || (isRedMage && (unlock || player is not null));
        if (!shown || (!settings.ShowPrefulgenceAura && !settings.ShowViceOfThornsAura))
            return;

        var sample = previewJob == RedMageJobId || unlock || player is null;
        var prefulgence = 1f;
        var thorned = 1f;
        if (!sample)
        {
            if (!redMageBurstIdsFound)
            {
                prefulgenceReadyId = TrackerPresets.FindStatus("Prefulgence Ready");
                thornedFlourishId = TrackerPresets.FindStatus("Thorned Flourish");
                redMageBurstIdsFound = true;
            }

            prefulgence = -1f;
            thorned = -1f;
            foreach (var status in player!.Statuses)
            {
                if (prefulgenceReadyId != 0 && status.Id == prefulgenceReadyId)
                    prefulgence = TimedFraction(status.RemainingTime, RedMageBurstSeconds, ref prefulgenceFirstSeen, ref prefulgenceTimeKnown, ref prefulgenceLastRemaining);
                else if (thornedFlourishId != 0 && status.Id == thornedFlourishId)
                    thorned = TimedFraction(status.RemainingTime, RedMageBurstSeconds, ref thornedFirstSeen, ref thornedTimeKnown, ref thornedLastRemaining);
            }

            if (prefulgence < 0f)
            {
                prefulgenceFirstSeen = 0;
                prefulgenceTimeKnown = false;
                prefulgenceLastRemaining = 0f;
            }

            if (thorned < 0f)
            {
                thornedFirstSeen = 0;
                thornedTimeKnown = false;
                thornedLastRemaining = 0f;
            }
        }

        if (settings.ShowPrefulgenceAura && prefulgence >= 0f)
            Cover(sample, () => DrawRedMageArch(RedPrefulgenceElement, "prefulgence", settings.BurstAuraOpacity, prefulgence), RedPrefulgenceElement);

        if (settings.ShowViceOfThornsAura && thorned >= 0f)
            Cover(sample, () => DrawRedMageArch(RedThornedElement, "thorned_flourish", settings.BurstAuraOpacity, thorned), RedThornedElement);
    }

    // The arch keeps the proportions of its image inside the box; the part in color is cut from the right edge toward the left.
    private void DrawRedMageArch(LayoutElement element, string name, float opacity, float fraction)
    {
        if (!LayoutManager.IsShownNow(element) || !auraTextures.TryGetValue(name, out var texture) || !auraTextures.TryGetValue($"{name}_gray", out var gray))
            return;

        var (pos, size) = LayoutManager.GetRect(element.Layout);
        if (size.X < 2f || size.Y < 2f)
            return;

        var width = MathF.Min(size.X, MathF.Round(size.Y * RedMageArchAspect));
        var height = MathF.Round(width / RedMageArchAspect);
        var min = new Vector2(MathF.Round(pos.X + (size.X - width) / 2f), MathF.Round(pos.Y + (size.Y - height) / 2f));
        var max = min + new Vector2(width, height);

        var tint = ImGui.GetColorU32(new Vector4(1f, 1f, 1f, Math.Clamp(opacity, 0f, 1f)));
        var drawList = ImGui.GetBackgroundDrawList();
        drawList.AddImage(gray.Handle, min, max, new Vector2(0f, 0f), new Vector2(1f, 1f), tint);

        if (fraction <= 0f)
            return;

        var colorEnd = min.X + width * Math.Clamp(fraction, 0f, 1f);
        drawList.PushClipRect(min, new Vector2(colorEnd, max.Y), true);
        drawList.AddImage(texture.Handle, min, max, new Vector2(0f, 0f), new Vector2(1f, 1f), tint);
        drawList.PopClipRect();
    }
}
