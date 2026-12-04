using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using NahjaUI.Core.Ui;

namespace NahjaUI.Modules.CursorRing;

/// <summary>What the user can change in the cursor ring: the ring that follows the mouse and fills with the global cooldown.</summary>
[Serializable]
public class CursorRingSettings
{
    /// <summary>Off by default: it is a new element and nobody gets it without asking.</summary>
    public bool Enabled { get; set; }

    // The ring around the mouse: it fills clockwise from the top while the global cooldown runs.
    public bool ShowRing { get; set; } = true;
    public int RingSize { get; set; } = 36;
    public int RingThickness { get; set; } = 3;
    public Vector4 RingColor { get; set; } = new(1f, 1f, 1f, 0.95f);

    /// <summary>A faint full ring that stays while the global cooldown is not running, so the ring is always there to find.</summary>
    public bool ShowTrack { get; set; } = true;
    public bool OnlyInCombat { get; set; }

    /// <summary>The ring turns this color while you can move without losing anything: the global cooldown is still running (the next spell cannot start) and
    /// there is no cast in progress, or the cast is in its last seconds (the slidecast window).</summary>
    public bool ShowMoveWindow { get; set; } = true;
    public Vector4 MoveColor { get; set; } = new(0.2f, 1f, 0.3f, 0.95f);

    /// <summary>The seconds at the end of a cast in which moving no longer cancels it (slidecast).</summary>
    public float SlidecastSeconds { get; set; } = 0.5f;
}

/// <summary>
/// A ring that follows the mouse and fills with the global cooldown (like the cursor rings of WeakAuras).
/// It is only drawing: the clicks and the mouseover are the game's own. It has no place in the layout because it goes where the mouse goes.
/// </summary>
internal sealed class CursorRingModule : IDisposable
{
    private readonly Plugin plugin;

    // The settings page sets it while it is drawn: a ring that goes round by itself, to see the colours and the size.
    private bool previewThisFrame;

    public CursorRingModule(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Draw()
    {
        var settings = plugin.Configuration.CursorRing;
        var snapshot = plugin.GameData.Current;
        var preview = previewThisFrame;
        previewThisFrame = false;

        if (!settings.Enabled || !snapshot.IsLoggedIn)
            return;

        var mouse = ImGui.GetMousePos();
        var onScreen = mouse.X > -10000f && mouse.Y > -10000f;

        if (!onScreen)
            return;

        // While the camera turns with the right button the game hides its own cursor: nothing is drawn then.
        if (ImGui.IsMouseDown(ImGuiMouseButton.Right) && !ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow) && !preview)
            return;

        var drawList = ImGui.GetForegroundDrawList();
        var scale = ImGuiHelpers.GlobalScale;

        if (settings.ShowRing && (preview || !settings.OnlyInCombat || snapshot.Context.InCombat))
            DrawRing(drawList, settings, mouse, scale, snapshot, preview);
    }

    private static void DrawRing(ImDrawListPtr drawList, CursorRingSettings settings, Vector2 mouse, float scale, Game.GameSnapshot snapshot, bool preview)
    {
        var radius = Math.Max(2f, settings.RingSize * scale / 2f);
        var thickness = Math.Max(1f, settings.RingThickness * scale);
        var center = new Vector2(MathF.Floor(mouse.X) + 0.5f, MathF.Floor(mouse.Y) + 0.5f);

        // How much of the global cooldown has passed (null: it is not running).
        float? progress = null;
        var canMove = false;
        if (preview)
        {
            progress = (float)(ImGui.GetTime() % 2.5) / 2.5f;
            canMove = progress > 0.6f;
        }
        else if (snapshot.Gcd is { Active: true, Total: > 0f } gcd)
        {
            progress = Math.Clamp(gcd.Elapsed / gcd.Total, 0f, 1f);

            // The next spell cannot start yet (the global cooldown is running) and nothing is lost by moving: no cast in progress,
            // or the cast is in the last part of it, where moving does not cancel it.
            var cast = snapshot.Player?.Cast;
            canMove = progress < 1f && (cast is null || cast.TotalTime - cast.CurrentTime <= settings.SlidecastSeconds);
        }

        var ringColor = settings.ShowMoveWindow && canMove ? settings.MoveColor : settings.RingColor;

        if (settings.ShowTrack)
            drawList.AddCircle(center, radius, ImGui.GetColorU32(Faint(ringColor, 0.25f)), 96, thickness);

        if (progress is null)
            return;

        // The part that has passed, clockwise from the top. One single stroke (an arc), not one line per piece: separate thick lines leave
        // wedge-shaped gaps at every corner of the curve (the ring looked porous) and double the color where they overlap.
        var color = ImGui.GetColorU32(ringColor);
        if (progress.Value >= 0.999f)
        {
            drawList.AddCircle(center, radius, color, 96, thickness);
            return;
        }

        var start = -MathF.PI / 2f;
        var segments = Math.Max(2, (int)MathF.Ceiling(96f * progress.Value));
        drawList.PathArcTo(center, radius, start, start + 2f * MathF.PI * progress.Value, segments);
        drawList.PathStroke(color, ImDrawFlags.None, thickness);
    }

    private static Vector4 Faint(Vector4 color, float alpha) => new(color.X, color.Y, color.Z, color.W * alpha);

    public void Dispose()
    {
    }

    // ---------------------------------------------------------------- settings page

    public void DrawSettings()
    {
        var settings = plugin.Configuration.CursorRing;
        previewThisFrame = true;

        void Check(string label, bool value, Action<bool> set, string? tip = null)
        {
            if (ImGui.Checkbox(label, ref value))
            {
                set(value);
                plugin.RequestSave();
            }

            if (tip is not null)
                Widgets.Tip(tip);
        }

        void Slider(string label, int value, int min, int max, Action<int> set)
        {
            if (ImGui.SliderInt(label, ref value, min, max))
            {
                set(value);
                plugin.RequestSave();
            }
        }

        void Color(string label, Vector4 value, Action<Vector4> set, Vector4 original)
        {
            if (Widgets.ColorSetting(label, ref value, original, true))
            {
                set(value);
                plugin.RequestSave();
            }
        }

        var defaults = new CursorRingSettings();

        Widgets.Card("##card_cursor_main", 8, () =>
        {
            Widgets.SectionLabel("Mouse cursor ring");

            Check("Enabled##cursorring", settings.Enabled, v => settings.Enabled = v,
                "A ring that follows the mouse and fills with the global cooldown. It is only drawing: clicks and mouseover work as always. While this page is open the ring goes round by itself so you can see it.");
        });

        Widgets.Card("##card_cursor_ring", 14, () =>
        {
            Widgets.SectionLabel("Global cooldown ring");

            Check("Enabled##cursorring_show", settings.ShowRing, v => settings.ShowRing = v);
            Check("Faint ring while the cooldown is not running##cursorring_track", settings.ShowTrack, v => settings.ShowTrack = v);
            Check("Only in combat##cursorring_combat", settings.OnlyInCombat, v => settings.OnlyInCombat = v);
            Slider("Ring size (px)##cursorring_size", settings.RingSize, 12, 120, v => settings.RingSize = v);
            Slider("Ring thickness (px)##cursorring_thick", settings.RingThickness, 1, 10, v => settings.RingThickness = v);
            Color("Ring color##cursorring_color", settings.RingColor, v => settings.RingColor = v, defaults.RingColor);
        });

        Widgets.Card("##card_cursor_move", 10, () =>
        {
            Widgets.SectionLabel("Slidecast");

            Check("Enabled##cursorring_move", settings.ShowMoveWindow, v => settings.ShowMoveWindow = v,
                "The ring changes color while you can move without losing anything: the global cooldown is still running (the next spell cannot start yet) and you are not casting, or the cast is in its last moments (slidecast window).");
            Color("Color while I can move##cursorring_movecolor", settings.MoveColor, v => settings.MoveColor = v, defaults.MoveColor);

            var seconds = settings.SlidecastSeconds;
            if (ImGui.SliderFloat("Window (seconds)##cursorring_slide", ref seconds, 0.1f, 0.8f, "%.2f"))
            {
                settings.SlidecastSeconds = seconds;
                plugin.RequestSave();
            }
        });

    }
}
