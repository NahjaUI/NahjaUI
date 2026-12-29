using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using NahjaUI.Core.Layout;
using NahjaUI.Core.Ui;
using NahjaUI.Game;

namespace NahjaUI.Modules.JobGauges;

/// <summary>The generic gauges of the melee, physical ranged and caster jobs (see ExtraGauges): the elements, and the drawing of bars, pips and slots.</summary>
internal sealed partial class JobGaugeModule
{
    // The rows of each job, by abbreviation, in the order of its definition.
    private readonly Dictionary<string, LayoutElement[]> extraElements = new();

    private void RegisterExtraElements()
    {
        foreach (var def in ExtraGauges.All)
        {
            var elements = new LayoutElement[def.Parts.Length];

            for (var i = 0; i < def.Parts.Length; i++)
            {
                var part = def.Parts[i];
                elements[i] = plugin.Layout.Register($"gauge.{def.Abbr.ToLowerInvariant()}.{part.Id}", $"{def.Name} {part.Label}", new ElementLayout
                {
                    ScreenAnchor = AnchorPoint.Center,
                    SelfAnchor = AnchorPoint.Center,
                    OffsetX = 0,
                    OffsetY = 230 + i * 7,
                    Width = 240,
                    Height = part.Height
                });
            }

            extraElements[def.Abbr] = elements;
        }
    }

    /// <summary>The rows of the generic gauge of a job, from the top one to the bottom one (for the job setups: the column puts them in place).</summary>
    public LayoutElement[] ElementsOf(string abbreviation)
        => extraElements.TryGetValue(abbreviation, out var elements) ? elements : Array.Empty<LayoutElement>();

    private void HideExtraGauges()
    {
        foreach (var elements in extraElements.Values)
        {
            foreach (var element in elements)
                element.IsHidden = true;
        }
    }

    private void DrawExtraGauges(GameSnapshot snapshot, UnitSnapshot? player, uint previewJob, bool unlock)
    {
        foreach (var def in ExtraGauges.All)
        {
            var settings = plugin.Configuration.JobGauges.Extra.For(def.Abbr);
            var elements = extraElements[def.Abbr];

            // Unlock mode only offers the rows of the job you are playing (all of them while the job is unknown) that are not switched off.
            // The Thaumaturge (7) has the gauge of the Black Mage (25).
            var isJob = player is null || player.JobId == def.JobId || (def.JobId == 25 && player.JobId == 7) || (def.JobId == 23 && player.JobId == 5) || (def.JobId == 24 && player.JobId == 6);
            for (var i = 0; i < elements.Length; i++)
            {
                elements[i].IsHidden = !isJob || !def.Parts[i].Listed || !settings.Part(def.Parts[i].Id).Show;

                // A row that is switched off (or the whole gauge) gives its place back too; the rows that the job has not got right now are handled below.
                elements[i].Collapsed = isJob && !unlock && (!settings.Enabled || !def.Parts[i].Listed || !settings.Part(def.Parts[i].Id).Show);
            }

            if (!settings.Enabled)
                continue;

            var live = snapshot.ExtraGauge is { } extra && extra.JobId == def.JobId ? extra.Parts : null;
            var parts = live ?? (previewJob == def.JobId || (unlock && isJob) ? def.Sample : null);
            if (parts is null)
                continue;

            // A row the job has not got at this moment (the Repertoire in the Ballad, the rows not learned yet) is not drawn and its place in the column is
            // given back; in unlock mode all the rows stay so they can be placed.
            if (live is not null && !unlock)
            {
                for (var i = 0; i < elements.Length; i++)
                {
                    var id = def.Parts[i].Id;
                    if (!live.Any(p => p.Id == id) || (def.Abbr == "VPR" && id == "coil" && settings.Part("coil").CoilMode == VprCoilMode.Number && settings.Part("offering").Show && live.Any(p => p.Id == "offering")))
                    {
                        elements[i].IsHidden = true;

                        // What hangs from this row takes its place (no gap in the column).
                        elements[i].Collapsed = isJob;
                    }
                }
            }

            // The preview (the sample rows) follows the same option, so the Jobs page shows what the gauge will look like; the unlock mode keeps every row to place it.
            if (live is null && !unlock && def.Abbr == "VPR" && settings.Part("coil").CoilMode == VprCoilMode.Number && settings.Part("offering").Show && parts.Any(p => p.Id == "offering"))
            {
                var coilIndex = Array.FindIndex(def.Parts, p => p.Id == "coil");
                if (coilIndex >= 0)
                {
                    elements[coilIndex].IsHidden = true;
                    elements[coilIndex].Collapsed = isJob;
                }
            }

            // The Umbral Hearts and the Polyglot of the Black Mage as a number on the Astral Fire / Umbral Ice bar: their rows are not there (the unlock mode keeps them to place them).
            if (def.Abbr == "BLM" && !unlock)
            {
                for (var i = 0; i < elements.Length; i++)
                {
                    if ((BlackMageNumberOnly(settings, def.Parts[i].Id) || BlackMageSoulOnBar(settings, def.Parts[i].Id)) && parts.Any(p => p.Id == def.Parts[i].Id))
                    {
                        elements[i].IsHidden = true;
                        elements[i].Collapsed = isJob;
                    }
                }
            }

            // The row is not only given back its place: its pips are taken out of what is drawn (the row is in the data of the game, so nothing else leaves it out).
            if (def.Abbr == "VPR" && !unlock && settings.Part("coil").CoilMode == VprCoilMode.Number && settings.Part("offering").Show && parts.Any(p => p.Id == "offering"))
                parts = parts.Where(p => p.Id != "coil").ToArray();

            var shown = elements.Where((_, i) => def.Parts[i].Listed && settings.Part(def.Parts[i].Id).Show).ToArray();
            if (shown.Length == 0)
                continue;

            var drawn = def.Abbr == "BLM" && !unlock ? parts.Where(p => !BlackMageNumberOnly(settings, p.Id) && !BlackMageSoulOnBar(settings, p.Id)).ToArray() : parts;
            var soulOnElement = def.Abbr == "BLM" && !unlock && BlackMageSoulSwap(settings, parts);
            Cover(live is null, () => DrawExtraGauge(def, settings, elements, drawn, parts, soulOnElement), shown);
        }
    }

    // Umbral Hearts or Polyglot shown only as a number: the number goes on the player's MP bar or on the Astral Fire / Umbral Ice bar, so that bar has to be shown (if not, the pips stay).
    private bool BlackMageNumberOnly(ExtraGaugeJobSettings settings, string id)
    {
        if (id != "hearts" && id != "polyglot")
            return false;

        return settings.Part(id).NumberMode switch
        {
            PartNumberMode.Number => settings.Part("element").Show,
            PartNumberMode.NumberOnMana => LayoutManager.IsShownNow(plugin.HudBarSystem.MpElement),
            _ => false
        };
    }

    // The Astral Soul on the Astral Fire bar (option of the Soul row): its row is not there, and the Astral Fire bar has to be shown (if not, the Soul keeps its row).
    private static bool BlackMageSoulOnBar(ExtraGaugeJobSettings settings, string id)
        => id == "soul" && settings.Part("soul").Show && settings.Part("soul").OnElementBar && settings.Part("element").Show;

    // The moment the Astral Fire bar draws the Soul: the option is on and there is at least one stack (they only exist in Astral Fire and end with it).
    private static bool BlackMageSoulSwap(ExtraGaugeJobSettings settings, IReadOnlyList<GaugePartSnapshot> parts)
        => BlackMageSoulOnBar(settings, "soul") && parts.FirstOrDefault(p => p.Id == "soul") is { } soul && soul.Value >= 1f;

    // The number of Astral Fire stacks over the Soul pips: in the middle, the standard text colour.
    private static readonly NahjaUI.Modules.HudBars.FrameTextSettings FireStacksText = new() { Anchor = AnchorPoint.Center, TextSize = 9 };

    // The pips of the Astral Soul on the Astral Fire bar: the look (colour, space between pips, background, border) is the one of the Soul row, the size is the one of the bar.
    private void DrawBlackMageSoulOnBar(ImDrawListPtr drawList, ExtraGaugeDef def, ExtraGaugeJobSettings settings, IReadOnlyList<GaugePartSnapshot> all, Vector2 pos, Vector2 size)
    {
        var soul = all.FirstOrDefault(p => p.Id == "soul");
        var soulDef = def.Parts.FirstOrDefault(p => p.Id == "soul");
        if (soul is null || soulDef is null)
            return;

        var count = Math.Max(1, (int)soul.Max);
        var filled = (int)MathF.Floor(soul.Value);
        var slots = new int[count];
        for (var s = 0; s < count; s++)
            slots[s] = s < filled ? soul.Variant : -1;

        DrawExtraSlots(drawList, settings, soulDef, pos, size, slots, filled, 0f, soul.Variant, soul.Text);
    }

    // The numbers of the Umbral Hearts (left) and the Polyglot (right): on the Astral Fire / Umbral Ice bar, or on their own pips with "Pips and number".
    private void DrawBlackMageNumbers(ImDrawListPtr drawList, ExtraGaugeDef def, ExtraGaugeJobSettings settings, LayoutElement[] elements, IReadOnlyList<GaugePartSnapshot> all)
    {
        foreach (var id in new[] { "hearts", "polyglot" })
        {
            var own = settings.Part(id);
            if (!own.Show || own.NumberMode == PartNumberMode.Pips)
                continue;

            var part = all.FirstOrDefault(p => p.Id == id);
            if (part is null)
                continue;

            var value = (int)MathF.Floor(part.Value);
            if (value == 0 && own.HideNumberZero)
                continue;

            Vector2 pos;
            Vector2 size;
            if (own.NumberMode == PartNumberMode.NumberOnMana)
            {
                // On the MP bar; if that bar is not there the row stays as pips and has no number.
                var mp = plugin.HudBarSystem.MpElement;
                if (!LayoutManager.IsShownNow(mp))
                    continue;

                (pos, size) = LayoutManager.GetRect(mp.Layout);
            }
            else
            {
                var targetId = own.NumberMode == PartNumberMode.Number && settings.Part("element").Show ? "element" : id;
                var target = Array.FindIndex(def.Parts, p => p.Id == targetId);
                if (target < 0 || !LayoutManager.IsShownNow(elements[target]))
                    continue;

                (pos, size) = LayoutManager.GetRect(elements[target].Layout);
            }

            var look = own.NumberText;

            // At its maximum the Polyglot takes the colour of the option (a copy: the look the user set is not touched).
            if (id == "polyglot" && own.NumberColorAtMax && value >= (int)part.Max)
            {
                look = new NahjaUI.Modules.HudBars.FrameTextSettings
                {
                    Enabled = look.Enabled,
                    Anchor = look.Anchor,
                    OffsetX = look.OffsetX,
                    OffsetY = look.OffsetY,
                    TextSize = look.TextSize,
                    CustomColor = true,
                    Color = own.NumberMaxColor
                };
            }

            QueueText(drawList, value.ToString(), look, pos, size);
        }
    }

    private void DrawExtraGauge(ExtraGaugeDef def, ExtraGaugeJobSettings settings, LayoutElement[] elements, IReadOnlyList<GaugePartSnapshot> parts, IReadOnlyList<GaugePartSnapshot>? all = null, bool soulOnElement = false)
    {
        var drawList = ImGui.GetBackgroundDrawList();

        for (var i = 0; i < def.Parts.Length; i++)
        {
            var partDef = def.Parts[i];
            if (!partDef.Listed || !settings.Part(partDef.Id).Show)
                continue;

            var part = parts.FirstOrDefault(p => p.Id == partDef.Id);
            if (part is null)
                continue;

            if (!LayoutManager.IsShownNow(elements[i]))
                continue;

            var (pos, size) = LayoutManager.GetRect(elements[i].Layout);
            if (size.X < 2f || size.Y < 2f)
                continue;

            // The Astral Soul on this bar while there are stacks: it takes the place of the Astral Fire stacks.
            if (soulOnElement && partDef.Id == "element")
            {
                DrawBlackMageSoulOnBar(drawList, def, settings, all ?? parts, pos, size);

                // The Astral Fire stacks are not drawn while the Soul takes the bar: below the maximum (1 or 2) they go as a number in the middle, at the maximum there is nothing to say.
                if (settings.Part("element").FireStacksOnSoul && part.Variant == 0 && part.Value >= 1f && part.Value < part.Max)
                    QueueText(drawList, ((int)MathF.Floor(part.Value)).ToString(), FireStacksText, pos, size);

                continue;
            }

            switch (part.Kind)
            {
                case GaugePartKind.Bar:
                    DrawExtraBar(drawList, settings, partDef, part, pos, size);
                    break;

                case GaugePartKind.Cells:
                    DrawExtraCells(drawList, settings, partDef, pos, size, part);
                    break;

                case GaugePartKind.Pips:
                {
                    var count = Math.Max(1, (int)part.Max);
                    var filled = (int)MathF.Floor(part.Value);
                    var slots = new int[count];
                    for (var s = 0; s < count; s++)
                        slots[s] = s < filled ? part.Variant : -1;

                    var partial = filled < count && part.Partial > 0f ? part.Partial : 0f;
                    DrawExtraSlots(drawList, settings, partDef, pos, size, slots, filled, partial, part.Variant, part.Text);
                    break;
                }

                default:
                {
                    var shown = SlotsShown(part);
                    var dim = part.Dim;

                    // The Vipersight with its sides swapped: its two pips change places (only while it has two; in Reawaken it has more and keeps its order).
                    if (partDef.Id == "sight" && settings.Part(partDef.Id).SwapSides && shown.Length == 2)
                    {
                        (shown[0], shown[1]) = (shown[1], shown[0]);
                        var a = dim & 1;
                        var b = (dim >> 1) & 1;
                        dim = (dim & ~3) | (b) | (a << 1);
                    }
                    // The Serpent's Tail, Twinfang and Twinblood row with its order reversed.
                    else if (partDef.Id == "ogcd" && settings.Part(partDef.Id).SwapSides && shown.Length > 1)
                    {
                        Array.Reverse(shown);
                        var reversed = 0;
                        for (var s = 0; s < shown.Length; s++)
                            reversed |= ((dim >> s) & 1) << (shown.Length - 1 - s);
                        dim = reversed;
                    }
                    // The primals of the Summoner with their order reversed (Garuda first, Ifrit last); each one keeps its colour.
                    else if (partDef.Id == "primals" && settings.Part(partDef.Id).SwapSides && shown.Length > 1)
                    {
                        Array.Reverse(shown);
                        var reversed = 0;
                        for (var s = 0; s < shown.Length; s++)
                            reversed |= ((dim >> s) & 1) << (shown.Length - 1 - s);
                        dim = reversed;
                    }
                    // The Fury stacks of the Monk with their order reversed (Coeurl first, Opo-opo last).
                    else if (partDef.Id == "fury" && settings.Part(partDef.Id).SwapSides && shown.Length > 1)
                    {
                        Array.Reverse(shown);
                        var reversed = 0;
                        for (var s = 0; s < shown.Length; s++)
                            reversed |= ((dim >> s) & 1) << (shown.Length - 1 - s);
                        dim = reversed;
                    }

                    var primalsRow = partDef.Id == "primals";
                    DrawExtraSlots(drawList, settings, partDef, pos, size, shown, -1, 0f, 0, primalsRow ? null : part.Text, dim);

                    // The stacks of the primal that is attuned, over its pip (the row's text settings, placed above the pip by default).
                    if (primalsRow && part.Variant > 0 && !string.IsNullOrEmpty(part.Text))
                    {
                        var stackIndex = part.Variant - 1;
                        if (settings.Part(partDef.Id).SwapSides && shown.Length > 1)
                            stackIndex = shown.Length - 1 - stackIndex;

                        var stackScale = UiScale.Overlay;
                        var stackGap = GapPixels(settings.Part(partDef.Id).GapPx ?? settings.GapPx, stackScale);
                        var stackLeft = pos.X + MathF.Round((size.X - SlotsTotal(shown.Length, size.X, stackGap)) / 2f);
                        var stackSlot = SlotAt(stackIndex, shown.Length, size.X, stackGap);
                        QueueText(drawList, part.Text, settings.Part(partDef.Id).Text, new Vector2(stackLeft + stackSlot.Offset, pos.Y), new Vector2(stackSlot.Width, size.Y));
                    }

                    break;
                }
            }
        }

        if (def.Abbr == "BLM")
            DrawBlackMageNumbers(drawList, def, settings, elements, all ?? parts);
    }

    // Cells side by side, each one a small bar filled from the left (the songs of the Bard): a cell in its own colour, or in the grey of the row (colour number 3) while
    // it is recharging, with a thin line where it should be left (the mark). The song that is playing pulses and shows its seconds. They share the width of the row (one cell: all of it).
    private void DrawExtraCells(ImDrawListPtr drawList, ExtraGaugeJobSettings settings, GaugePartDef def, Vector2 pos, Vector2 size, GaugePartSnapshot part)
    {
        var cells = part.Cells;
        if (cells is null || cells.Length == 0)
            return;

        var scale = UiScale.Overlay;
        var style = settings.Part(def.Id);
        var gap = GapPixels(style.GapPx ?? settings.GapPx, scale);
        var rounding = MathF.Round(GlobalColors.Current.Rounding * scale);
        var thickness = MathF.Max(1f, MathF.Round(scale));

        var total = SlotsTotal(cells.Length, size.X, gap);
        var left = pos.X + MathF.Round((size.X - total) / 2f);
        var background = ImGui.GetColorU32(style.BackgroundColor);
        var border = ImGui.GetColorU32(style.BorderColor);
        var white = ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 1f));

        for (var i = 0; i < cells.Length; i++)
        {
            var cell = cells[i];
            var slot = SlotAt(i, cells.Length, size.X, gap);
            var a = new Vector2(left + slot.Offset, pos.Y);
            var b = new Vector2(a.X + slot.Width, pos.Y + size.Y);

            drawList.AddRectFilled(a, b, background, rounding);

            // Recharging: the grey of the row (colour 3), so the three songs do not add three colours to the screen while they wait. The song that is playing turns red (colour 4)
            // from its mark on: it is time to leave it.
            var leaving = !string.IsNullOrEmpty(cell.Text) && cell.Mark >= 0f && cell.Fill <= cell.Mark;
            var colour = settings.ColorOf(def, leaving ? 4 : cell.Vivid ? cell.Variant : 3);

            var fillWidth = MathF.Round((b.X - a.X) * Math.Clamp(cell.Fill, 0f, 1f));
            if (fillWidth > 0f)
            {
                drawList.PushClipRect(a, new Vector2(a.X + fillWidth, b.Y), true);
                BarGradient.Fill(drawList, a, b, ImGui.GetColorU32(colour), rounding, ImDrawFlags.None, left, left + total);

                // The song that is playing (it has its seconds left): the filled part pulses, softly, until the song ends.
                if (!string.IsNullOrEmpty(cell.Text))
                {
                    var pulse = 0.30f * (0.5f + 0.5f * MathF.Sin((float)ImGui.GetTime() * 5f));
                    drawList.AddRectFilled(a, b, ImGui.GetColorU32(new Vector4(1f, 1f, 1f, pulse)), rounding);
                }

                drawList.PopClipRect();
            }

            if (cell.Mark >= 0f)
            {
                var x = a.X + MathF.Round((b.X - a.X) * cell.Mark);
                drawList.AddLine(new Vector2(x, a.Y), new Vector2(x, b.Y), ImGui.GetColorU32(style.MarkColor), thickness);
            }

            // The white flash of the proc of the Mage's Ballad is over the song that is playing (it does not depend on the mark).
            if (part.Flash > 0f && cell.Variant == 1 && cell.Vivid && cell.Fill < 1f)
                drawList.AddRectFilled(a, b, ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 0.75f * Math.Clamp(part.Flash, 0f, 1f))), rounding);

            BorderStyle.BarRect(drawList, a, b, border, rounding, ImDrawFlags.None, thickness);

            // The seconds left of the song that is playing, in the middle of its cell (the look of the row's text).
            if (!string.IsNullOrEmpty(cell.Text))
                QueueText(drawList, cell.Text, style.Text, a, new Vector2(b.X - a.X, b.Y - a.Y));
        }
    }

    // A rounded bar filled from the left, with the marks where a spender can be used and the text over it. A row can hold two bars side by side (the DoTs
    // of the Bard): the second one is there when Value2 is not negative, and the two share the width with a gap between them.
    private void DrawExtraBar(ImDrawListPtr drawList, ExtraGaugeJobSettings settings, GaugePartDef def, GaugePartSnapshot part, Vector2 pos, Vector2 size)
    {
        // A row with a refresh warning (the DoTs): the user picks the seconds left from which a bar changes colour. The mark is drawn at that
        // moment of the bar (its maximum is the duration of the effect, so it is exact for 20, 30 or 45 seconds).
        var warn = def.WarnSeconds > 0f ? settings.Part(def.Id).WarnSeconds ?? def.WarnSeconds : 0f;
        var marks = part.Marks;
        if (warn > 0f)
            marks ??= new[] { Math.Clamp(warn / MathF.Max(1f, part.Max), 0f, 1f) };

        int Warned(float value, int variant) => warn > 0f && value > 0f && value <= warn ? def.WarnVariant : variant;

        if (part.Value2 < 0f)
        {
            DrawOneBar(drawList, settings, def, pos, size, part.Value, part.Max, Warned(part.Value, part.Variant), part.Alert, part.Text, marks, part.Flash);

            // A second text over the same bar (its own place and look).
            if (!string.IsNullOrEmpty(part.Text2))
                QueueText(drawList, part.Text2, settings.Part(def.Id).Text2, pos, size);

            if (!string.IsNullOrEmpty(part.Text3) && (part.Id != "offering" || (settings.Part("coil").CoilMode != VprCoilMode.Pips && settings.Part("coil").Show && !(part.Text3 == "0" && settings.Part(def.Id).HideCoilZero))))
            {
                var own = settings.Part(def.Id);
                var look = own.Text3;

                // At the maximum the number takes the colour of the option (a copy: the look the user set is not touched).
                if (part.Text3AtMax && own.ColorAtMax)
                {
                    look = new NahjaUI.Modules.HudBars.FrameTextSettings
                    {
                        Enabled = look.Enabled,
                        Anchor = look.Anchor,
                        OffsetX = look.OffsetX,
                        OffsetY = look.OffsetY,
                        TextSize = look.TextSize,
                        CustomColor = true,
                        Color = own.MaxColor
                    };
                }

                QueueText(drawList, part.Text3, look, pos, size);
            }

            return;
        }

        var gap = GapPixels(settings.Part(def.Id).GapPx ?? settings.GapPx, UiScale.Overlay);
        var half = MathF.Round((size.X - gap) / 2f);
        var other = new Vector2(pos.X + half + gap, pos.Y);

        DrawOneBar(drawList, settings, def, pos, new Vector2(half, size.Y), part.Value, part.Max, Warned(part.Value, part.Variant), part.Alert, part.Text, marks, part.Flash);
        DrawOneBar(drawList, settings, def, other, new Vector2(MathF.Max(1f, pos.X + size.X - other.X), size.Y), part.Value2, part.Max, Warned(part.Value2, part.Variant2), part.Alert2, part.Text2, marks, part.Flash);
    }

    private void DrawOneBar(ImDrawListPtr drawList, ExtraGaugeJobSettings settings, GaugePartDef def, Vector2 pos, Vector2 size, float value, float max, int variant, bool alert, string? text, float[]? marks, float flash = 0f)
    {
        var scale = UiScale.Overlay;
        var rounding = MathF.Round(GlobalColors.Current.Rounding * scale);
        var thickness = MathF.Max(1f, MathF.Round(scale));
        var end = pos + size;
        var style = settings.Part(def.Id);

        drawList.AddRectFilled(pos, end, ImGui.GetColorU32(style.BackgroundColor), rounding);

        // The buff that the bar follows is missing: the whole bar pulses in red.
        if (alert)
        {
            var pulse = 0.35f + 0.65f * (0.5f + 0.5f * MathF.Sin((float)ImGui.GetTime() * 5f));
            drawList.AddRectFilled(pos, end, ImGui.GetColorU32(new Vector4(0.85f, 0.12f, 0.12f, pulse)), rounding);
        }

        var fraction = max <= 0f ? 0f : Math.Clamp(value / max, 0f, 1f);
        var fillWidth = MathF.Round(size.X * fraction);
        if (fillWidth > 0f)
        {
            // Clipped to the bar so the fill keeps its rounded outline.
            drawList.PushClipRect(pos, new Vector2(pos.X + fillWidth, end.Y), true);
            BarGradient.Fill(drawList, pos, end, ImGui.GetColorU32(settings.ColorOf(def, variant)), rounding, ImDrawFlags.None, pos.X, pos.X + fillWidth);
            drawList.PopClipRect();
        }

        // The marks of the moment (the snapshot) win over the fixed ones of the row (its definition).
        var shownMarks = marks ?? (style.ShowMarks ? def.Marks : null);
        if (shownMarks is not null)
        {
            foreach (var mark in shownMarks)
            {
                var x = pos.X + MathF.Round(size.X * mark);
                drawList.AddLine(new Vector2(x, pos.Y), new Vector2(x, end.Y), ImGui.GetColorU32(style.MarkColor), thickness);
            }
        }

        // A white flash that fades out (the proc of the Mage's Ballad).
        if (flash > 0f)
            drawList.AddRectFilled(pos, end, ImGui.GetColorU32(new Vector4(1f, 1f, 1f, 0.75f * Math.Clamp(flash, 0f, 1f))), rounding);

        BorderStyle.BarRect(drawList, pos, end, ImGui.GetColorU32(style.BorderColor), rounding, ImDrawFlags.None, thickness);

        if (!string.IsNullOrEmpty(text))
            QueueText(drawList, text, style.Text, pos, size);
    }

    // The slots of a row of steps: a slot is lit when its bit is in Highlights, at 33 % when it is in Dim, and off (only the background) otherwise.
    private static int[] SlotsShown(GaugePartSnapshot part)
    {
        var colours = part.SlotColors ?? Array.Empty<int>();
        var shown = new int[colours.Length];

        for (var i = 0; i < colours.Length; i++)
        {
            var bit = i < 31 ? 1 << i : 0;
            shown[i] = (part.Highlights & bit) != 0 || (part.Dim & bit) != 0 ? colours[i] : -1;
        }

        return shown;
    }

    // Slots side by side. Each slot colour is an index into the row's colours (-1 is an empty slot). In a row of pips the next slot after
    // the full ones (index <filled>) is filled by <partial> from the left, like a small bar.
    // dim: one bit per slot; the slots with their bit on are drawn at 33 % of their colour (the next one to light up).
    private void DrawExtraSlots(ImDrawListPtr drawList, ExtraGaugeJobSettings settings, GaugePartDef def, Vector2 pos, Vector2 size, int[] slots, int filled, float partial, int partialVariant, string? text, int dim = 0)
    {
        if (slots.Length == 0)
            return;

        var scale = UiScale.Overlay;
        var gap = GapPixels(settings.Part(def.Id).GapPx ?? settings.GapPx, scale);
        var rounding = MathF.Round(GlobalColors.Current.Rounding * scale);
        var thickness = MathF.Max(1f, MathF.Round(scale));

        var width = MathF.Floor((size.X - gap * (slots.Length - 1)) / slots.Length);
        if (width < 1f || size.Y < 1f)
            return;

        var total = SlotsTotal(slots.Length, size.X, gap);
        var left = pos.X + MathF.Round((size.X - total) / 2f);
        var style = settings.Part(def.Id);
        var background = ImGui.GetColorU32(style.BackgroundColor);
        var border = ImGui.GetColorU32(style.BorderColor);

        for (var i = 0; i < slots.Length; i++)
        {
            var a = new Vector2(left + SlotAt(i, slots.Length, size.X, gap).Offset, pos.Y);
            var b = new Vector2(a.X + SlotAt(i, slots.Length, size.X, gap).Width, pos.Y + size.Y);

            drawList.AddRectFilled(a, b, background, rounding);

            if (slots[i] >= 0)
            {
                var colour = settings.ColorOf(def, slots[i]);
                if (i < 31 && (dim & (1 << i)) != 0)
                    colour = Theme.WithAlpha(colour, 0.33f);

                BarGradient.Fill(drawList, a, b, ImGui.GetColorU32(colour), rounding, ImDrawFlags.None, left, left + total);
            }
            else if (i == filled && partial > 0f)
            {
                var right = a.X + MathF.Round(SlotAt(i, slots.Length, size.X, gap).Width * partial);
                if (right > a.X)
                    drawList.AddRectFilled(a, new Vector2(right, b.Y), ImGui.GetColorU32(Theme.WithAlpha(settings.ColorOf(def, partialVariant), 0.65f)), rounding);
            }

            BorderStyle.BarRect(drawList, a, b, border, rounding, ImDrawFlags.None, thickness);
        }

        if (!string.IsNullOrEmpty(text))
            QueueText(drawList, text, style.Text, pos, size);
    }
}
