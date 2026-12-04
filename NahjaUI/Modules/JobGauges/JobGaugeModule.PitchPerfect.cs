﻿using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using NahjaUI.Core.Layout;
using NahjaUI.Game;

namespace NahjaUI.Modules.JobGauges;

/// <summary>
/// The aura of Pitch Perfect of the Bard: three orbs under the Hawk's Eye arch, one for each stack of the Repertoire of Wanderer's Minuet (up to 3). The orbs in
/// grey are always there while the Minuet plays and each stack lights one in color, like a charger; with the three stacks the orbs pulse (Pitch Perfect is
/// worth using). It replaces the Repertoire row of the gauge.
/// </summary>
internal sealed partial class JobGaugeModule
{
    private const int PitchPerfectOrbs = 3;
    private const float PitchPerfectUrgentSeconds = 3f;

    public LayoutElement PitchPerfectElement { get; private set; } = null!;

    private void RegisterPitchPerfectElement()
    {
        PitchPerfectElement = plugin.Layout.Register("gauge.brd.pitchperfect", "Bard Pitch Perfect aura", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 70,
            Width = 120,
            Height = 40
        });
    }

    // The real stacks while the Minuet plays; a sample (two orbs lit) while the page is open or the elements are unlocked, so it can be placed.
    private void DrawPitchPerfectAura(GameSnapshot snapshot, BardAuraSettings settings, UnitSnapshot? player, uint previewJob, bool unlock)
    {
        if (!settings.ShowPitchPerfectAura)
            return;

        var shown = previewJob == BardJobId || (IsBardOrArcher(player) && (unlock || player is not null));
        if (!shown)
            return;

        var sample = previewJob == BardJobId || unlock || player is null;
        var stacks = 2;
        var secondsLeft = -1f;
        if (!sample)
        {
            // The Repertoire row only exists while the Minuet plays: out of it the orbs are not shown.
            var part = snapshot.ExtraGauge is { JobId: BardJobId } extra ? extra.Parts.FirstOrDefault(p => p.Id == "repertoire") : null;
            if (part is null)
                return;

            stacks = Math.Clamp((int)MathF.Round(part.Value), 0, PitchPerfectOrbs);
            secondsLeft = part.Value2;
        }

        // In the last 3 seconds of the Minuet no new stack can come: with stacks to spend, the orbs flash red to say "use them now".
        var urgent = stacks > 0 && secondsLeft >= 0f && secondsLeft <= PitchPerfectUrgentSeconds;
        Cover(sample, () => DrawPitchPerfect(stacks, urgent), PitchPerfectElement);
    }

    private void DrawPitchPerfect(int stacks, bool urgent)
    {
        if (!LayoutManager.IsShownNow(PitchPerfectElement)
            || !auraTextures.TryGetValue("pitch_perfect", out var color)
            || !auraTextures.TryGetValue("pitch_perfect_gray", out var gray))
            return;

        var (pos, size) = LayoutManager.GetRect(PitchPerfectElement.Layout);
        if (size.X < 2f || size.Y < 2f)
            return;

        // Square orbs, side by side and centered in the box: as big as the height allows, or a third of the width.
        var side = MathF.Floor(MathF.Min(size.Y, size.X / PitchPerfectOrbs));
        if (side < 1f)
            return;

        var left = pos.X + MathF.Round((size.X - side * PitchPerfectOrbs) / 2f);
        var top = pos.Y + MathF.Round((size.Y - side) / 2f);
        var drawList = ImGui.GetBackgroundDrawList();

        // With the three stacks the orbs breathe: Pitch Perfect is worth using now.
        var alpha = stacks >= PitchPerfectOrbs ? 0.7f + 0.3f * (0.5f + 0.5f * MathF.Sin((float)ImGui.GetTime() * 5f)) : 1f;
        var white = ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 1f));
        var tint = ImGui.GetColorU32(new Vector4(1f, 1f, 1f, alpha));

        // Urgent: the lit orbs flash fast between red and their own color.
        if (urgent)
        {
            var red = MathF.Sin((float)ImGui.GetTime() * 18f) >= 0f;
            tint = red ? ImGui.GetColorU32(new Vector4(1f, 0.25f, 0.25f, 1f)) : white;
        }

        for (var i = 0; i < PitchPerfectOrbs; i++)
        {
            var min = new Vector2(left + i * side, top);
            var max = new Vector2(min.X + side, top + side);

            drawList.AddImage(gray.Handle, min, max, new Vector2(0f, 0f), new Vector2(1f, 1f), white);
            if (i < stacks)
                drawList.AddImage(color.Handle, min, max, new Vector2(0f, 0f), new Vector2(1f, 1f), tint);
        }
    }
}
