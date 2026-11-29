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
        if (preview)
            progress = (float)(ImGui.GetTime() % 2.5) / 2.5f;
        else if (snapshot.Gcd is { Active: true, Total: > 0f } gcd)
            progress = Math.Clamp(gcd.Elapsed / gcd.Total, 0f, 1f);

        if (settings.ShowTrack)
            drawList.AddCircle(center, radius, ImGui.GetColorU32(Faint(settings.RingColor, 0.25f)), 48, thickness);

        if (progress is null)
            return;

        // The part that has passed, clockwise from the top.
        var color = ImGui.GetColorU32(settings.RingColor);
        var steps = Math.Max(2, (int)MathF.Ceiling(72f * progress.Value));
        var start = -MathF.PI / 2f;
        var span = 2f * MathF.PI * progress.Value;
        var previous = center + new Vector2(MathF.Cos(start), MathF.Sin(start)) * radius;

        for (var i = 1; i <= steps; i++)
        {
            var angle = start + span * i / steps;
            var next = center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
            drawList.AddLine(previous, next, color, thickness);
            previous = next;
        }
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

        void Check(string label, bool value, Action<bool> set)
        {
            if (ImGui.Checkbox(label, ref value))
            {
                set(value);
                plugin.RequestSave();
            }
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

            ImGui.TextWrapped("A ring that follows the mouse and fills with the global cooldown. It is only drawing: clicks and mouseover work as always. While this page is open the ring goes round by itself so you can see it.");
            ImGui.Spacing();

            Check("Enabled##cursorring", settings.Enabled, v => settings.Enabled = v);
        });

        Widgets.Card("##card_cursor_ring", 14, () =>
        {
            Widgets.SectionLabel("Global cooldown ring");

            Check("Show the ring##cursorring_show", settings.ShowRing, v => settings.ShowRing = v);
            Check("Faint ring while the cooldown is not running##cursorring_track", settings.ShowTrack, v => settings.ShowTrack = v);
            Check("Only in combat##cursorring_combat", settings.OnlyInCombat, v => settings.OnlyInCombat = v);
            Slider("Ring size (px)##cursorring_size", settings.RingSize, 12, 120, v => settings.RingSize = v);
            Slider("Ring thickness (px)##cursorring_thick", settings.RingThickness, 1, 10, v => settings.RingThickness = v);
            Color("Ring color##cursorring_color", settings.RingColor, v => settings.RingColor = v, defaults.RingColor);
        });

    }
}
