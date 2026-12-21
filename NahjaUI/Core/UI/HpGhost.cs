using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace NahjaUI.Core.Ui;

/// <summary>
/// The "ghost" of the HP bars, like the game's own: the bar and the number always show the real HP at once, and what was just lost stays for a moment as a
/// paler, desaturated piece that shrinks until it is gone; what was just healed is first that paler tone and fades into the normal color. It only marks a recent
/// change (real data); nothing is delayed. One state per unit and bar, thrown away when the unit stops being drawn.
/// </summary>
internal static class HpGhost
{
    // How long the lost piece stays whole before it starts to shrink, and how fast it shrinks afterwards (the part left is divided by e every 1 / rate seconds).
    private const float HoldSeconds = 0.15f;
    private const float ShrinkRate = 9f;

    // The trail never shrinks slower than this (fractions of the bar per second), so a trail of the whole bar is gone in well under a second.
    private const float MinShrinkSpeed = 2f;

    // How long the healed piece takes to turn into the normal color.
    private const float HealSeconds = 0.5f;

    // A bar that was not drawn for this long starts again: a new target does not animate from the old one.
    private const float StaleSeconds = 0.5f;

    private sealed class State
    {
        public float Fraction;
        public uint MaxHp;
        public float Trail;
        public double HoldUntil;
        public float HealFrom = -1f;
        public double HealAt;
        public double Seen;
    }

    private static readonly Dictionary<(uint Id, int Site), State> States = new();
    private static double lastPrune;

    /// <summary>
    /// Call right after the fill of an HP bar. <paramref name="site"/> tells apart the bars of the same unit (two frames showing the same target).
    /// <paramref name="color"/> is the color of the fill; the ghost is derived from it.
    /// </summary>
    public static void Draw(ImDrawListPtr drawList, uint entityId, int site, float fraction, uint maxHp, Vector2 min, Vector2 max, Vector4 color, float rounding)
    {
        if (maxHp == 0)
            return;

        var now = ImGui.GetTime();
        Prune(now);

        var key = (entityId, site);
        if (!States.TryGetValue(key, out var state))
        {
            States[key] = new State { Fraction = fraction, MaxHp = maxHp, Trail = fraction, Seen = now };
            return;
        }

        var dt = (float)Math.Clamp(now - state.Seen, 0d, 0.1d);

        // Dead, raised, a new maximum (level sync) or a bar that was away: jump straight to the real value.
        var jump = now - state.Seen > StaleSeconds || state.MaxHp != maxHp || fraction <= 0f || state.Fraction <= 0f;
        state.Seen = now;
        if (jump)
        {
            state.Fraction = fraction;
            state.MaxHp = maxHp;
            state.Trail = fraction;
            state.HealFrom = -1f;
            return;
        }

        if (fraction < state.Fraction - 0.0005f)
        {
            // Damage: the piece lost joins what is still left of the previous one.
            // The wait only starts with a new trail: with continuous damage the hits must not keep the old one from shrinking.
            if (state.Trail <= state.Fraction + 0.0005f)
                state.HoldUntil = now + HoldSeconds;

            state.Trail = MathF.Max(state.Trail, state.Fraction);
            if (state.HealFrom >= fraction)
                state.HealFrom = -1f;
        }
        else if (fraction > state.Fraction + 0.0005f)
        {
            // Heal: the pale piece starts at where the HP was (or at the start of the one that is still fading).
            state.HealFrom = state.HealFrom < 0f || now - state.HealAt >= HealSeconds ? state.Fraction : MathF.Min(state.HealFrom, state.Fraction);
            state.HealAt = now;
        }

        state.Fraction = fraction;

        if (state.Trail > fraction && now > state.HoldUntil)
        {
            var gap = state.Trail - fraction;
            var step = MathF.Max(gap * (1f - MathF.Exp(-ShrinkRate * dt)), MinShrinkSpeed * dt);
            state.Trail = gap - step <= 0.002f ? fraction : state.Trail - step;
            if (state.Trail - fraction < 0.002f)
                state.Trail = fraction;
        }
        else if (state.Trail < fraction)
        {
            state.Trail = fraction;
        }

        var width = max.X - min.X;
        var fillRight = MathF.Round(min.X + width * fraction);

        if (state.Trail > fraction)
        {
            var trailRight = MathF.Round(min.X + width * state.Trail);
            if (trailRight > fillRight)
                Segment(drawList, min, max, fillRight, trailRight, Pale(color, 0.9f), rounding);
        }

        if (state.HealFrom >= 0f)
        {
            var t = (float)((now - state.HealAt) / HealSeconds);
            if (t >= 1f)
            {
                state.HealFrom = -1f;
            }
            else
            {
                var from = MathF.Round(min.X + width * state.HealFrom);
                if (fillRight > from)
                    Segment(drawList, min, max, from, fillRight, Pale(color, 0.85f * (1f - t)), rounding);
            }
        }
    }

    // The whole rounded bar cut by a clip rectangle, so the piece follows the corners of the bar.
    private static void Segment(ImDrawListPtr drawList, Vector2 min, Vector2 max, float left, float right, uint color, float rounding)
    {
        drawList.PushClipRect(new Vector2(left, min.Y), new Vector2(right, max.Y), true);
        drawList.AddRectFilled(min, max, color, rounding);
        drawList.PopClipRect();
    }

    // The color of the bar, desaturated and a little lighter.
    private static uint Pale(Vector4 color, float alpha)
    {
        var grey = 0.299f * color.X + 0.587f * color.Y + 0.114f * color.Z;
        var rgb = Vector3.Lerp(new Vector3(color.X, color.Y, color.Z), new Vector3(grey), 0.6f);
        rgb = Vector3.Lerp(rgb, Vector3.One, 0.2f);
        return ImGui.GetColorU32(new Vector4(rgb, alpha * color.W));
    }

    private static void Prune(double now)
    {
        if (now - lastPrune < 5d)
            return;

        lastPrune = now;
        var old = new List<(uint, int)>();
        foreach (var pair in States)
        {
            if (now - pair.Value.Seen > 10d)
                old.Add(pair.Key);
        }

        foreach (var key in old)
            States.Remove(key);
    }
}
