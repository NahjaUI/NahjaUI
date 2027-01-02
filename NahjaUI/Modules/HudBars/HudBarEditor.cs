using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using NahjaUI.Core.Layout;
using NahjaUI.Core.Ui;
using NahjaUI.Game;
using NahjaUI.Modules.PartyListBar;
using NahjaUI.Modules.AllianceList;

namespace NahjaUI.Modules.HudBars;

/// <summary>The "Frames" page of the main window: pick a frame at the top, then edit it in the cards below.</summary>
internal sealed class HudBarEditor
{
    // The jobs of the game by role, in the order of the game (for the on/off lists of the HP bar and the MP bar).
    private static readonly (string Role, uint[] Jobs)[] JobsByRole =
    {
        ("Tanks", new uint[] { 19, 21, 32, 37 }),
        ("Healers", new uint[] { 24, 28, 33, 40 }),
        ("Melee", new uint[] { 20, 22, 30, 34, 39, 41 }),
        ("Ranged", new uint[] { 23, 31, 38 }),
        ("Casters", new uint[] { 25, 27, 35, 42, 36 }),
        ("Crafters", new uint[] { 8, 9, 10, 11, 12, 13, 14, 15 }),
        ("Gatherers", new uint[] { 16, 17, 18 })
    };

    // The roles with Beastmaster (a melee, after Viper) added: its id is read from the game's job list by its abbreviation.
    private static uint beastmasterId;
    private static bool beastmasterLooked;

    private static List<(string Role, uint[] Jobs)> RolesWithBeastmaster()
    {
        if (!beastmasterLooked)
        {
            beastmasterId = GameNames.JobIdByAbbreviation("BST");
            beastmasterLooked = true;
        }

        var roles = new List<(string Role, uint[] Jobs)>(JobsByRole);
        if (beastmasterId != 0)
        {
            for (var i = 0; i < roles.Count; i++)
            {
                if (roles[i].Role == "Melee")
                    roles[i] = (roles[i].Role, System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Append(roles[i].Jobs, beastmasterId)));
            }
        }

        return roles;
    }

    private const int JobsPerRow = 6;

    // The pages of the picker: the HP bar and the MP bar of the player are two separate pages.
    private const int HpPage = 0;
    private const int MpPage = 1;
    private const int TargetPage = 2;
    private const int TargetOfTargetPage = 3;
    private const int FocusPage = 4;
    private const int PartyPage = 5;
    private const int AlliancePage = 6;
    private const int MousePage = 7;
    // (The MP cards come at the end of the Player page; MpPage is not a button of the picker.)
    private static readonly string[] PickerNames = { "Player", "MP Bar", "Target", "Target of target", "Focus", "Party List", "Alliance List", "Mouse" };
    private static readonly string[] FrameNames = { "HP Bar", "Player MP Bar", "Target frame", "Target of target frame", "Focus frame" };

    private readonly Plugin plugin;

    // Which frame the cards below edit (an index into FrameNames).
    private int selectedFrame;

    // The name search of the list of the enhancements and the one of the enfeeblements of the party.
    private sealed class StatusSearchState
    {
        public string Text = string.Empty;
        public string Applied = string.Empty;
        public IReadOnlyList<StatusSearchResult> Results = Array.Empty<StatusSearchResult>();
    }

    private readonly StatusSearchState enhancementSearch = new();
    private readonly StatusSearchState enfeeblementSearch = new();
    private readonly StatusSearchState frameEnhancementSearch = new();
    private readonly StatusSearchState frameEnfeeblementSearch = new();

    // The search of the "always show" list of each card of icons, by card.
    private readonly Dictionary<string, StatusSearchState> extraSearches = new();

    public HudBarEditor(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Draw()
    {
        // While this page is open, the frame shows sample values if the real unit is not there.
        plugin.HudBarSystem.PreviewRequested = true;

        // One tab per frame, like the nameplates and the progress bars.
        if (!ImGui.BeginTabBar("##uf_tabs"))
            return;

        for (var i = 0; i < PickerNames.Length; i++)
        {
            if (i == MpPage)
                continue;

            if (!ImGui.BeginTabItem(PickerNames[i]))
                continue;

            selectedFrame = i;

            // The pages that only hold sub-tabs (Player; Target, Focus and Party List with Frame and Status icons) let the sub-tabs scroll their own bodies.
            using (Widgets.TabBody($"##uf_body_{i}", i is not (HpPage or TargetPage or FocusPage or PartyPage)))
                DrawPage();

            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    // The mouse tab: what the mouse does over the frames (mouseover actions) and the rings around the cursor.
    private void DrawMouse()
    {
        Widgets.Card("##card_mouseover", 6, () =>
        {
            Widgets.SectionLabel("Mouseover actions");

            var mouseover = plugin.Configuration.MouseoverActions;
            if (ImGui.Checkbox("Enabled##mouseover", ref mouseover))
            {
                plugin.Configuration.MouseoverActions = mouseover;
                plugin.RequestSave();
            }

            Widgets.Tip("With the mouse over one of the frames of NahjaUI (yours, the party, the alliance, the enemies), an action you use goes to that frame's unit, if the action can be used on it. Otherwise it goes where it would go anyway. Actions placed on the ground are dropped where that unit is.");
        });

        // The mouse cursor ring and the global cooldown ring.
        plugin.CursorRingSystem.DrawSettings();
    }

    // The cards of the selected frame.
    private void DrawPage()
    {
        var frames = plugin.Configuration.HudBars;
        var system = plugin.HudBarSystem;


        // The mouse: the mouseover actions over the frames and the rings around the cursor.
        if (selectedFrame == MousePage)
        {
            DrawMouse();
            return;
        }

        // The alliance list: one grid with its own cards.
        if (selectedFrame == AlliancePage)
        {
            plugin.AllianceListEditorPage.Draw();
            return;
        }

        // The party list: Frame, Icons, MP bar, Enhancements and Enfeeblements, each one a page without cards.
        if (selectedFrame == PartyPage)
        {
            plugin.PartyListSystem.PreviewRequested = true;
            DrawPartyTabs(frames.Party);
            return;
        }

        var (settings, element) = selectedFrame switch
        {
            TargetPage => (frames.Target, system.TargetElement),
            TargetOfTargetPage => (frames.TargetOfTarget, system.TargetOfTargetElement),
            FocusPage => (frames.Focus, system.FocusElement),
            _ => (frames.Player, system.PlayerElement)
        };

        var isPlayer = selectedFrame == HpPage;

        // The Player page has sub-tabs: the HP bar, the MP bar and the progress bar.
        if (isPlayer)
        {
            DrawParameterBarTabs(settings, element);
            return;
        }

        // The target of target: one page, the frame (it has no status icons and no progress bar).
        if (selectedFrame == TargetOfTargetPage)
        {
            var tot = plugin.GameData.Current.TargetOfTarget;

            DrawFrameBar("HP Bar", settings, element, tot?.Hp ?? 104071u, tot?.MaxHp ?? 140000u,
                null, TargetRoleTip, () =>
                {
                    var showFrame = settings.ShowFrame;
                    if (ImGui.Checkbox("Show the HP bar (off: only the name)", ref showFrame))
                    {
                        settings.ShowFrame = showFrame;
                        plugin.RequestSave();
                    }
                });
            return;
        }

        // The target and the focus: Frame, Enhancements, Enfeeblements and Progress Bar.
        if (selectedFrame == TargetPage)
            DrawUnitTabs("target", settings, element, plugin.GameData.Current.Target,
                "It only works if the game's target info is set to separate parts in its HUD layout.", plugin.ProgressBarEditorPage.DrawTarget);
        else
            DrawUnitTabs("focus", settings, element, plugin.GameData.Current.Focus, null, plugin.ProgressBarEditorPage.DrawFocus);
    }

    private const string TargetRoleTip = "On: when the unit is a player, the bar is painted with the color of its role (tank, healer or damage), as set in Appearance.\nOff: the default color for frames, also set in Appearance (the light blue of the game).\nEnemies and NPCs keep their own colors.";

    // The pages of a target or a focus: Frame, Enhancements, Enfeeblements and Progress Bar. Each one is a page without cards.
    private void DrawUnitTabs(string key, HudBarSettings settings, LayoutElement element, UnitSnapshot? unit, string? enabledHint, Action progressBar)
    {
        if (!ImGui.BeginTabBar($"##uf_{key}_tabs"))
            return;

        if (ImGui.BeginTabItem("HP Bar"))
        {
            using (Widgets.TabBody($"##uf_body_{key}_frame"))
                DrawFrameBar(null, settings, element, unit?.Hp ?? 104071u, unit?.MaxHp ?? 140000u, enabledHint, TargetRoleTip);

            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Enhancements"))
        {
            using (Widgets.TabBody($"##uf_body_{key}_enh"))
                DrawStatusRows($"##uf_{key}_enhancements", "Enhancements", settings.Enhancements, true, frameEnhancementSearch, flat: true);

            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Enfeeblements"))
        {
            using (Widgets.TabBody($"##uf_body_{key}_enf"))
                DrawStatusRows($"##uf_{key}_enfeeblements", "Enfeeblements", settings.Enfeeblements, false, frameEnfeeblementSearch, flat: true);

            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Progress Bar"))
        {
            using (Widgets.TabBody($"##uf_body_{key}_progress"))
                progressBar();

            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    // The pages of the party list: Frame (the same page as the other frames, plus the space between bars), Icons (the ones that only exist on the party),
    // MP Bar, Enhancements, Enfeeblements and Progress Bar.
    private void DrawPartyTabs(PartyListSettings party)
    {
        if (!ImGui.BeginTabBar("##uf_party_tabs"))
            return;

        if (ImGui.BeginTabItem("HP Bar"))
        {
            using (Widgets.TabBody("##uf_body_party_frame"))
                DrawFrameBar(null, party.Look, plugin.PartyListSystem.PartyElement, 104071u, 140000u,
                    "The game's Party List is the one hidden.",
                    "On: the bar is painted with the color of the role of each member (tank, healer or damage), as set in Appearance.\nOff: the default color for frames, also set in Appearance (the light blue of the game).",
                    () =>
                    {
                        var spacing = party.RowSpacingPx;
                        if (ImGui.SliderInt("Space between bars (px)", ref spacing, 0, 30))
                        {
                            party.RowSpacingPx = spacing;
                            plugin.RequestSave();
                        }
                    },
                    () =>
                    {
                        var fromBottom = party.StartFromBottom;
                        if (ImGui.Checkbox("Start from the bottom", ref fromBottom))
                        {
                            party.StartFromBottom = fromBottom;
                            plugin.RequestSave();
                        }

                        if (ImGui.IsItemHovered())
                            ImGui.SetTooltip("The bars sit at the bottom of the box of the list (the empty places are on top) instead of the top. The same option is in Unlock Mode.");

                        var showYourself = party.ShowYourself;
                        if (ImGui.Checkbox("Show yourself in the party list", ref showYourself))
                        {
                            party.ShowYourself = showYourself;
                            plugin.RequestSave();
                        }

                        if (ImGui.IsItemHovered())
                            ImGui.SetTooltip("You are still part of the game's party list: target cycling and macros like <1>, <2>... still include you.");
                    });

            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Icons"))
        {
            using (Widgets.TabBody("##uf_body_party_icons"))
                DrawPartyIcons(party);

            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("MP Bar"))
        {
            using (Widgets.TabBody("##uf_body_party_mp"))
                DrawPartyMp(party);

            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Enhancements"))
        {
            using (Widgets.TabBody("##uf_body_party_enh"))
                DrawStatusRows("##uf_party_enhancements", "Enhancements", party.Enhancements, true, enhancementSearch, flat: true);

            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Enfeeblements"))
        {
            using (Widgets.TabBody("##uf_body_party_enf"))
                DrawStatusRows("##uf_party_enfeeblements", "Enfeeblements", party.Enfeeblements, false, enfeeblementSearch, canOnlyMine: false, flat: true);

            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Progress Bar"))
        {
            using (Widgets.TabBody("##uf_body_party_progress"))
            {
                // While the tab is open, every bar shows a sample cast so it can be adjusted without anybody casting.
                plugin.PartyListSystem.PreviewRequested = true;
                plugin.ProgressBarEditorPage.DrawParty(party);
            }

            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Alliance Letter"))
        {
            using (Widgets.TabBody("##uf_body_party_letter"))
            {
                // While the tab is open, a sample letter is shown so it can be placed without being in an alliance.
                plugin.PartyListSystem.PreviewRequested = true;

                var show = party.ShowAllianceLetter;
                if (ImGui.Checkbox("Enabled##party_letter", ref show))
                {
                    party.ShowAllianceLetter = show;
                    plugin.RequestSave();
                }

                Widgets.Tip("The letter of your own party in the alliance (A, B, C...). The position is relative to the rows of the list that are drawn, so it follows a party that is not full.");

                if (party.ShowAllianceLetter && TextControls(party.AllianceLetter))
                    plugin.RequestSave();
            }

            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    // The Player page (the HP and MP bars of the player, and the progress bar of its casts): one sub-tab for each.
    private void DrawParameterBarTabs(HudBarSettings settings, LayoutElement element)
    {
        if (!ImGui.BeginTabBar("##uf_param_tabs"))
            return;

        if (ImGui.BeginTabItem("HP Bar"))
        {
            using (Widgets.TabBody("##uf_body_hp"))
                DrawPlayerHpBar(settings, element);

            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("MP Bar"))
        {
            using (Widgets.TabBody("##uf_body_mp"))
                DrawPlayerMpBar(settings);

            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Progress Bar"))
        {
            using (Widgets.TabBody("##uf_body_progress"))
                plugin.ProgressBarEditorPage.DrawPlayer();

            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    // ---------------------------------------------------------------- cards

    // The HP bar tab of the player: one continuous page (no cards): the bar, the name, the job icon, the level and the HP text.
    private void DrawPlayerHpBar(HudBarSettings settings, LayoutElement element)
    {
        var unit = plugin.GameData.Current.Player;

        DrawFrameBar(null, settings, element, unit?.Hp ?? 104071u, unit?.MaxHp ?? 140000u,
            "Turns the whole Player frame on or off: the HP bar and the MP bar.",
            "On: the bar is painted with the color of your role (tank, healer or damage), as set in Appearance.\nOff: the default color for frames, also set in Appearance (the light blue of the game).");
    }

    // The same page for the player's HP bar and the target's frame: the bar, the name, the job icon, the level and the HP text.
    private void DrawFrameBar(string? title, HudBarSettings settings, LayoutElement element, uint hp, uint maxHp, string? enabledHint, string roleTip, Action? extra = null, Action? besideChecks = null)
    {
        // The title only where the page has no tabs (the target of target): in a tab, the tab already says it.
        if (title is not null)
            Widgets.SectionLabel(title);

        var enabled = settings.Enabled;
        if (ImGui.Checkbox("Enabled", ref enabled))
        {
            settings.Enabled = enabled;
            plugin.RequestSave();
        }
        Widgets.EnabledHint(enabledHint);

        ImGui.SameLine();

        var roleColor = settings.RoleColor;
        if (ImGui.Checkbox("Role color", ref roleColor))
        {
            settings.RoleColor = roleColor;
            plugin.RequestSave();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(roleTip);

        // A third check of this frame only, on the same line (the party list: where the rows start).
        if (besideChecks is not null)
        {
            ImGui.SameLine();
            ImGui.PushID("frame_beside");
            besideChecks();
            ImGui.PopID();
        }

        // The target, the focus and the party list fade their unit when it is out of reach (the player and the target of target do not).
        var allFrames = plugin.Configuration.HudBars;
        if (ReferenceEquals(settings, allFrames.Target) || ReferenceEquals(settings, allFrames.Focus) || ReferenceEquals(settings, allFrames.Party.Look))
        {
            var fade = allFrames.FadeOf(settings.FadeOutOfReach, false);
            if (ImGui.Checkbox("Fade when out of reach", ref fade))
            {
                settings.FadeOutOfReach = fade;
                plugin.RequestSave();
            }

            Widgets.Tip("Fades the unit when the game says it is too far or out of sight: allies beyond 30 yalms (the range of a heal) and enemies beyond 25 yalms (the range of an attack spell).");
        }

        ImGui.Spacing();

        // The size belongs to the layout system, like the position.
        var layout = element.Layout;

        var width = layout.Width;
        if (NahjaUI.Core.Ui.CommitInput.Int("Width (px)", ref width, 1, 10))
        {
            layout.Width = Math.Clamp(width, 1, 4000);
            plugin.RequestSave();
        }

        var height = layout.Height;
        if (NahjaUI.Core.Ui.CommitInput.Int("Height (px)", ref height, 1, 10))
        {
            layout.Height = Math.Clamp(height, 1, 1000);
            plugin.RequestSave();
        }

        // What only this frame has (the space between the bars of the party, the HP bar of the target of target).
        if (extra is not null)
        {
            ImGui.PushID("frame_extra");
            extra();
            ImGui.PopID();
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        // One page, one window: the same labels of different sections (Position, Offset, Text size...) need their own id scope.
        ImGui.PushID("hp_name");
        DrawNameBody(settings);
        ImGui.PopID();

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.PushID("hp_level");
        DrawLevelSection(settings.Level, selectedFrame is HpPage or PartyPage);
        ImGui.PopID();

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.PushID("hp_icon");
        DrawIconSection(settings.Icon);
        ImGui.PopID();

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.PushID("hp_text");
        DrawValueTextBody("HP", settings, settings.Hp, hp, maxHp);
        ImGui.PopID();
    }

    // The job icon: shown or not, which set, where (next to the name or free over the bar) and how big.
    internal void DrawIconSection(FrameJobIconSettings icon)
    {
        Widgets.SectionLabel("Job icon");

        var enabled = icon.Enabled;
        if (ImGui.Checkbox("Show the job icon", ref enabled))
        {
            icon.Enabled = enabled;
            plugin.RequestSave();
        }

        var style = icon.Style;
        if (EnumCombo("Icon set", ref style, value => value == PartyJobIconStyle.Light ? "Light (frame with the color of the role)" : "Plain (gold outline)"))
        {
            icon.Style = style;
            plugin.RequestSave();
        }

        var placement = icon.Placement;
        if (EnumCombo("Where##icon", ref placement, PlacementLabel))
        {
            icon.Placement = placement;
            plugin.RequestSave();
        }

        if (placement == NamePartPlacement.Free)
        {
            var anchor = icon.Anchor;
            if (EnumCombo("Position##icon", ref anchor, point => point.Label()))
            {
                icon.Anchor = anchor;
                plugin.RequestSave();
            }

            var x = icon.OffsetX;
            if (NahjaUI.Core.Ui.CommitInput.Int("Offset X (px)##icon", ref x, 1, 5))
            {
                icon.OffsetX = x;
                plugin.RequestSave();
            }

            var y = -icon.OffsetY;
            if (NahjaUI.Core.Ui.CommitInput.Int("Offset Y (px)##icon", ref y, 1, 5))
            {
                icon.OffsetY = -y;
                plugin.RequestSave();
            }
        }

        var size = icon.SizePx;
        if (NahjaUI.Core.Ui.CommitInput.Int("Size (px)##icon", ref size, 1, 2))
        {
            icon.SizePx = Math.Clamp(size, 8, 64);
            plugin.RequestSave();
        }
    }

    // The level: shown or not, with "Lv" or not, where (next to the name or free over the bar), and the look of its text.
    private void DrawLevelSection(FrameLevelSettings level, bool offerSyncOption)
    {
        Widgets.SectionLabel("Level");

        var enabled = level.Enabled;
        if (ImGui.Checkbox("Show the level", ref enabled))
        {
            level.Enabled = enabled;
            plugin.RequestSave();
        }

        if (offerSyncOption)
        {
            var onlySynced = level.OnlyWhenSynced;
            if (ImGui.Checkbox("Only show it while I am level synced", ref onlySynced))
            {
                level.OnlyWhenSynced = onlySynced;
                plugin.RequestSave();
            }
        }

        var prefix = level.Prefix;
        if (ImGui.Checkbox("Write \"Lv\" before the number", ref prefix))
        {
            level.Prefix = prefix;
            plugin.RequestSave();
        }

        var placement = level.Placement;
        if (EnumCombo("Where##level", ref placement, PlacementLabel))
        {
            level.Placement = placement;
            plugin.RequestSave();
        }

        ImGui.Spacing();

        if (TextControls(level.Text, GlobalColors.DefaultLevelText, placement == NamePartPlacement.Free))
            plugin.RequestSave();
    }

    private static string PlacementLabel(NamePartPlacement placement) => placement switch
    {
        NamePartPlacement.BeforeName => "Before the name",
        NamePartPlacement.AfterName => "After the name",
        NamePartPlacement.Free => "Free (its own position)",
        _ => placement.ToString()
    };

    // What is only about the party: space between bars, MP bar, and how the targeted member is marked.
    // The icons that only exist on the party list: cutscene, leader and raise. (The job icon and the level are the ones of every frame, in the Frame tab.)
    private void DrawPartyIcons(PartyListSettings party)
    {
        Widgets.SectionLabel("Cutscene icon");

        var showCutscene = party.ShowCutsceneIcon;
        if (ImGui.Checkbox("Show an icon when a member is watching a cutscene", ref showCutscene))
        {
            party.ShowCutsceneIcon = showCutscene;
            plugin.RequestSave();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("The game's own icon of the status \"Viewing Cutscene\", the one its party list shows. Nothing is shown when the game does not say it.");

        if (party.ShowCutsceneIcon)
        {
            ImGui.PushID("pf_cutscene");
            DrawPlacedIcon(party.CutsceneIconSizePx, v => party.CutsceneIconSizePx = v, party.CutsceneIconBarAnchor, v => party.CutsceneIconBarAnchor = v,
                party.CutsceneIconOffsetX, v => party.CutsceneIconOffsetX = v,
                party.CutsceneIconOffsetY, v => party.CutsceneIconOffsetY = v);
            ImGui.PopID();
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        Widgets.SectionLabel("Leader icon");

        var showLeader = party.ShowLeaderIcon;
        if (ImGui.Checkbox("Show the leader icon", ref showLeader))
        {
            party.ShowLeaderIcon = showLeader;
            plugin.RequestSave();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("The game's own icon of the party leader (the \"Party Leader\" status). Nothing is shown when you are alone. The preview puts it on the first member.");

        if (party.ShowLeaderIcon)
        {
            ImGui.PushID("pf_leader");
            DrawPlacedIcon(party.LeaderIconSizePx, v => party.LeaderIconSizePx = v, party.LeaderIconBarAnchor, v => party.LeaderIconBarAnchor = v,
                party.LeaderIconOffsetX, v => party.LeaderIconOffsetX = v,
                party.LeaderIconOffsetY, v => party.LeaderIconOffsetY = v);
            ImGui.PopID();
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        Widgets.SectionLabel("Raise icon");

        var showRaise = party.ShowRaiseIcon;
        if (ImGui.Checkbox("Show the raise that is being cast on a dead member", ref showRaise))
        {
            party.ShowRaiseIcon = showRaise;
            plugin.RequestSave();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("The text of a dead member changes from Dead to Raising and the icon of the action being cast (Raise, Resurrection, Ascend, Egeiro, Verraise) shows behind it. It only knows the casts of members of your party that the game has loaded near you.");

        if (party.ShowRaiseIcon)
        {
            ImGui.PushID("pf_raise");
            DrawPlacedIcon(party.RaiseIconSizePx, v => party.RaiseIconSizePx = v, party.RaiseIconBarAnchor, v => party.RaiseIconBarAnchor = v,
                party.RaiseIconOffsetX, v => party.RaiseIconOffsetX = v,
                party.RaiseIconOffsetY, v => party.RaiseIconOffsetY = v);
            ImGui.PopID();
        }
    }

    // The place of an icon over a bar: its size, one position (the same point of the bar and of the icon), and the offsets (up is plus: the saved Y counts downwards).
    private void DrawPlacedIcon(int sizePx, Action<int> setSize, AnchorPoint barAnchor, Action<AnchorPoint> setBar,
        int offsetX, Action<int> setX, int offsetY, Action<int> setY)
    {
        var size = sizePx;
        if (ImGui.SliderInt("Icon size (px)", ref size, 8, 64))
        {
            setSize(size);
            plugin.RequestSave();
        }

        var bar = barAnchor;
        if (EnumCombo("Position", ref bar, point => point.Label()))
        {
            setBar(bar);
            plugin.RequestSave();
        }

        var x = offsetX;
        if (NahjaUI.Core.Ui.CommitInput.Int("Offset X (px)", ref x, 1, 5))
        {
            setX(Math.Clamp(x, -500, 500));
            plugin.RequestSave();
        }

        var y = -offsetY;
        if (NahjaUI.Core.Ui.CommitInput.Int("Offset Y (px)", ref y, 1, 5))
        {
            setY(-Math.Clamp(y, -500, 500));
            plugin.RequestSave();
        }
    }

    // The MP bar of each member of the party: for whom, its size and its place on the bar of the member.
    private void DrawPartyMp(PartyListSettings party)
    {
        var mpMode = party.MpMode;
        if (EnumCombo("Show it for", ref mpMode, PartyMpLabel))
        {
            party.MpMode = mpMode;
            plugin.RequestSave();
        }

        var mpWidth = party.MpWidthPx;
        if (NahjaUI.Core.Ui.CommitInput.Int("Width (px, 0 = same as the bar)", ref mpWidth, 1, 10))
        {
            party.MpWidthPx = Math.Clamp(mpWidth, 0, 500);
            plugin.RequestSave();
        }

        var mpHeight = party.Look.MpHeightPx;
        if (NahjaUI.Core.Ui.CommitInput.Int("Height (px)", ref mpHeight, 1, 10))
        {
            party.Look.MpHeightPx = Math.Clamp(mpHeight, 1, 1000);
            plugin.RequestSave();
        }

        var barAnchor = party.MpBarAnchor;
        if (EnumCombo("Position", ref barAnchor, point => point.Label()))
        {
            party.MpBarAnchor = barAnchor;
            plugin.RequestSave();
        }

        var offsetX = party.MpOffsetX;
        if (NahjaUI.Core.Ui.CommitInput.Int("Offset X (px)", ref offsetX, 1, 5))
        {
            party.MpOffsetX = Math.Clamp(offsetX, -500, 500);
            plugin.RequestSave();
        }

        // Up is plus (the saved value counts downwards, so the sign is turned in the editors).
        var offsetY = -party.MpOffsetY;
        if (NahjaUI.Core.Ui.CommitInput.Int("Offset Y (px)", ref offsetY, 1, 5))
        {
            party.MpOffsetY = -Math.Clamp(offsetY, -500, 500);
            plugin.RequestSave();
        }
    }

    // One row of icons of the party (enhancements or enfeeblements): what it shows, where it goes, how big the icons are.
    private void DrawStatusRows(string cardId, string title, StatusRowSettings row, bool isEnhancement, StatusSearchState search, bool canAttach = true, bool canOnlyMine = true, bool flat = false, string barName = "The HP bar")
    {
        var kind = isEnhancement ? "enhancement" : "enfeeblement";

        // Run the name search only when the text changed.
        if (search.Text != search.Applied)
        {
            search.Applied = search.Text;
            search.Results = search.Text.Trim().Length >= 3
                ? GameNames.SearchStatuses(search.Text.Trim(), 10)
                : Array.Empty<StatusSearchResult>();
        }

        if (!extraSearches.TryGetValue(cardId, out var extra))
            extraSearches[cardId] = extra = new StatusSearchState();

        if (extra.Text != extra.Applied)
        {
            extra.Applied = extra.Text;
            extra.Results = extra.Text.Trim().Length >= 3
                ? GameNames.SearchStatuses(extra.Text.Trim(), 10)
                : Array.Empty<StatusSearchResult>();
        }

        var lines = 44 + plugin.Configuration.Filters.Filters.Count * 2 + row.StatusIds.Count + search.Results.Count + row.ExtraStatusIds.Count + extra.Results.Count;

        void Body()
        {
            // In a flat page the tab already says "Enhancements" or "Enfeeblements".
            if (!flat)
                Widgets.SectionLabel(title);

            var enabled = row.Enabled;
            if (ImGui.Checkbox($"Show {kind}s next to the bar", ref enabled))
            {
                row.Enabled = enabled;
                plugin.RequestSave();
            }

            // Where nobody applies them (enfeeblements on friends, enhancements on enemies) the option would only hide them all.
            if (canOnlyMine)
            {
                var onlyMine = row.OnlyMine;
                if (ImGui.Checkbox("Only the ones I applied", ref onlyMine))
                {
                    row.OnlyMine = onlyMine;
                    plugin.RequestSave();
                }
            }
            else if (row.OnlyMine)
            {
                row.OnlyMine = false;
                plugin.RequestSave();
            }

            ImGui.Spacing();

            var filter = row.Filter;
            if (EnumCombo("Which ones", ref filter, mode => PartyFilterLabel(mode, kind)))
            {
                row.Filter = filter;
                plugin.RequestSave();
            }

            ImGui.Spacing();

            // The row can follow the other row of the frame instead of the bar (the enhancements one the enfeeblements and the other way round).
            if (canAttach)
            {
                var otherName = isEnhancement ? "The enfeeblements row" : "The enhancements row";
                if (ImGui.BeginCombo("Attach to", row.AttachTo == StatusRowAttach.Frame ? barName : otherName, ImGuiComboFlags.None))
                {
                    if (ImGui.Selectable(barName, row.AttachTo == StatusRowAttach.Frame))
                    {
                        row.AttachTo = StatusRowAttach.Frame;
                        plugin.RequestSave();
                    }

                    if (ImGui.Selectable(otherName, row.AttachTo == StatusRowAttach.OtherRow))
                    {
                        row.AttachTo = StatusRowAttach.OtherRow;
                        plugin.RequestSave();
                    }

                    ImGui.EndCombo();
                }
            }

            var attachedToRow = canAttach && row.AttachTo == StatusRowAttach.OtherRow;
            var barAnchor = row.BarAnchor;
            if (EnumCombo(attachedToRow ? "Position on the other row" : "Position", ref barAnchor, point => point.Label()))
            {
                row.BarAnchor = barAnchor;
                plugin.RequestSave();
            }

            var offsetX = row.OffsetX;
            if (NahjaUI.Core.Ui.CommitInput.Int("Offset X (px)", ref offsetX, 1, 5))
            {
                row.OffsetX = Math.Clamp(offsetX, -500, 500);
                plugin.RequestSave();
            }

            // Up is plus (the saved value counts downwards, so the sign is turned in the editors).
            var offsetY = -row.OffsetY;
            if (NahjaUI.Core.Ui.CommitInput.Int("Offset Y (px)", ref offsetY, 1, 5))
            {
                row.OffsetY = -Math.Clamp(offsetY, -500, 500);
                plugin.RequestSave();
            }

            var growth = row.Growth;
            if (EnumCombo("Grow towards", ref growth, GrowthLabel))
            {
                row.Growth = growth;
                plugin.RequestSave();
            }

            if (NextLineCombo(row))
                plugin.RequestSave();

            var perLine = row.IconsPerLine;
            if (ImGui.SliderInt("Icons per line", ref perLine, 1, 30))
            {
                row.IconsPerLine = perLine;
                plugin.RequestSave();
            }

            ImGui.Spacing();

            var width = row.IconWidth;
            if (NahjaUI.Core.Ui.CommitInput.Int("Icon width (px)", ref width, 1, 10))
            {
                row.IconWidth = Math.Clamp(width, 8, 128);
                plugin.RequestSave();
            }

            var height = row.IconHeight;
            if (NahjaUI.Core.Ui.CommitInput.Int("Icon height (px)", ref height, 1, 10))
            {
                row.IconHeight = Math.Clamp(height, 8, 128);
                plugin.RequestSave();
            }

            var spacing = row.SpacingPx;
            if (ImGui.SliderInt("Space between icons (px)", ref spacing, 0, 30))
            {
                row.SpacingPx = spacing;
                plugin.RequestSave();
            }

            var maxIcons = row.MaxIcons;
            if (ImGui.SliderInt("Most icons shown", ref maxIcons, 1, 30))
            {
                row.MaxIcons = maxIcons;
                plugin.RequestSave();
            }

            var order = row.Order;
            if (EnumCombo("Order", ref order, OrderLabel))
            {
                row.Order = order;
                plugin.RequestSave();
            }

            ImGui.Spacing();

            var showTimer = row.ShowTimer;
            if (ImGui.Checkbox("Show the time left", ref showTimer))
            {
                row.ShowTimer = showTimer;
                plugin.RequestSave();
            }

            if (StatusTextControls(row, true))
                plugin.RequestSave();

            ImGui.Spacing();

            var showStacks = row.ShowStacks;
            if (ImGui.Checkbox("Show the stack count", ref showStacks))
            {
                row.ShowStacks = showStacks;
                plugin.RequestSave();
            }

            if (StatusTextControls(row, false))
                plugin.RequestSave();

            if (row.Filter == StatusRowFilter.All)
            {
                ImGui.Spacing();
                ImGui.TextColored(Theme.TextMuted, $"Every {kind} is shown. Pick \"Only the ones in my list\" to choose them.");
            }
            else
            {
                DrawPartyStatusList(row, isEnhancement, kind, search);
            }

            DrawExtraStatusList(row, kind, cardId, extra);
        }

        // Flat: no card, one page of the tab. The id scope keeps the labels of this page apart from the ones of the other tabs.
        if (flat)
        {
            ImGui.PushID(cardId);
            Body();
            ImGui.PopID();
        }
        else
        {
            Widgets.Card(cardId, lines, Body);
        }
    }

    // Statuses that are always shown whoever applied them, even with "only the ones I applied" on.
    private void DrawExtraStatusList(StatusRowSettings row, string kind, string cardId, StatusSearchState search)
    {
        ImGui.Spacing();
        ImGui.TextColored(Theme.TextMuted, $"Always show these {kind}s, whoever applied them:");

        if (row.ExtraStatusIds.Count == 0)
            ImGui.TextColored(Theme.TextMuted, "  Nothing in the list yet.");

        uint? toRemove = null;
        foreach (var id in row.ExtraStatusIds)
        {
            ImGui.Text($"  {GameNames.StatusName(id)} ({id})");
            ImGui.SameLine();

            if (ImGui.SmallButton($"Remove##xrm_{cardId}_{id}"))
                toRemove = id;
        }

        if (toRemove is not null)
        {
            row.ExtraStatusIds.Remove(toRemove.Value);
            plugin.RequestSave();
        }

        var text = search.Text;
        if (ImGui.InputText($"Search by name##xsearch_{cardId}", ref text, 64))
            search.Text = text;

        foreach (var result in search.Results)
        {
            if (row.ExtraStatusIds.Contains(result.Id))
                continue;

            if (ImGui.Selectable($"{result.Name} ({result.Id})##xres_{cardId}_{result.Id}"))
            {
                row.ExtraStatusIds.Add(result.Id);
                plugin.RequestSave();
            }
        }
    }

    private readonly Dictionary<string, StatusSearchState> otherRowSearches = new();

    /// <summary>One row of status icons for another page (the nameplates): the same card as the one of the frames.</summary>
    internal void DrawStatusRowCard(string cardId, string title, StatusRowSettings row, bool isEnhancement, bool canAttach = true, string barName = "The nameplate", bool flat = false, bool canOnlyMine = true)
    {
        if (!otherRowSearches.TryGetValue(cardId, out var search))
            otherRowSearches[cardId] = search = new StatusSearchState();

        DrawStatusRows(cardId, title, row, isEnhancement, search, canAttach, canOnlyMine: canOnlyMine, flat: flat, barName: barName);
    }

    // The filters of the Filters page: the statuses of a ticked filter count as part of the list. The ticked ones come first, in the order
    // of priority, and each one can be limited to the statuses you applied.
    internal void DrawFilterChecks(StatusRowSettings row)
    {
        var filters = plugin.Configuration.Filters.Filters;
        if (filters.Count == 0)
            return;

        // Filters that were deleted do not stay in the list.
        row.FilterIds.RemoveAll(id => plugin.Configuration.Filters.Find(id) is null);
        row.OnlyMineFilterIds.RemoveAll(id => !row.FilterIds.Contains(id));

        ImGui.Spacing();
        ImGui.TextColored(Theme.TextMuted, "Filters (their statuses count as part of the list):");

        var priority = row.PriorityByFilter;
        if (ImGui.Checkbox($"The first filter goes first, whatever the time left##prio_{row.GetHashCode()}", ref priority))
        {
            row.PriorityByFilter = priority;
            plugin.RequestSave();
        }

        int? moveUp = null;
        int? moveDown = null;
        for (var i = 0; i < row.FilterIds.Count; i++)
        {
            var filter = plugin.Configuration.Filters.Find(row.FilterIds[i])!;

            var on = true;
            if (ImGui.Checkbox($"{filter.Name}##flt_{row.GetHashCode()}_{filter.Id}", ref on) && !on)
            {
                row.FilterIds.RemoveAt(i);
                row.OnlyMineFilterIds.Remove(filter.Id);
                plugin.RequestSave();
                return;
            }

            ImGui.SameLine();
            if (i > 0 && ImGui.SmallButton($"Up##up_{row.GetHashCode()}_{filter.Id}"))
                moveUp = i;

            if (i > 0)
                ImGui.SameLine();

            if (i < row.FilterIds.Count - 1 && ImGui.SmallButton($"Down##dn_{row.GetHashCode()}_{filter.Id}"))
                moveDown = i;

            if (i < row.FilterIds.Count - 1)
                ImGui.SameLine();

            var mine = row.OnlyMineFilterIds.Contains(filter.Id);
            if (ImGui.Checkbox($"Only mine##mine_{row.GetHashCode()}_{filter.Id}", ref mine))
            {
                if (mine)
                    row.OnlyMineFilterIds.Add(filter.Id);
                else
                    row.OnlyMineFilterIds.Remove(filter.Id);

                plugin.RequestSave();
            }
        }

        if (moveUp is { } up)
        {
            (row.FilterIds[up - 1], row.FilterIds[up]) = (row.FilterIds[up], row.FilterIds[up - 1]);
            plugin.RequestSave();
        }
        else if (moveDown is { } down)
        {
            (row.FilterIds[down + 1], row.FilterIds[down]) = (row.FilterIds[down], row.FilterIds[down + 1]);
            plugin.RequestSave();
        }

        foreach (var filter in filters)
        {
            if (row.FilterIds.Contains(filter.Id))
                continue;

            var on = false;
            if (ImGui.Checkbox($"{filter.Name}##flt_{row.GetHashCode()}_{filter.Id}", ref on) && on)
            {
                row.FilterIds.Add(filter.Id);
                plugin.RequestSave();
            }
        }
    }

    // The list of statuses of a row: what is in it, a way to add from what the party has right now, and a name search.
    private void DrawPartyStatusList(StatusRowSettings row, bool isEnhancement, string kind, StatusSearchState search)
    {
        DrawFilterChecks(row);

        ImGui.Spacing();
        ImGui.TextColored(Theme.TextMuted, row.Filter == StatusRowFilter.OnlyListed ? $"Only these {kind}s are shown:" : $"These {kind}s are hidden:");

        if (row.StatusIds.Count == 0)
            ImGui.TextColored(Theme.TextMuted, "  Nothing in the list yet.");

        uint? toRemove = null;
        for (var i = 0; i < row.StatusIds.Count; i++)
        {
            var id = row.StatusIds[i];
            ImGui.Text($"  {GameNames.StatusName(id)} ({id})");
            ImGui.SameLine();

            if (ImGui.SmallButton($"Remove##rm_{kind}_{id}"))
                toRemove = id;
        }

        if (toRemove is not null)
        {
            row.StatusIds.Remove(toRemove.Value);
            plugin.RequestSave();
        }

        // What the party has right now, to add with one click.
        ImGui.Spacing();
        ImGui.TextColored(Theme.TextMuted, $"On your party right now (click to add):");

        var wanted = (byte)(isEnhancement ? 1 : 2);
        var seen = new HashSet<uint>();

        foreach (var member in plugin.GameData.Current.Party)
        {
            foreach (var status in member.Statuses)
            {
                if (seen.Count >= 10)
                    break;

                if (GameNames.StatusCategory(status.Id) != wanted || row.StatusIds.Contains(status.Id) || !seen.Add(status.Id))
                    continue;

                if (ImGui.Selectable($"{GameNames.StatusName(status.Id)} ({status.Id})##now_{kind}_{status.Id}"))
                {
                    row.StatusIds.Add(status.Id);
                    plugin.RequestSave();
                }
            }
        }

        if (seen.Count == 0)
            ImGui.TextColored(Theme.TextMuted, "  Nothing new at the moment.");

        ImGui.Spacing();

        var text = search.Text;
        if (ImGui.InputText($"Search by name##search_{kind}", ref text, 64))
            search.Text = text;

        foreach (var result in search.Results)
        {
            if (row.StatusIds.Contains(result.Id))
                continue;

            var resultKind = result.Category switch
            {
                1 => "enhancement",
                2 => "enfeeblement",
                _ => string.Empty
            };

            if (ImGui.Selectable($"{result.Name} ({result.Id})   {resultKind}##res_{kind}_{result.Id}"))
            {
                row.StatusIds.Add(result.Id);
                plugin.RequestSave();
            }
        }
    }

    // A text size typed or stepped with + / -, always between the smallest and the biggest letter height.
    internal static bool SizeCombo(string label, ref int value)
    {
        var shown = OverlayFonts.ClampTextSize(value);
        if (!NahjaUI.Core.Ui.CommitInput.Int(label, ref shown, 1, 3))
            return false;

        shown = OverlayFonts.ClampTextSize(shown);
        if (shown == value)
            return false;

        value = shown;
        return true;
    }

    private static string PartyFilterLabel(StatusRowFilter mode, string kind) => mode switch
    {
        StatusRowFilter.All => $"Every {kind}",
        StatusRowFilter.OnlyListed => "Only the ones in my list or filters",
        _ => "All except my list and filters"
    };

    internal static string OrderLabel(StatusOrder order) => order == StatusOrder.Ascending
        ? "Ascending (shortest time first)"
        : "Descending (longest time first)";

    /// <summary>"Next line goes": the two sides that fit the growth of the row (above or under for a horizontal line, left or right for a vertical one).</summary>
    internal static bool NextLineCombo(StatusRowSettings row)
    {
        var options = row.GrowsHorizontally
            ? new[] { StatusRowGrowth.Down, StatusRowGrowth.Up }
            : new[] { StatusRowGrowth.Right, StatusRowGrowth.Left };

        var value = row.NextLineNow;
        if (!EnumCombo("Next line goes", ref value, GrowthLabel, options))
            return false;

        row.NextLine = value;
        return true;
    }

    /// <summary>The six words of every "Grow towards" of the interface.</summary>
    internal static string GrowthLabel(StatusRowGrowth growth) => growth switch
    {
        StatusRowGrowth.Left => "Left",
        StatusRowGrowth.Right => "Right",
        StatusRowGrowth.Up => "Up",
        StatusRowGrowth.Down => "Down",
        StatusRowGrowth.CenteredHorizontally => "Centered horizontally",
        _ => "Centered vertically"
    };

    private static string PartyMpLabel(PartyMpMode mode) => mode switch
    {
        PartyMpMode.Off => "No one",
        PartyMpMode.Healers => "Healers",
        PartyMpMode.HealersAndRaisers => "Healers and jobs that can raise",
        _ => "Everyone"
    };

    // One swatch per job. What is changed here is kept apart from the built-in colours, so it can always be reset.
    // Shown on the Appearance page: three colours, one per role, used by every frame (and the stripe of the party).
    internal void DrawRoleColors()
    {
        var frames = plugin.Configuration.HudBars;
        var defaults = new HudBarsSettings();

        {
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.TextMuted);
            ImGui.TextWrapped("The same for every frame (player, target, target of target, focus and party). Used when a frame's HP color is set to the color of the role.");
            ImGui.PopStyleColor();
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.TextMuted);
            ImGui.TextWrapped("Nameplates take their colors from the game's own options.");
            ImGui.PopStyleColor();
            ImGui.Spacing();

            void Role(string label, Vector4 current, Vector4 original, Action<Vector4> apply)
            {
                var value = current;
                if (Widgets.ColorSetting(label, ref value, original))
                {
                    apply(value);
                    plugin.RequestSave();
                }
            }

            Role("Tank", frames.TankColor, defaults.TankColor, v => frames.TankColor = v);
            Role("Healer", frames.HealerColor, defaults.HealerColor, v => frames.HealerColor = v);
            Role("Damage", frames.DamageColor, defaults.DamageColor, v => frames.DamageColor = v);
            Role("Disciples of the Hand", frames.CrafterColor, defaults.CrafterColor, v => frames.CrafterColor = v);
            Role("Disciples of the Land", frames.GathererColor, defaults.GathererColor, v => frames.GathererColor = v);
        }
    }

    private void DrawNameBody(HudBarSettings settings)
    {
        {
            Widgets.SectionLabel("Name");

            var enabled = settings.Name.Enabled;
            if (ImGui.Checkbox("Show the name", ref enabled))
            {
                settings.Name.Enabled = enabled;
                plugin.RequestSave();
            }

            var format = settings.NameFormat;
            if (EnumCombo("Name format", ref format, NameFormatLabel))
            {
                settings.NameFormat = format;
                plugin.RequestSave();
            }

            // Your own frame is always a player, so the option only makes sense where the unit can be an enemy or an NPC.
            if (selectedFrame != HpPage)
            {
                var onlyPlayers = settings.NameFormatOnlyPlayers;
                if (ImGui.Checkbox("Only shorten the names of players", ref onlyPlayers))
                {
                    settings.NameFormatOnlyPlayers = onlyPlayers;
                    plugin.RequestSave();
                }

            }

            // Enemies only appear in the target, the focus and the target of target (never in the party or alliance lists).
            if (selectedFrame is TargetPage or FocusPage or TargetOfTargetPage)
            {
                var pvpJob = settings.PvpJobAsName;
                if (ImGui.Checkbox("In PvP, show the job of an enemy player instead of his name", ref pvpJob))
                {
                    settings.PvpJobAsName = pvpJob;
                    plugin.RequestSave();
                }
            }

            ImGui.Spacing();

            if (TextControls(settings.Name))
                plugin.RequestSave();
        }
    }

    private void DrawValueTextBody(string name, IValueTextFormat format, FrameTextSettings text, uint current, uint max)
    {
        var custom = format.HpPreset == HpTextPreset.Custom;

        {
            Widgets.SectionLabel($"{name} text");

            var enabled = text.Enabled;
            if (ImGui.Checkbox($"Show the {name} text", ref enabled))
            {
                text.Enabled = enabled;
                plugin.RequestSave();
            }

            var preset = format.HpPreset;
            if (EnumCombo("What it says", ref preset, value => HpPresetLabel(value, name)))
            {
                SetPreset(format, preset);
                plugin.RequestSave();
            }

            if (custom)
            {
                var template = format.CustomTemplate ?? string.Empty;
                if (ImGui.InputText("Template", ref template, 64))
                {
                    SetTemplate(format, template);
                    plugin.RequestSave();
                }

                ImGui.TextColored(Theme.TextMuted, "{cur} {max} {def} in full, {curk} {maxk} {defk} abbreviated, {pct} percentage.");
                ImGui.TextColored(Theme.TextMuted, $"def is the missing {name}.");
            }

            var percentDecimals = format.PercentDecimals;
            if (DecimalsCombo("Percentage decimals", ref percentDecimals, new[] { "0 (87%)", "1 (87.3%)", "2 (87.34%)" }))
            {
                SetPercentDecimals(format, percentDecimals);
                plugin.RequestSave();
            }

            var abbreviationDecimals = format.AbbreviationDecimals;
            if (DecimalsCombo($"{name} decimals", ref abbreviationDecimals, new[] { "0 (738K)", "1 (738.2K)", "2 (738.24K)" }))
            {
                SetAbbreviationDecimals(format, abbreviationDecimals);
                plugin.RequestSave();
            }

            ImGui.Spacing();

            if (TextControls(text))
                plugin.RequestSave();

            ImGui.Spacing();
            ImGui.TextColored(Theme.TextMuted, $"Now it reads: {UnitTextFormatter.FormatValue(format, current, max)}");
        }
    }

    // The two kinds of settings (a frame and the MP text) keep the same properties; the editor writes them through these.
    private static void SetPreset(IValueTextFormat f, HpTextPreset v) { if (f is HudBarSettings u) u.HpPreset = v; else if (f is MpTextSettings m) m.HpPreset = v; }
    private static void SetTemplate(IValueTextFormat f, string v) { if (f is HudBarSettings u) u.CustomTemplate = v; else if (f is MpTextSettings m) m.CustomTemplate = v; }
    private static void SetPercentDecimals(IValueTextFormat f, int v) { if (f is HudBarSettings u) u.PercentDecimals = v; else if (f is MpTextSettings m) m.PercentDecimals = v; }
    private static void SetAbbreviationDecimals(IValueTextFormat f, int v) { if (f is HudBarSettings u) u.AbbreviationDecimals = v; else if (f is MpTextSettings m) m.AbbreviationDecimals = v; }

    // ---------------------------------------------------------------- HP bar and MP bar of the player

    // The MP bar tab: one continuous page, no cards, like the HP bar tab.
    private void DrawPlayerMpBar(HudBarSettings settings)
    {
        var player = plugin.GameData.Current.Player;

        var boxLayout = plugin.HudBarSystem.MpElement.Layout;

        var boxWidth = boxLayout.Width;
        if (NahjaUI.Core.Ui.CommitInput.Int("Width (px)", ref boxWidth, 1, 10))
        {
            boxLayout.Width = Math.Clamp(boxWidth, 1, 4000);
            plugin.RequestSave();
        }

        var boxHeight = boxLayout.Height;
        if (NahjaUI.Core.Ui.CommitInput.Int("Height (px)", ref boxHeight, 1, 10))
        {
            boxLayout.Height = Math.Clamp(boxHeight, 1, 1000);
            plugin.RequestSave();
        }

        ImGui.Spacing();

        if (DrawJobsMenu("mp", "MP Bar", settings.IsMpOn, settings.SetMpOn, showCount: false))
            plugin.RequestSave();

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.PushID("mp_text");
        DrawValueTextBody("MP", settings.MpText, settings.MpText.Text, player?.Mp ?? 8400u, player?.MaxMp ?? 12000u);
        ImGui.PopID();
    }

    // A color of the Appearance page, or its own when "Custom color" is on. Turning it on starts from the color in use, so nothing jumps.
    // Returns true when something changed (the caller saves).
    internal static bool SharedColor(string id, string label, bool custom, Vector4 effective, bool alpha, Action<bool> setCustom, Action<Vector4> setColor, Vector4? original = null, string? tip = null)
    {
        var changed = false;
        var on = custom;
        if (ImGui.Checkbox($"Custom {label.ToLowerInvariant()}##cc_{id}", ref on))
        {
            if (on)
                setColor(effective);

            setCustom(on);
            changed = true;
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(tip ?? "Off: it uses the color of the Appearance page, the same one for the whole interface.");

        if (!custom)
            return changed;

        var value = effective;
        ImGui.Indent();
        if (Widgets.ColorSetting($"{label}##{id}", ref value, original, alpha))
        {
            setColor(value);
            changed = true;
        }

        ImGui.Unindent();
        return changed;
    }

    // The background and the border of a bar: the colors of Appearance, or its own when "Custom" is on. Returns true when something changed.
    internal static bool BackgroundAndBorder(string id, string backgroundLabel, string borderLabel,
        bool customBackground, Vector4 background, Action<bool> setCustomBackground, Action<Vector4> setBackground,
        bool customBorder, Vector4 border, Action<bool> setCustomBorder, Action<Vector4> setBorder)
    {
        var changed = SharedColor($"{id}_bg", backgroundLabel, customBackground, background, true, setCustomBackground, setBackground);
        changed |= SharedColor($"{id}_bd", borderLabel, customBorder, border, false, setCustomBorder, setBorder);
        return changed;
    }

    // How many jobs have the bar on, and a button that opens the menu to choose them (the same menu as the trackers).
    private bool DrawJobsMenu(string key, string name, Func<uint, bool> isOn, Action<uint, bool> setOn, string? note = null, bool showCount = true)
    {
        var total = 0;
        var on = 0;
        foreach (var (_, jobs) in RolesWithBeastmaster())
        {
            foreach (var jobId in jobs)
            {
                total++;
                if (isOn(jobId))
                    on++;
            }
        }

        if (showCount)
            ImGui.TextColored(Theme.TextMuted, on == total ? $"The {name} shows on every job." : $"The {name} shows on {on} of {total} jobs.");

        if (note is not null)
            ImGui.TextColored(Theme.TextMuted, note);

        var changed = false;
        var popupId = $"##jobs_popup_{key}";

        if (ImGui.Button($"Choose jobs...##{key}"))
            ImGui.OpenPopup(popupId);

        if (ImGui.BeginPopup(popupId))
        {
            changed = DrawJobToggles(key, isOn, setOn);
            ImGui.EndPopup();
        }

        return changed;
    }

    // One checkbox per job, by role. All / None for each role.
    private bool DrawJobToggles(string key, Func<uint, bool> isOn, Action<uint, bool> setOn)
    {
        var changed = false;

        foreach (var (role, jobs) in RolesWithBeastmaster())
        {
            ImGui.TextColored(Theme.TextMuted, role);
            ImGui.SameLine();

            if (ImGui.SmallButton($"All##{key}_all_{role}"))
            {
                foreach (var jobId in jobs)
                    setOn(jobId, true);

                changed = true;
            }

            ImGui.SameLine();
            if (ImGui.SmallButton($"None##{key}_none_{role}"))
            {
                foreach (var jobId in jobs)
                    setOn(jobId, false);

                changed = true;
            }

            foreach (var jobId in jobs)
            {
                var on = isOn(jobId);
                if (ImGui.Checkbox($"{GameNames.JobAbbreviation(jobId)}##{key}_job_{jobId}", ref on))
                {
                    setOn(jobId, on);
                    changed = true;
                }

                ImGui.SameLine();
            }

            ImGui.NewLine();
            ImGui.Spacing();
        }

        return changed;
    }

    // A drop-down list with a few numbers (0, 1, 2 decimals), each with an example. The value is the position in the list.
    private static bool DecimalsCombo(string label, ref int value, string[] options)
    {
        var changed = false;
        var current = Math.Clamp(value, 0, options.Length - 1);

        if (ImGui.BeginCombo(label, options[current], ImGuiComboFlags.None))
        {
            for (var i = 0; i < options.Length; i++)
            {
                if (ImGui.Selectable(options[i], i == current))
                {
                    value = i;
                    changed = true;
                }
            }

            ImGui.EndCombo();
        }

        return changed;
    }

    // ---------------------------------------------------------------- helpers

    // The time left or the stack count of a status icon, with the same controls and the same order as every other text:
    // position, the two offsets, size, font and color. Returns true when something changed.
    internal static bool StatusTextControls(NahjaUI.Modules.PartyListBar.StatusRowSettings row, bool time)
    {
        var changed = false;
        var name = time ? "Time" : "Stack";

        var anchor = time ? row.TimerAnchor : row.StacksAnchor;
        if (EnumCombo($"{name} position", ref anchor, point => point.Label()))
        {
            if (time) row.TimerAnchor = anchor; else row.StacksAnchor = anchor;
            changed = true;
        }

        var x = time ? row.TimerOffsetX : row.StacksOffsetX;
        if (NahjaUI.Core.Ui.CommitInput.Int($"{name} offset X (px)", ref x, 1, 5))
        {
            if (time) row.TimerOffsetX = x; else row.StacksOffsetX = x;
            changed = true;
        }

        // Up is plus (the saved value counts downwards, so the sign is turned here).
        var y = -(time ? row.TimerOffsetY : row.StacksOffsetY);
        if (NahjaUI.Core.Ui.CommitInput.Int($"{name} offset Y (px)", ref y, 1, 5))
        {
            if (time) row.TimerOffsetY = -y; else row.StacksOffsetY = -y;
            changed = true;
        }

        var size = time ? row.TimerSize : (row.StackTextSize > 0 ? row.StackTextSize : 8);
        if (SizeCombo($"{name} size (px)", ref size))
        {
            if (time) row.TimerSize = size; else row.StackTextSize = size;
            changed = true;
        }

        return changed;
    }

    // The point of the bar, the two offsets, the size, the font and the colour of one text.
    // defaultColor: the color the text starts with when it has its own one (it gets a reset button back to it).
    internal static bool TextControls(FrameTextSettings text, Vector4? defaultColor = null, bool withPlace = true)
    {
        var changed = false;

        if (withPlace)
        {
            var anchor = text.Anchor;
            if (EnumCombo("Position", ref anchor, point => point.Label()))
            {
                text.Anchor = anchor;
                changed = true;
            }

            var x = text.OffsetX;
            if (NahjaUI.Core.Ui.CommitInput.Int("Offset X (px)", ref x, 1, 5))
            {
                text.OffsetX = x;
                changed = true;
            }

            var y = -text.OffsetY;
            if (NahjaUI.Core.Ui.CommitInput.Int("Offset Y (px)", ref y, 1, 5))
            {
                text.OffsetY = -y;
                changed = true;
            }
        }

        var textSize = text.TextSize;
        if (SizeCombo("Text size (px)", ref textSize))
        {
            text.TextSize = textSize;
            changed = true;
        }

        if (SharedColor("text", "Text color", text.CustomColor, text.Color, false, on => text.CustomColor = on, c => text.Color = c, defaultColor))
            changed = true;

        return changed;
    }

    private static string HpColorModeLabel(HpColorMode mode) => mode switch
    {
        HpColorMode.Fixed => "One fixed color",
        HpColorMode.Role => "The color of the role (tank, healer, damage)",
        _ => mode.ToString()
    };


    private static string NameFormatLabel(NameFormat format) => format switch
    {
        NameFormat.Full => "Full name (Nahja Stark)",
        NameFormat.FirstName => "First name only (Nahja)",
        NameFormat.LastName => "Last name only (Stark)",
        NameFormat.FirstInitialLastName => "First initial and last name (N. Stark)",
        NameFormat.FirstNameLastInitial => "First name and last initial (Nahja S.)",
        NameFormat.Initials => "Initials (N. S.)",
        _ => format.ToString()
    };

    private static string HpPresetLabel(HpTextPreset preset, string name) => preset switch
    {
        HpTextPreset.CurrentAndPercent => $"{name} abbreviated and percentage (738K | 100%)",
        HpTextPreset.CurrentFullAndPercent => $"{name} in full and percentage (738,000 | 100%)",
        HpTextPreset.Current => $"{name} abbreviated (738K)",
        HpTextPreset.CurrentFull => $"{name} in full (738,000)",
        HpTextPreset.Percent => "Percentage only (100%)",
        HpTextPreset.CurrentAndMax => $"{name} and maximum (738K / 738K)",
        HpTextPreset.Deficit => $"Missing {name} (-12K)",
        HpTextPreset.Custom => "Custom template",
        _ => preset.ToString()
    };

    // A drop-down list for any enum. Returns true when the user picked a different value.
    internal static bool EnumCombo<T>(string label, ref T value, Func<T, string> labeler, IReadOnlyList<T>? options = null) where T : struct, Enum
    {
        var changed = false;

        if (ImGui.BeginCombo(label, labeler(value), ImGuiComboFlags.None))
        {
            foreach (var option in options ?? Enum.GetValues<T>())
            {
                if (ImGui.Selectable(labeler(option), EqualityComparer<T>.Default.Equals(option, value)))
                {
                    value = option;
                    changed = true;
                }
            }

            ImGui.EndCombo();
        }

        return changed;
    }
}
