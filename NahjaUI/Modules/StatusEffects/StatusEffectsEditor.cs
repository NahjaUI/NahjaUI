using System;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using NahjaUI.Core.Layout;
using NahjaUI.Core.Ui;
using NahjaUI.Modules.HudBars;

namespace NahjaUI.Modules.StatusEffects;

/// <summary>
/// The "Status effects" page: your enhancements and enfeeblements drawn by NahjaUI in two groups, whatever the game's own layout option
/// says. Each group has its own box, its row layout and the look of its icons.
/// </summary>
internal sealed class StatusEffectsEditor
{
    private readonly Plugin plugin;

    public StatusEffectsEditor(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Draw()
    {
        var settings = plugin.Configuration.StatusEffects;

        // While this page is open, the groups are drawn (with samples if there is nothing to show).
        plugin.StatusEffectsSystem.PreviewRequested = true;

        if (!ImGui.BeginTabBar("##status_tabs"))
            return;

        DrawTab("Enhancements", StatusGroupKind.Enhancements, settings);
        DrawTab("Enfeeblements", StatusGroupKind.Enfeeblements, settings);

        ImGui.EndTabBar();
    }

    private void DrawTab(string title, StatusGroupKind kind, StatusEffectsSettings settings)
    {
        if (!ImGui.BeginTabItem(title))
            return;

        using (Widgets.TabBody($"##status_body_{kind}"))
        {
            var group = settings.For(kind);
            DrawMain(settings, kind);
            Separator();
            DrawGroupCard(group, kind);
            Separator();
            DrawIconsCard(group.Look, kind);
            Separator();
            DrawTimeCard(group.Look, kind);
            Separator();
            DrawStacksCard(group.Look, kind);
        }

        ImGui.EndTabItem();
    }

    // The page is one continuous scroll, no cards: each section is only a line apart from the next, and has its own id scope so the same
    // labels can repeat between sections.
    private static void Section(string id, Action body)
    {
        ImGui.PushID(id);
        body();
        ImGui.PopID();
    }

    private static void Separator()
    {
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
    }

    // ---------------------------------------------------------------- main switch

    // The same switch is in both tabs (it turns the whole page on or off, not only this group).
    private void DrawMain(StatusEffectsSettings settings, StatusGroupKind kind)
    {
        Section($"##card_status_main_{kind}", () =>
        {
            var enabled = settings.Enabled;
            if (ImGui.Checkbox("Enabled", ref enabled))
            {
                settings.Enabled = enabled;
                plugin.RequestSave();
            }
            Widgets.EnabledHint();
        });
    }

    // ---------------------------------------------------------------- the group

    private void DrawGroupCard(StatusGroupSettings group, StatusGroupKind kind)
    {
        Section($"##card_status_{kind}_group", () =>
        {
            Widgets.SectionLabel("Rows");

            var enabled = group.Enabled;
            if (ImGui.Checkbox("Show this group", ref enabled))
            {
                group.Enabled = enabled;
                plugin.RequestSave();
            }

            var perLine = group.Look.IconsPerLine;
            if (ImGui.SliderInt("Icons per line", ref perLine, 1, 30))
            {
                group.Look.IconsPerLine = perLine;
                plugin.RequestSave();
            }

            var most = group.Look.MaxIcons;
            if (ImGui.SliderInt("Most icons shown", ref most, 1, 30))
            {
                group.Look.MaxIcons = most;
                plugin.RequestSave();
            }

            var order = group.Look.Order;
            if (HudBarEditor.EnumCombo("Order", ref order, HudBarEditor.OrderLabel))
            {
                group.Look.Order = order;
                plugin.RequestSave();
            }

            var growth = group.Look.Growth;
            if (HudBarEditor.EnumCombo("Grow towards", ref growth, HudBarEditor.GrowthLabel))
            {
                group.Look.Growth = growth;
                plugin.RequestSave();
            }

            if (HudBarEditor.NextLineCombo(group.Look))
                plugin.RequestSave();

        });
    }

    // ---------------------------------------------------------------- the icons

    private void DrawIconsCard(NahjaUI.Modules.PartyListBar.StatusRowSettings look, StatusGroupKind kind)
    {
        Section($"##card_status_{kind}_icons", () =>
        {
            Widgets.SectionLabel("Icons");

            var width = look.IconWidth;
            if (NahjaUI.Core.Ui.CommitInput.Int("Icon width (px)", ref width, 1, 10))
            {
                look.IconWidth = Math.Clamp(width, 8, 128);
                plugin.RequestSave();
            }

            var height = look.IconHeight;
            if (NahjaUI.Core.Ui.CommitInput.Int("Icon height (px)", ref height, 1, 10))
            {
                look.IconHeight = Math.Clamp(height, 8, 128);
                plugin.RequestSave();
            }

            var spacing = look.SpacingPx;
            if (ImGui.SliderInt("Space between icons (px)", ref spacing, 0, 30))
            {
                look.SpacingPx = spacing;
                plugin.RequestSave();
            }
        });
    }

    // ---------------------------------------------------------------- the time

    private void DrawTimeCard(NahjaUI.Modules.PartyListBar.StatusRowSettings look, StatusGroupKind kind)
    {
        Section($"##card_status_{kind}_time", () =>
        {
            Widgets.SectionLabel("Time left");

            var show = look.ShowTimer;
            if (ImGui.Checkbox("Show the time left", ref show))
            {
                look.ShowTimer = show;
                plugin.RequestSave();
            }

            if (HudBarEditor.StatusTextControls(look, true))
                plugin.RequestSave();
        });
    }

    // ---------------------------------------------------------------- the stacks

    private void DrawStacksCard(NahjaUI.Modules.PartyListBar.StatusRowSettings look, StatusGroupKind kind)
    {
        Section($"##card_status_{kind}_stacks", () =>
        {
            Widgets.SectionLabel("Stack count");

            var show = look.ShowStacks;
            if (ImGui.Checkbox("Show the stack count", ref show))
            {
                look.ShowStacks = show;
                plugin.RequestSave();
            }

            if (HudBarEditor.StatusTextControls(look, false))
                plugin.RequestSave();
        });
    }
}
