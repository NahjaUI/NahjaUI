using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using NahjaUI.Core.Layout;
using NahjaUI.Game;

namespace NahjaUI.Modules.JobGauges;

/// <summary>
/// The auras of the Confiteor combo of the Paladin, in the same place: ONE image for the whole chain (Confiteor Ready, 30 seconds, from Requiescat or Imperator, then
/// Blade of Faith, Blade of Truth and Blade of Valor, which are the same button) and another one for Blade of Honor Ready (granted by Blade of Valor, 30 seconds),
/// which comes after the chain, so the two are never on together.
/// Only Confiteor Ready and Blade of Honor Ready are statuses. Blade of Faith, Truth and Valor are NOT: it is the same button that changes into the next
/// step of a combo, so they come from the form of the button of Confiteor (the same thing the tracker of "ability highlighted" reads): Confiteor, then Blade of Faith,
/// Blade of Truth and Blade of Valor. The seconds come from the combo of the game. Two arcs, one at each side of the character (the right one is the mirror of the
/// left one), one lane in from the ones of the Atonement aura, so the two can be on together (the burst has both). They work as a timer, like Sacred Sight:
/// the desaturated arcs are always there and the arcs in color shrink from the top down while the 30 seconds run out.
/// </summary>
internal sealed partial class JobGaugeModule
{
    // The width of each arc over its height (the images are 360 x 720).
    private const float ConfiteorAspect = 360f / 720f;

    // The duration of each status (the time left over this is the part in color).
    private const float ConfiteorSeconds = 30f;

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

    // The length of the step that is on: the time its status (or the combo) had when it appeared; each step has its own duration (30 seconds until it is known).
    private float confiteorTotal;

    public LayoutElement ConfiteorElement { get; private set; } = null!;

    private void RegisterConfiteorElement()
    {
        // The box is the arc of the LEFT side (its height is the size, the width follows the proportion of the image); the arc of the right side is its mirror about the
        // middle of the screen. The default is the first lateral lane (the one next to the character); the Atonement aura takes the second one.
        ConfiteorElement = plugin.Layout.Register("gauge.pld.confiteor.left", "Paladin Confiteor and Blade of Honor auras (left arc; the right one is its mirror)", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.Center,
            SelfAnchor = AnchorPoint.Center,
            OffsetX = -150,
            OffsetY = 120,
            Width = 90,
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
                confiteorTotal = 0f;
                return;
            }

            // A new step starts its own 30 seconds.
            if (step != confiteorStep)
            {
                confiteorStep = step;
                confiteorFirstSeen = 0;
                confiteorTimeKnown = false;
                confiteorLastRemaining = 0f;
                confiteorTotal = 0f;
                confiteorStepStart = Stopwatch.GetTimestamp();
            }

            // The timer follows the status of the step on, whatever its duration: the part in color starts full with the time it had when it appeared.
            if (remaining > confiteorTotal)
                confiteorTotal = MathF.Min(MathF.Ceiling(remaining), 120f);

            // No time from the game: count the 30 seconds from the start of the step.
            var total = confiteorTotal > 0f ? confiteorTotal : ConfiteorSeconds;
            if (remaining <= 0f)
                remaining = MathF.Max(0.05f, total - (float)Stopwatch.GetElapsedTime(confiteorStepStart).TotalSeconds);

            fraction = TimedFraction(remaining, total, ref confiteorFirstSeen, ref confiteorTimeKnown, ref confiteorLastRemaining);
        }

        // Blade of Honor Ready has its own image; every other step is the same aura, with a crystal for each step of the chain still to press
        // (4 with Confiteor Ready, 3 with Blade of Faith, 2 with Blade of Truth, 1 with Blade of Valor), like the stacks of Sacred Sight.
        var art = step == 4 ? "blade_of_honor" : $"confiteor_{Math.Clamp(4 - step, 1, 4)}_marks";

        // The cover of the game's windows holds both arcs.
        var (leftPos, leftSize) = LayoutManager.GetRect(ConfiteorElement.Layout);
        var rightMin = MathF.Round(2f * MirrorAxisX(ConfiteorElement) - (leftPos.X + leftSize.X));
        CoverBox(sample, () => DrawConfiteor(settings, art, fraction), new Vector2(MathF.Min(leftPos.X, rightMin), leftPos.Y), new Vector2(MathF.Max(leftPos.X + leftSize.X, rightMin + leftSize.X), leftPos.Y + leftSize.Y));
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

        var tint = ImGui.GetColorU32(new Vector4(1f, 1f, 1f, Math.Clamp(settings.ConfiteorAuraOpacity, 0f, 1f)));
        var end = pos + size;
        var drawList = ImGui.GetBackgroundDrawList();

        // The arc of the right side is the mirror of the one that was placed, about the middle of the screen.
        var leftMax = end;
        var rightMin = new Vector2(MathF.Round(2f * MirrorAxisX(ConfiteorElement) - end.X), pos.Y);
        var rightMax = rightMin + size;

        drawList.AddImage(leftGray.Handle, pos, leftMax, new Vector2(1f, 0f), new Vector2(0f, 1f), DepletedTint(tint));
        drawList.AddImage(rightGray.Handle, rightMin, rightMax, new Vector2(0f, 0f), new Vector2(1f, 1f), DepletedTint(tint));

        // The part in color is what is left of the time: its top edge goes down as the seconds run out.
        var top = end.Y - size.Y * Math.Clamp(fraction, 0f, 1f);

        drawList.PushClipRect(new Vector2(pos.X, top), leftMax, true);
        drawList.AddImage(left.Handle, pos, leftMax, new Vector2(1f, 0f), new Vector2(0f, 1f), tint);
        drawList.PopClipRect();

        drawList.PushClipRect(new Vector2(rightMin.X, top), rightMax, true);
        drawList.AddImage(right.Handle, rightMin, rightMax, new Vector2(0f, 0f), new Vector2(1f, 1f), tint);
        drawList.PopClipRect();
    }
}
