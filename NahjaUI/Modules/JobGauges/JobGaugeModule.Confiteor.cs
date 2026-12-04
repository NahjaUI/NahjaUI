using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using NahjaUI.Core.Layout;
using NahjaUI.Game;

namespace NahjaUI.Modules.JobGauges;

/// <summary>
/// The auras of the Confiteor combo of the Paladin, one step after the other in the same place: Confiteor Ready (30 seconds, from Requiescat or Imperator),
/// then Blade of Faith, Blade of Truth and Blade of Valor and, at the end, Blade of Honor Ready (granted by Blade of Valor, 30 seconds).
/// Only Confiteor Ready and Blade of Honor Ready are statuses. Blade of Faith, Truth and Valor are NOT: it is the same button that changes into the next
/// step of a combo, so they come from the form of the button of Confiteor (the same thing the tracker of "ability highlighted" reads): Confiteor, then Blade of Faith,
/// Blade of Truth and Blade of Valor. The seconds come from the combo of the game. Two arcs, one at each side of the character,
/// 60 pixels wider than the ones of the Atonement combo, so the two can be on together (the burst has both). They work as a timer, like Sacred Sight:
/// the desaturated arcs are always there and the arcs in color shrink from the top down while the 30 seconds run out.
/// </summary>
internal sealed partial class JobGaugeModule
{
    // The width of each arc over its height (the images are 360 x 768).
    private const float ConfiteorAspect = 360f / 768f;

    // The duration of each status (the time left over this is the part in color).
    private const float ConfiteorSeconds = 30f;

    // The art of each step, in the order of the combo.
    private static readonly string[] ConfiteorArt = { "confiteor", "blade_of_faith", "blade_of_truth", "blade_of_valor", "blade_of_honor" };

    // The ids are read from the English table by name, so they do not depend on the language of the game.
    private static HashSet<uint>? confiteorReadyIds;
    private static HashSet<uint>? bladeOfHonorReadyIds;

    // The actions that start each step of the button: after Confiteor comes Blade of Faith, after Blade of Faith comes Blade of Truth, after Blade of Truth
    // comes Blade of Valor. The steps shown are the ones 1, 2 and 3 of the art.
    private static HashSet<uint>[]? confiteorChainIds;

    private int confiteorStep = -1;
    private long confiteorStepStart;
    private long confiteorFirstSeen;
    private bool confiteorTimeKnown;
    private float confiteorLastRemaining;

    public LayoutElement ConfiteorElement { get; private set; } = null!;

    private void RegisterConfiteorElement()
    {
        // The box holds both arcs: one on its left edge, the other on its right edge. It is 60 pixels wider than the one of the Atonement combo, so its arcs are the outer ones.
        ConfiteorElement = plugin.Layout.Register("gauge.pld.confiteor", "Paladin Confiteor combo auras", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = 0,
            OffsetY = 120,
            Width = 480,
            Height = 180
        });
    }

    // The ids of every action with this English name (the PvP version has the same name: it does no harm, the aura is not drawn in PvP).
    private static HashSet<uint> ActionIdsNamed(string name)
    {
        var ids = new HashSet<uint>();
        foreach (var row in Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>(Dalamud.Game.ClientLanguage.English))
        {
            if (string.Equals(row.Name.ToString(), name, StringComparison.OrdinalIgnoreCase))
                ids.Add(row.RowId);
        }

        return ids;
    }

    // The real status and combo while playing; a sample (Confiteor Ready) while the page is open or the elements are unlocked, so it can be placed.
    private void DrawConfiteorAura(PaladinGaugeSettings settings, UnitSnapshot? player, GameSnapshot snapshot, uint previewJob, bool unlock)
    {
        if (!settings.ShowConfiteorAura)
            return;

        var isPaladin = player is null || player.JobId == PaladinJobId;
        var shown = previewJob == PaladinJobId || (isPaladin && (unlock || player is not null));
        if (!shown)
            return;

        var sample = previewJob == PaladinJobId || unlock || player is null;
        var step = 0;
        var fraction = 1f;
        if (!sample)
        {
            confiteorReadyIds ??= StatusIdsNamed("Confiteor Ready");
            bladeOfHonorReadyIds ??= StatusIdsNamed("Blade of Honor Ready");
            confiteorChainIds ??= new[] { ActionIdsNamed("Confiteor"), ActionIdsNamed("Blade of Faith"), ActionIdsNamed("Blade of Truth"), ActionIdsNamed("Blade of Valor") };

            // The game only reads the form of a button for the actions that are watched: this aura watches Confiteor itself, even if no tracker does.
            plugin.GameData.WatchAlways(confiteorChainIds[0]);

            var confiteorReady = false;
            var confiteorReadyTime = 0f;
            var honorReady = false;
            var honorTime = 0f;
            foreach (var status in player!.Statuses)
            {
                if (bladeOfHonorReadyIds.Contains(status.Id))
                {
                    honorReady = true;
                    honorTime = status.RemainingTime;
                }
                else if (confiteorReadyIds.Contains(status.Id))
                {
                    confiteorReady = true;
                    confiteorReadyTime = status.RemainingTime;
                }
            }

            // The form the button of Confiteor has right now (the same the tracker of "ability highlighted" reads): Confiteor, Blade of Faith, Blade of Truth or Blade of Valor.
            var form = -1;
            var glowing = false;
            foreach (var id in confiteorChainIds[0])
            {
                if (!snapshot.Cooldowns.TryGetValue(id, out var cooldown))
                    continue;

                for (var i = 0; i < confiteorChainIds.Length; i++)
                {
                    if (confiteorChainIds[i].Contains(cooldown.CurrentActionId))
                    {
                        form = i;
                        glowing = cooldown.Highlighted;
                        break;
                    }
                }

                if (form >= 0)
                    break;
            }

            // Blade of Honor Ready is the last step; then the form of the button (Blade of Faith, Truth, Valor); then Confiteor Ready, the first one.
            step = -1;
            var remaining = 0f;
            if (honorReady)
            {
                step = 4;
                remaining = honorTime;
            }
            else if (form >= 1)
            {
                step = form;
                // The seconds the combo has left; without them, 30 seconds from the moment the step began.
                remaining = snapshot.Combo is { Timer: > 0f } combo ? combo.Timer : -1f;
            }
            else if (confiteorReady || form == 0 && glowing)
            {
                step = 0;
                remaining = confiteorReady ? confiteorReadyTime : -1f;
            }

            if (step < 0)
            {
                confiteorStep = -1;
                confiteorFirstSeen = 0;
                confiteorTimeKnown = false;
                confiteorLastRemaining = 0f;
                return;
            }

            // A new step starts its own 30 seconds.
            if (step != confiteorStep)
            {
                confiteorStep = step;
                confiteorFirstSeen = 0;
                confiteorTimeKnown = false;
                confiteorLastRemaining = 0f;
                confiteorStepStart = Stopwatch.GetTimestamp();
            }

            // No time from the game: count the 30 seconds from the start of the step.
            if (remaining <= 0f)
                remaining = MathF.Max(0.05f, ConfiteorSeconds - (float)Stopwatch.GetElapsedTime(confiteorStepStart).TotalSeconds);

            fraction = TimedFraction(remaining, ConfiteorSeconds, ref confiteorFirstSeen, ref confiteorTimeKnown, ref confiteorLastRemaining);
        }

        var art = ConfiteorArt[step];
        Cover(sample, () => DrawConfiteor(settings, art, fraction), ConfiteorElement);
    }

    private void DrawConfiteor(PaladinGaugeSettings settings, string art, float fraction)
    {
        if (!LayoutManager.IsShownNow(ConfiteorElement)
            || !auraTextures.TryGetValue($"{art}_left", out var left)
            || !auraTextures.TryGetValue($"{art}_right", out var right)
            || !auraTextures.TryGetValue($"{art}_left_gray", out var leftGray)
            || !auraTextures.TryGetValue($"{art}_right_gray", out var rightGray))
            return;

        var (pos, size) = LayoutManager.GetRect(ConfiteorElement.Layout);
        if (size.X < 2f || size.Y < 2f)
            return;

        var width = MathF.Min(MathF.Round(size.Y * ConfiteorAspect), MathF.Round(size.X / 2f));
        var tint = ImGui.GetColorU32(new Vector4(1f, 1f, 1f, Math.Clamp(settings.ConfiteorAuraOpacity, 0f, 1f)));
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
