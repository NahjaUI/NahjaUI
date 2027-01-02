using System;
using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Utility;
using NahjaUI.Core.Ui;
using NahjaUI.Modules.HudBars;

namespace NahjaUI.Modules.DamageMeter;

/// <summary>The "Damage meter" page: Enabled and the state of IINACT on top, then the tabs Header, Bars and Fights.</summary>
internal sealed class DamageMeterEditor
{
    // The official guide of IINACT (it keeps it up to date) and the Discord of NahjaUI, for whoever does not know what IINACT is.
    private const string IinactGuideUrl = "https://www.iinact.com/installation/";
    private const string DiscordUrl = "https://nahjaui.github.io/discord";

    private readonly Plugin plugin;

    // The places that a text hanging from another one can take (no free place: it has no position of its own).
    private static readonly AttachedPlacement[] BeforeAfter = { AttachedPlacement.Before, AttachedPlacement.After };

    public DamageMeterEditor(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Draw()
    {
        plugin.DamageMeterSystem.PreviewRequested = true;
        var settings = plugin.Configuration.DamageMeter;
        settings.MigrateLegacy();

        Check("Enabled", settings.Enabled, v => settings.Enabled = v);
        Widgets.EnabledHintOnly("Shows the damage of the fight, read from IINACT. Nothing is drawn if IINACT is not installed.");
        DrawStatus(settings);

        if (!ImGui.BeginTabBar("##dm_tabs"))
            return;

        if (ImGui.BeginTabItem("Header"))
        {
            using (Widgets.TabBody("##dm_body_header"))
                DrawHeader(settings);

            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Bars"))
        {
            using (Widgets.TabBody("##dm_body_bars"))
                DrawBars(settings);

            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Fights"))
        {
            using (Widgets.TabBody("##dm_body_fights"))
                DrawFights(settings);

            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    private void DrawHeader(DamageMeterSettings settings)
    {
        Widgets.Card("##card_dm_header", 5, () =>
        {
            Check("Show the header", settings.ShowHeader, v => settings.ShowHeader = v);
            Widgets.Tip("A first bar over the players. Without it only the damage bars are drawn.");
            Size("Header height (px)", settings.HeaderHeightPx, 8, 100, v => settings.HeaderHeightPx = v);
        });

        TextCard("##card_dm_boss", "Fight name (the boss)", settings.HeaderBoss);
        TextCard("##card_dm_time", "Duration of the fight", settings.HeaderTime, () =>
        {
            var placement = settings.HeaderTimePlacement;
            if (HudBarEditor.EnumCombo("Where##dm_time", ref placement, p => p switch
                {
                    AttachedPlacement.Before => "Before the fight name",
                    AttachedPlacement.After => "After the fight name",
                    _ => "Free (its own position)"
                }))
            {
                settings.HeaderTimePlacement = placement;
                plugin.RequestSave();
            }
        }, 14, settings.HeaderTimePlacement == AttachedPlacement.Free);
        TextCard("##card_dm_hdps", "DPS of the group", settings.HeaderDps, () => DrawNumberFormat("hdps", settings.HeaderDpsFormat, 32549), 14);
        TextCard("##card_dm_hdamage", "Damage of the group", settings.HeaderDamage, () =>
        {
            var placement = settings.HeaderDamagePlacement;
            if (HudBarEditor.EnumCombo("Where##dm_hdamage", ref placement, p => p == AttachedPlacement.After ? "After the DPS of the group" : "Before the DPS of the group", BeforeAfter))
            {
                settings.HeaderDamagePlacement = placement == AttachedPlacement.After ? AttachedPlacement.After : AttachedPlacement.Before;
                plugin.RequestSave();
            }

            DrawNumberFormat("hdamage", settings.HeaderDamageFormat, 5033000);
        }, 14, false);
    }

    private void DrawBars(DamageMeterSettings settings)
    {
        Widgets.Card("##card_dm_bars", 12, () =>
        {
            Widgets.SectionLabel("Bars");

            var layout = plugin.DamageMeterSystem.Element.Layout;
            var width = layout.Width;
            if (CommitInput.Int("Width (px)", ref width, 1, 10))
            {
                layout.Width = Math.Clamp(width, 60, 4000);
                plugin.RequestSave();
            }

            Size("Bar height (px)", settings.HeightPx, 8, 100, v => settings.HeightPx = v);
            Slider("Space between bars (px)", settings.SpacingPx, 0, 30, v => settings.SpacingPx = v);
            Slider("Players shown", settings.MaxRows, 1, 24, v => settings.MaxRows = v);
            Check("Start from the bottom", settings.StartFromBottom, v => settings.StartFromBottom = v);
            Widgets.Tip("The box of the meter is always as tall as the most players it can show. The bars sit at the bottom of it (the empty places are on top), so the bottom bar stays in place whether there are 4 players or 8. The same option is in Unlock Mode.");
            Check("Highlight my own bar", settings.HighlightYourself, v => settings.HighlightYourself = v);
            Widgets.Tip("Your bar gets the border of the target ring.");
            Check("Always show me", settings.ShowMeAlways, v => settings.ShowMeAlways = v);
            Widgets.Tip("When you are not among the bars that are shown (you did little damage, or you scrolled up), your bar is pinned so your damage is always there: on top if you rank above the shown ones, on the last place if below. With more players than bars, the mouse wheel over the meter scrolls through all of them.");

            if (HudBarEditor.BackgroundAndBorder("bgbd_dm", "Background color", "Border color",
                settings.CustomBackground, settings.BackgroundColor, onBg => settings.CustomBackground = onBg, colBg => settings.BackgroundColor = colBg,
                settings.CustomBorder, settings.BorderColor, onBd => settings.CustomBorder = onBd, colBd => settings.BorderColor = colBd))
                plugin.RequestSave();

            ImGui.TextDisabled("The color of each bar is the role color of the frames.");
        });

        // The same section as the frames: shown or not, which set, next to the name or free, and how big.
        Widgets.Card("##card_dm_icon", 10, () => plugin.HudBarEditorPage.DrawIconSection(settings.JobIcon));

        TextCard("##card_dm_name", "Player name", settings.Name, () =>
        {
            Check("Show position", settings.ShowRank, v => settings.ShowRank = v);
            Widgets.Tip("Numbers the bars by their place in the damage (1. Name, 2. Name...). The bar that Always show me pins keeps its real place.");
        }, 13);
        TextCard("##card_dm_dps", "DPS", settings.Dps, () => DrawNumberFormat("dps", settings.DpsFormat, 32549), 15);
        TextCard("##card_dm_share", "Share of the damage", settings.Share, () =>
        {
            var placement = settings.SharePlacement;
            if (HudBarEditor.EnumCombo("Where##dm_share", ref placement, p => p == AttachedPlacement.Before ? "Before the DPS" : "After the DPS", BeforeAfter))
            {
                settings.SharePlacement = placement == AttachedPlacement.Before ? AttachedPlacement.Before : AttachedPlacement.After;
                plugin.RequestSave();
            }

            var decimals = settings.ShareDecimals;
            if (DecimalsCombo("Decimals##dm_share", ref decimals, new[] { "0 (27%)", "1 (27.3%)", "2 (27.34%)" }))
            {
                settings.ShareDecimals = decimals;
                plugin.RequestSave();
            }
        }, 12, false);
    }

    private void DrawFights(DamageMeterSettings settings)
    {
        Widgets.Card("##card_dm_fights", 12, () =>
        {
            Slider("Fights to keep", settings.SavedFights, 1, 20, v => settings.SavedFights = v);
            Widgets.Tip("How many finished fights are kept (the current one is not counted). They are kept while the game is open; nothing is saved to disk.");
            Slider("Hide after the fight (s, 0 = never)", settings.HideAfterSeconds, 0, 300, v => settings.HideAfterSeconds = v);
            Widgets.Tip("The result of a fight stays on the screen until the next one. With a time here it hides itself that many seconds after the fight ends.");

            ImGui.Spacing();
            Widgets.SectionLabel("Saved fights");
            DrawFightList();
            ImGui.TextDisabled("Right click on the meter in the game to pick a fight too.");
        });
    }

    private void DrawFightList()
    {
        var client = plugin.DamageMeterSystem.Client;
        if (client is null)
        {
            ImGui.TextDisabled("Turn the meter on to see the fights.");
            return;
        }

        var module = plugin.DamageMeterSystem;
        var latest = client.Latest;
        var history = client.History();

        if (latest is null)
        {
            ImGui.TextDisabled("No fight yet.");
            return;
        }

        if (ImGui.RadioButton($"Current: {Describe(latest)}##dm_fight_now", module.ViewIndex < 0))
            module.ViewIndex = -1;

        for (var i = 0; i < history.Count; i++)
        {
            if (ImGui.RadioButton($"{Describe(history[i])}##dm_fight_{i}", module.ViewIndex == i))
                module.ViewIndex = i;
        }
    }

    private void DrawStatus(DamageMeterSettings settings)
    {
        if (!settings.Enabled)
            return;

        var client = plugin.DamageMeterSystem.Client;
        if (client is null || client.State == MeterConnection.NotConnected)
        {
            ImGui.TextDisabled("Connecting to IINACT...");
            return;
        }

        if (client.State == MeterConnection.IinactNotFound)
        {
            Widgets.Callout("##dm_status",
                "IINACT was not found. IINACT is a free Dalamud plugin that reads the combat log and calculates the damage. The meter needs it to show anything: install it and make sure it is running. It is looked for again every few seconds.",
                Theme.Warning, 5, () =>
                {
                    if (ImGui.Button("How to install IINACT##dm_iinact"))
                        Util.OpenLink(IinactGuideUrl);

                    ImGui.SameLine();
                    if (ImGui.Button("Ask on our Discord##dm_discord"))
                        Util.OpenLink(DiscordUrl);
                });
            return;
        }

        ImGui.TextColored(Theme.Info, client.Latest is null ? "Connected to IINACT. Waiting for the first fight." : "Connected to IINACT.");
    }

    internal static string Describe(MeterFight fight)
    {
        var title = string.IsNullOrWhiteSpace(fight.Title) ? "Encounter" : fight.Title;
        return $"{title}  {fight.Duration}  {fight.Dps.ToString("N0", CultureInfo.InvariantCulture)} DPS";
    }

    // How a number is written: in full or abbreviated, and its decimals. The examples in the list are written with a sample value.
    private void DrawNumberFormat(string id, MeterNumberFormat format, double sample)
    {
        Check("Abbreviate the number", format.Abbreviate, v => format.Abbreviate = v);
        Widgets.Tip("32,549 becomes 32.5K, and 1,356,000 becomes 1.36M.");

        var decimals = format.Decimals;
        var options = new string[3];
        for (var i = 0; i < 3; i++)
            options[i] = $"{i} ({new MeterNumberFormat { Abbreviate = format.Abbreviate, Decimals = i }.Write(sample)})";

        if (DecimalsCombo($"Decimals##dm_{id}", ref decimals, options))
        {
            format.Decimals = decimals;
            plugin.RequestSave();
        }
    }

    private static bool DecimalsCombo(string label, ref int value, string[] options)
    {
        var changed = false;
        if (ImGui.BeginCombo(label, options[Math.Clamp(value, 0, options.Length - 1)], ImGuiComboFlags.None))
        {
            for (var i = 0; i < options.Length; i++)
            {
                if (ImGui.Selectable(options[i], i == value))
                {
                    value = i;
                    changed = true;
                }
            }

            ImGui.EndCombo();
        }

        return changed;
    }

    private void TextCard(string id, string label, FrameTextSettings text, Action? numberOptions = null, int lines = 11, bool withPlace = true)
    {
        Widgets.Card(id, lines, () =>
        {
            Widgets.SectionLabel(label);
            Check("Show it", text.Enabled, v => text.Enabled = v);
            numberOptions?.Invoke();

            // Hanging from another text, the anchor and the offsets of this one do not count: they are the ones of the text it hangs from.
            if (HudBarEditor.TextControls(text, null, withPlace))
                plugin.RequestSave();
        });
    }

    private void Check(string label, bool current, Action<bool> apply)
    {
        var value = current;
        if (ImGui.Checkbox(label, ref value))
        {
            apply(value);
            plugin.RequestSave();
        }
    }

    private void Size(string label, int current, int min, int max, Action<int> apply)
    {
        var value = current;
        if (CommitInput.Int(label, ref value, 1, 10))
        {
            apply(Math.Clamp(value, min, max));
            plugin.RequestSave();
        }
    }

    private void Slider(string label, int current, int min, int max, Action<int> apply)
    {
        var value = current;
        if (ImGui.SliderInt(label, ref value, min, max))
        {
            apply(value);
            plugin.RequestSave();
        }
    }
}
