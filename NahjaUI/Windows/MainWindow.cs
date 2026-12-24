using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Lumina.Excel.Sheets;
using NahjaUI.Core;
using NahjaUI.Core.Layout;
using NahjaUI.Core.Profiles;
using NahjaUI.Core.Ui;
using NahjaUI.Game;

namespace NahjaUI.Windows;

public class MainWindow : Window, IDisposable
{

    private static readonly string[] Pages = { "General", "Jobs", "Frames", "Status effects", "Nameplates", "Enmity list", "Minimap", "Damage meter", "Others", "Filters", "Tooltip", "Appearance", "Layout", "Profiles" };

    /// <summary>The "Debug" page is hidden: "/nui debug" shows it until the game is closed (never saved).</summary>
    internal static bool ShowDebugPage { get; set; }

    private readonly DebugPage debugPage = new();

    private readonly Plugin plugin;
    private readonly ProfilesPage profilesPage;
    private ThemeScope? themeScope;

    // Set by the Appearance page: put the window back in the centre of the screen on the next frame.
    private bool centerRequested;
    private bool sizeResetPending;
    // Wide enough for the two columns of the Trackers page (list and editor): the page needs 720 px (times the UI scale) for its
    // content plus the sidebar and margins. Dalamud multiplies the size of a window by the UI scale itself, so it is NOT scaled here.
    private static readonly Vector2 DefaultSize = new(1040f, 680f);

    // Where the window must appear when it is opened from the small bar (its top right corner), and the corner as of the last frame.
    private Vector2 wantedTopRight;
    private int placeFrames;
    private Vector2 lastSize;

    public MainWindow(Plugin plugin)
        // No title bar of the game's window system: the window draws its own (icon, name, arrow and cross), see DrawTitleBar.
        // It is moved by that bar, so the window itself cannot be dragged from anywhere else.
        : base("NahjaUI###NahjaUIMainWindow", ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoMove)
    {
        this.plugin = plugin;
        profilesPage = new ProfilesPage(plugin);

        ShowCloseButton = false;
        AllowPinning = false;
        AllowClickthrough = false;

        Size = DefaultSize;
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(640, 420),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue)
        };
    }

    public void Dispose() { }

    /// <summary>The top right corner of the window, in screen pixels, as of the last frame.</summary>
    public Vector2 TopRight { get; private set; }

    /// <summary>Opens the window with its top right corner at the given point (it is kept inside the screen).</summary>
    public void ShowAt(Vector2 topRight)
    {
        wantedTopRight = topRight;
        placeFrames = 3;
        IsOpen = true;
    }

    // The theme must be pushed before the window begins and popped after it ends.
    public override void PreDraw()
    {
        themeScope?.Dispose();
        themeScope = new ThemeScope(plugin.Configuration);

        // The first time (no saved position) and when asked: the window goes to the centre of the screen.
        var mainViewport = ImGui.GetMainViewport();
        var viewportCenter = mainViewport.Pos + mainViewport.Size / 2f;
        // A saved size that does not fit on the screen (another monitor, another UI scale, an old bug) would leave the window
        // impossible to move or close: it is reset by itself to the natural size, in the centre.
        if (lastSize.X > mainViewport.Size.X || lastSize.Y > mainViewport.Size.Y)
        {
            lastSize = Vector2.Zero;
            centerRequested = true;
        }

        if (centerRequested)
        {
            // Reset: back to the centre of the screen and to the natural size.
            centerRequested = false;
            sizeResetPending = true;
            Size = DefaultSize;
            SizeCondition = ImGuiCond.Always;
            ImGui.SetNextWindowPos(viewportCenter, ImGuiCond.Always, new Vector2(0.5f, 0.5f));
        }
        else
        {
            if (sizeResetPending)
            {
                // The size was forced for one frame; from now on the user can resize it again.
                sizeResetPending = false;
                SizeCondition = ImGuiCond.FirstUseEver;
            }

            ImGui.SetNextWindowPos(viewportCenter, ImGuiCond.FirstUseEver, new Vector2(0.5f, 0.5f));
        }

        // Coming back from the small bar: the window opens where the bar was.
        if (placeFrames > 0 && lastSize.X > 0f)
        {
            placeFrames--;

            var viewport = ImGui.GetMainViewport();
            var maxX = Math.Max(viewport.Pos.X, viewport.Pos.X + viewport.Size.X - lastSize.X);
            var maxY = Math.Max(viewport.Pos.Y, viewport.Pos.Y + viewport.Size.Y - lastSize.Y);

            var x = Math.Clamp(wantedTopRight.X - lastSize.X, viewport.Pos.X, maxX);
            var y = Math.Clamp(wantedTopRight.Y, viewport.Pos.Y, maxY);

            ImGui.SetNextWindowPos(new Vector2(MathF.Round(x), MathF.Round(y)), ImGuiCond.Always);
        }
    }

    public override void PostDraw()
    {
        themeScope?.Dispose();
        themeScope = null;
    }

    public override void OnClose()
    {
        plugin.SaveNow();
    }

    public override void Draw()
    {
        // The pages "Trackers" and "Job gauges" were joined into "Jobs": a window left on one of them opens on the new page.
        if (plugin.Configuration.SelectedPage is "Trackers" or "Job gauges")
            plugin.Configuration.SelectedPage = "Jobs";

        // The progress bars went inside the tabs of the frames, and "HUD bars" is now called "Frames".
        if (plugin.Configuration.SelectedPage is "Progress bars" or "HUD bars")
            plugin.Configuration.SelectedPage = "Frames";

        var scale = ImGuiHelpers.GlobalScale;

        // Remember where the window is, for the small bar to appear in the same corner.
        var windowPos = ImGui.GetWindowPos();
        lastSize = ImGui.GetWindowSize();
        TopRight = new Vector2(windowPos.X + lastSize.X, windowPos.Y);

        // The animated background and the title bar are one panel with a margin of the plain window (dark) at the left, at the right and at the
        // bottom, but none at the top: the title bar is stuck to the top edge. The margin at the bottom is where the corner that resizes the window
        // is; the game draws that corner before this code runs, so a background over it would hide it. The rounding is the one of Appearance.
        var margin = MathF.Round(12f * scale);
        var rounding = MathF.Round(Math.Max(1, GlobalColors.Current.Rounding) * scale);
        var innerPos = windowPos + new Vector2(margin, 0f);
        var innerWidth = lastSize.X - 2f * margin;

        // The animated background starts right under the title bar (which rounds its top corners) and has square corners.
        var titleBarHeight = TitleBarHeight(scale);
        AnimatedBackground.Draw(
            ImGui.GetWindowDrawList(),
            innerPos + new Vector2(0f, titleBarHeight),
            windowPos + lastSize - new Vector2(margin, margin),
            0f,
            ImDrawFlags.None,
            plugin.Configuration.AnimatedBackground,
            0.75f);

        // The title bar: icon and name at the left, arrow (minimize) and cross (close) at the right. It is also the handle to move the window.
        var titleHeight = DrawTitleBar(scale, innerPos, innerWidth, rounding);
        if (titleHeight < 0f)
            return;

        // The content starts under the title bar, inside the panel, with the same margin as at the left and at the bottom.
        ImGui.SetCursorPos(new Vector2(margin + ImGui.GetStyle().WindowPadding.X, titleHeight + ImGui.GetStyle().WindowPadding.Y));

        // Padding of buttons and fields goes here, not in PreDraw, so the title bar buttons do not overlap.
        using var contentStyle = new ContentStyleScope();

        // The sidebar and the content end above the bottom margin, with the same space the window has everywhere else.
        var bottomRoom = -margin;

        using (ImRaii.PushColor(ImGuiCol.ChildBg, Theme.WithAlpha(Theme.Sidebar, 0.62f)))
        using (var sidebar = ImRaii.Child("##nui_sidebar", new Vector2(200f * scale, bottomRoom), false))
        {
            if (sidebar.Success)
                DrawSidebar(scale);
        }

        ImGui.SameLine();

        // The pages with tabs do not scroll as a whole: each tab scrolls its own body, so the tabs stay in place.
        var tabbedPage = plugin.Configuration.SelectedPage is "Frames" or "Nameplates" or "Status effects" or "Enmity list" or "Minimap" or "Damage meter" or "Others" or "Layout";
        var contentFlags = tabbedPage ? ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse : ImGuiWindowFlags.None;

        // See-through: the animated background shows between the cards.
        using (ImRaii.PushColor(ImGuiCol.ChildBg, Vector4.Zero))
        using (var content = ImRaii.Child("##nui_content", new Vector2(-margin, bottomRoom), false, contentFlags))
        {
            if (content.Success)
                DrawContent(scale);
        }

        DragFromBackground(scale);
    }

    private bool draggingFromBackground;

    // The window also moves when it is dragged from any place that does nothing: not a button, a field, a slider, a checkbox, a scroll bar or
    // the corner that resizes it (everything the mouse can act on counts as "an item" for ImGui). The drag starts with the click and goes on
    // until the button is let go.
    private void DragFromBackground(float scale)
    {
        if (draggingFromBackground)
        {
            if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                draggingFromBackground = false;
                return;
            }

            var delta = ImGui.GetIO().MouseDelta;
            if (delta != Vector2.Zero)
            {
                // Never lose the window: at least a part of it always stays on the screen (the same as when it is moved by the title bar).
                var viewport = ImGui.GetMainViewport();
                var size = ImGui.GetWindowSize();
                var wanted = ImGui.GetWindowPos() + delta;
                var x = Math.Clamp(wanted.X, viewport.Pos.X - size.X + 80f * scale, viewport.Pos.X + viewport.Size.X - 80f * scale);
                var y = Math.Clamp(wanted.Y, viewport.Pos.Y, viewport.Pos.Y + viewport.Size.Y - TitleBarHeight(scale));
                ImGui.SetWindowPos(new Vector2(MathF.Round(x), MathF.Round(y)));
            }

            return;
        }

        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left)
            && ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows)
            && !ImGui.IsAnyItemHovered()
            && !ImGui.IsAnyItemActive()
            && !Widgets.ClickTaken)
            draggingFromBackground = true;
    }

    private static float TitleBarHeight(float scale)
        => MathF.Round(MathF.Max(34f * scale, ImGui.GetTextLineHeight() + 14f * scale));

    // Draws the title bar and handles it. Returns its height, or -1 when the window was minimized (nothing else must be drawn).
    private float DrawTitleBar(float scale, Vector2 windowPos, float width, float rounding)
    {
        var drawList = ImGui.GetWindowDrawList();
        var height = TitleBarHeight(scale);

        drawList.AddRectFilled(windowPos, windowPos + new Vector2(width, height), ImGui.GetColorU32(Theme.Sidebar), rounding, ImDrawFlags.RoundCornersTop);

        var padding = MathF.Round(12f * scale);
        var gap = MathF.Round(4f * scale);
        var button = TitleButtons.Size;
        var centerY = windowPos.Y + height / 2f;

        // The two buttons at the right.
        var closePos = new Vector2(MathF.Round(windowPos.X + width - padding - button), MathF.Round(centerY - button / 2f));
        var minimizePos = new Vector2(closePos.X - gap - button, closePos.Y);

        // The icon and the name at the left.
        var markSize = MathF.Round(22f * scale);
        var markPos = new Vector2(MathF.Round(windowPos.X + padding), MathF.Round(centerY - markSize / 2f));
        NahjaMark.Draw(drawList, markPos, markSize);

        var textPos = new Vector2(MathF.Round(markPos.X + markSize + 8f * scale), MathF.Round(centerY - ImGui.GetTextLineHeight() / 2f));
        drawList.AddText(textPos, ImGui.GetColorU32(Theme.Text), "NahjaUI");

        // The rest of the bar moves the window; a double click minimizes it.
        ImGui.SetCursorScreenPos(windowPos + new Vector2(1f, 1f));
        ImGui.InvisibleButton("##nui_title_drag", new Vector2(minimizePos.X - gap - windowPos.X, height - 2f));

        if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
        {
            plugin.MinimizeMainWindow();
            return -1f;
        }

        // Right click on the bar: the same "centre the window" as the Appearance page.
        if (ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
            ImGui.OpenPopup("##nui_title_menu");

        if (ImGui.BeginPopup("##nui_title_menu"))
        {
            if (ImGui.Selectable("Reset window"))
                centerRequested = true;

            ImGui.EndPopup();
        }

        if (ImGui.IsItemActive())
        {
            var delta = ImGui.GetIO().MouseDelta;
            if (delta != Vector2.Zero)
            {
                // Never lose the bar: at least a part of it always stays on the screen.
                var viewport = ImGui.GetMainViewport();
                var size = ImGui.GetWindowSize();
                var wanted = ImGui.GetWindowPos() + delta;
                var x = Math.Clamp(wanted.X, viewport.Pos.X - size.X + 80f * scale, viewport.Pos.X + viewport.Size.X - 80f * scale);
                var y = Math.Clamp(wanted.Y, viewport.Pos.Y, viewport.Pos.Y + viewport.Size.Y - height);
                ImGui.SetWindowPos(new Vector2(MathF.Round(x), MathF.Round(y)));
            }
        }

        if (TitleButtons.Draw("##nui_title_minimize", minimizePos, TitleButtons.Glyph.Arrow, "Minimize to a small bar"))
        {
            plugin.MinimizeMainWindow();
            return -1f;
        }

        if (TitleButtons.Draw("##nui_title_close", closePos, TitleButtons.Glyph.Close, "Close"))
            IsOpen = false;

        return height;
    }

    // ---------------------------------------------------------------- sidebar

    private void DrawSidebar(float scale)
    {
        ImGui.Dummy(new Vector2(0f, 10f * scale));

        ImGui.Indent(10f * scale);
        foreach (var page in ShowDebugPage ? Pages.Append("Debug") : Pages)
        {
            if (SidebarItem(page, plugin.Configuration.SelectedPage == page, scale))
            {
                plugin.Configuration.SelectedPage = page;
                plugin.RequestSave();
            }
        }
        ImGui.Unindent(10f * scale);
    }

    // One sidebar entry with a rounded highlight. Returns true when it was clicked.
    private static bool SidebarItem(string label, bool selected, float scale)
    {
        var width = ImGui.GetContentRegionAvail().X - 10f * scale;
        var height = 34f * scale;
        var pos = ImGui.GetCursorScreenPos();

        ImGui.InvisibleButton($"##nav_{label}", new Vector2(width, height));
        var hovered = ImGui.IsItemHovered();
        var clicked = ImGui.IsItemClicked();

        var drawList = ImGui.GetWindowDrawList();

        if (selected || hovered)
        {
            var fill = Theme.WithAlpha(Theme.Accent, selected ? 0.28f : 0.14f);
            drawList.AddRectFilled(pos, pos + new Vector2(width, height), ImGui.GetColorU32(fill), 8f * scale);
        }

        if (selected)
        {
            // Thin accent bar on the left edge.
            drawList.AddRectFilled(
                pos + new Vector2(0f, 8f * scale),
                pos + new Vector2(3f * scale, height - 8f * scale),
                ImGui.GetColorU32(Theme.Accent),
                2f * scale);
        }

        var textPos = new Vector2(pos.X + 16f * scale, pos.Y + (height - ImGui.GetTextLineHeight()) / 2f);
        drawList.AddText(textPos, ImGui.GetColorU32(selected ? Theme.Text : Theme.TextMuted), label);

        return clicked;
    }

    // ---------------------------------------------------------------- content

    private void DrawContent(float scale)
    {
        ImGui.Dummy(new Vector2(0f, 6f * scale));
        ImGui.Indent(16f * scale);

        var page = plugin.Configuration.SelectedPage;

        switch (page)
        {
            case "Frames":
                plugin.HudBarEditorPage.Draw();
                break;
            case "Status effects":
                plugin.StatusEffectsEditorPage.Draw();
                break;
            case "Filters":
                plugin.FiltersEditorPage.Draw();
                break;
            case "Nameplates":
                plugin.NamePlateEditorPage.Draw();
                break;
            case "Enmity list":
                plugin.EnmityListEditorPage.Draw();
                break;
            case "Minimap":
                plugin.MinimapSystem.DrawPage();
                break;
            case "Damage meter":
                plugin.DamageMeterEditorPage.Draw();
                break;
            case "Tooltip":
                plugin.TooltipEditorPage.Draw();
                break;
            case "Jobs":
                plugin.JobsEditorPage.Draw();
                break;
            case "Others":
                if (ImGui.BeginTabBar("##others_tabs"))
                {
                    if (ImGui.BeginTabItem("Limit Break"))
                    {
                        using (Widgets.TabBody("##others_body_lb"))
                            plugin.JobGaugeEditorPage.DrawLimitBreakPage();

                        ImGui.EndTabItem();
                    }

                    if (ImGui.BeginTabItem("Mouse"))
                    {
                        using (Widgets.TabBody("##others_body_mouse"))
                            DrawMouse();

                        ImGui.EndTabItem();
                    }

                    if (ImGui.BeginTabItem("Duty actions"))
                    {
                        using (Widgets.TabBody("##others_body_duty"))
                            plugin.DutyActionsSystem.DrawSettings();

                        ImGui.EndTabItem();
                    }

                    if (ImGui.BeginTabItem("Duty list"))
                    {
                        using (Widgets.TabBody("##others_body_dutylist"))
                            plugin.DutyListSystem.DrawSettings();

                        ImGui.EndTabItem();
                    }

                    ImGui.EndTabBar();
                }

                break;
            case "Appearance":
                DrawAppearance();
                break;
            case "Profiles":
                profilesPage.Draw();
                break;
            case "Debug":
                debugPage.Draw();
                break;
            case "Layout":
                DrawLayout();
                break;
            default:
                DrawGeneral();
                break;
        }

        ImGui.Unindent(16f * scale);
    }

    private static string PageSubtitle(string page) => page switch
    {
        "Frames" => "Player, target, focus and party list: HP, MP, names, status icons and progress bars",
        "Status effects" => "Your own enhancements and enfeeblements, as two separate groups of icons",
        "Filters" => "Named lists of statuses, reused by icon rows, nameplates and trackers",
        "Nameplates" => "Bars and names over enemies and players, with progress bars and status icons",
        "Enmity list" => "The enemies fighting you: HP, enmity, progress bars and status icons",
        "Minimap" => "The game's minimap with a clean frame: coordinates, weather, zone and compass",
        "Damage meter" => "The damage of the fight, read from IINACT: a header and one bar per player",
        "Tooltip" => "The box that describes an enhancement or enfeeblement when you hover over its icon",
        "Jobs" => "Gauges, auras and trackers of each job",
        "Others" => "Limit Break, the mouse, duty actions and other special bars",
        "Appearance" => "General settings of the interface",
        "Profiles" => "Export, import and back up your settings",
        "Layout" => "Position and size of every element",
        "Debug" => "The icon and the text of any enhancement, enfeeblement or ability",
        _ => "Overview and status"
    };

    // One plain screen, no cards (nothing to fold): the welcome, how to get started and the commands.
    private void DrawGeneral()
    {
        ImGui.TextColored(Theme.Accent, "NahjaUI");
        ImGui.TextColored(Theme.TextMuted, $"Version {typeof(Plugin).Assembly.GetName().Version}  -  early development build");
        ImGui.Spacing();
        ImGui.TextWrapped("A modular, minimal interface for FINAL FANTASY XIV.");

        ImGui.Spacing();
        ImGui.Spacing();
        Widgets.SectionLabel("Getting started");

        ImGui.TextColored(Theme.Accent, "1");
        ImGui.SameLine();
        ImGui.TextWrapped("Browse each of the options and turn on the ones you want to use.");

        ImGui.TextColored(Theme.Accent, "2");
        ImGui.SameLine();
        ImGui.TextWrapped("Set the options to your liking.");

        ImGui.TextColored(Theme.Accent, "3");
        ImGui.SameLine();
        ImGui.TextWrapped("Place each element wherever you want.");

        ImGui.Spacing();
        if (ImGui.Button("Start unlock mode"))
            plugin.Layout.UnlockMode = true;

        ImGui.SameLine();
        ImGui.TextColored(Theme.TextMuted, "or type /nui unlock");

        ImGui.Spacing();
        if (ImGui.Button("Run the setup again"))
            plugin.OpenSetup();

        ImGui.SameLine();
        ImGui.TextColored(Theme.TextMuted, "or type /nui setup");

        ImGui.Spacing();
        ImGui.TextColored(Theme.Accent, "4");
        ImGui.SameLine();
        ImGui.TextWrapped("Back up and share your setup on the Profiles page.");

        ImGui.Spacing();
        ImGui.Spacing();
        Widgets.SectionLabel("Commands");
        ImGui.TextColored(Theme.Accent, "/nui");
        ImGui.SameLine();
        ImGui.TextColored(Theme.TextMuted, "Open or close this window.");
        ImGui.TextColored(Theme.Accent, "/nui unlock");
        ImGui.SameLine();
        ImGui.TextColored(Theme.TextMuted, "Start or stop unlock mode, to move elements.");
        ImGui.TextColored(Theme.Accent, "/nui setup");
        ImGui.SameLine();
        ImGui.TextColored(Theme.TextMuted, "Run the setup again.");
    }

    // The mouse tab of Others: what the mouse does over the frames (mouseover actions) and the rings around the cursor.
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

    // The page has four tabs: the window itself, the colors, the shape of bars and icons, and how the interface behaves.
    private void DrawAppearance()
    {
        if (!ImGui.BeginTabBar("##appearance_tabs"))
            return;

        if (ImGui.BeginTabItem("Window"))
        {
            using (Widgets.TabBody("##appearance_body_window"))
                DrawAppearanceWindow();

            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Colors"))
        {
            using (Widgets.TabBody("##appearance_body_colors"))
                DrawAppearanceColors();

            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Shape"))
        {
            using (Widgets.TabBody("##appearance_body_shape"))
                DrawAppearanceShape();

            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Behavior"))
        {
            using (Widgets.TabBody("##appearance_body_behavior"))
                DrawAppearanceBehavior();

            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    // A muted explanation under a setting, wrapped to the width of the card so it is never cut.
    private static void Hint(string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.TextMuted);
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
    }

    // The window itself and the privacy of names.
    private void DrawAppearanceWindow()
    {
        var config = plugin.Configuration;

        Widgets.Card("##card_theme", 10, () =>
        {
            if (ImGui.BeginCombo("Menu text size (px)", $"{config.MenuTextSize} px"))
            {
                foreach (var size in OverlayFonts.MenuTextSizes)
                {
                    if (ImGui.Selectable($"{size} px", size == config.MenuTextSize))
                    {
                        config.MenuTextSize = size;
                        plugin.RequestSave();
                    }
                }

                ImGui.EndCombo();
            }

            var inBar = config.ShowInServerBar;
            if (ImGui.Checkbox("Show NahjaUI in the server info bar", ref inBar))
            {
                config.ShowInServerBar = inBar;
                plugin.ServerInfoBar.UpdateShown();
                plugin.RequestSave();
            }

            Hint("The entry at the top right: click it to open the window, right click for unlock mode. /nui works either way.");

            var animated = config.AnimatedBackground;
            if (ImGui.Checkbox("Animated background", ref animated))
            {
                config.AnimatedBackground = animated;
                plugin.RequestSave();
            }

            ImGui.Spacing();
            if (ImGui.Button("Reset window"))
                centerRequested = true;
        });

        Widgets.Card("##card_streamer", 7, () =>
        {
            Widgets.SectionLabel("Streamer mode");

            var streamer = config.StreamerMode;
            if (ImGui.Checkbox("Streamer mode", ref streamer))
            {
                config.StreamerMode = streamer;
                plugin.RequestSave();
            }

            ImGui.SameLine();
            if (ImGui.Button("Change names"))
            {
                config.StreamerSeed = Random.Shared.Next(1, int.MaxValue);
                plugin.RequestSave();
            }

            Hint("The names of player characters are replaced by names of Final Fantasy characters in everything NahjaUI draws. \"Change names\" gives everyone a different invented name, yours included. The game's own windows (chat, its own lists) are not changed.");
        });
    }

    // The colors that every part of the interface uses unless it has its own ("Custom color").
    private void DrawAppearanceColors()
    {
        var config = plugin.Configuration;
        var colors = config.Colors;

        void Pick(string label, Vector4 current, Vector4 original, bool alpha, Action<Vector4> apply)
        {
            var value = current;
            if (Widgets.ColorSetting(label, ref value, original, alpha))
            {
                apply(value);
                plugin.RequestSave();
            }
        }

        Widgets.Card("##card_shared_colors", 15, () =>
        {
            Widgets.SectionLabel("Shared style of the interface");
            Hint("Used everywhere. A bar, a text or a gauge can have its own with \"Custom color\". Click a color to change it: its window has a Reset button.");

            Pick("Background color", colors.Background, Theme.BarBackground, true, c => colors.Background = c);
            Pick("Border color", colors.Border, Theme.BarBorder, false, c => colors.Border = c);
            Pick("Cleanse border color (Esuna)", colors.DispelBorder, GlobalColors.DefaultDispelBorder, false, c => colors.DispelBorder = c);
            Pick("Text color", colors.Text, GlobalColors.DefaultText, false, c => colors.Text = c);
            Pick("Timer text color", colors.TimerText, GlobalColors.DefaultText, false, c => colors.TimerText = c);
            Pick("Stacks text color", colors.StacksText, GlobalColors.DefaultText, false, c => colors.StacksText = c);
            Pick("Level text color", colors.LevelText, GlobalColors.DefaultLevelText, false, c => colors.LevelText = c);
            Pick("Shield color", colors.Shield, GlobalColors.DefaultShield, false, c => colors.Shield = c);
            Pick("MP color", colors.Mp, GlobalColors.DefaultMp, false, c => colors.Mp = c);
            Pick("Target ring color", config.TargetRingColor, new Vector4(1f, 1f, 1f, 1f), false, c => config.TargetRingColor = c);
        });

        Widgets.Card("##card_unit_colors", 8, () =>
        {
            Widgets.SectionLabel("HP color by kind of unit");

            Pick("Frame HP color (role color off)", colors.FrameHp, GlobalColors.DefaultFrameHp, false, c => colors.FrameHp = c);
            Pick("Enemy HP color", colors.EnemyHp, GlobalColors.DefaultEnemyHp, false, c => colors.EnemyHp = c);
            Pick("Friendly NPC HP color", colors.FriendlyNpc, GlobalColors.DefaultFriendlyNpc, false, c => colors.FriendlyNpc = c);
            Pick("Pet / minion HP color", colors.PetMinion, GlobalColors.DefaultPetMinion, false, c => colors.PetMinion = c);
            Pick("Object color", colors.ObjectColor, GlobalColors.DefaultObject, false, c => colors.ObjectColor = c);
        });

        Widgets.Card("##card_role_colors", 11, () =>
        {
            Widgets.SectionLabel("Role colors");
            plugin.HudBarEditorPage.DrawRoleColors();
        });
    }

    // How bars, pips and icons are drawn: corners, gradient and borders.
    private void DrawAppearanceShape()
    {
        var config = plugin.Configuration;
        var colors = config.Colors;

        Widgets.Card("##card_shape", 18, () =>
        {
            Widgets.SectionLabel("Shape of bars and icons");

            var cornerRounding = colors.Rounding;
            if (ImGui.SliderInt("Corner rounding (px)", ref cornerRounding, 0, 12))
            {
                colors.Rounding = cornerRounding;
                plugin.RequestSave();
            }

            Hint("0 gives square corners. It applies to every bar, gauge, frame and icon.");

            ImGui.Spacing();
            var gradientPercent = config.BarGradientPercent;
            if (ImGui.SliderInt("Bar gradient (%)", ref gradientPercent, 0, 200))
            {
                config.BarGradientPercent = gradientPercent;
                plugin.RequestSave();
            }

            Hint("The filled part of every bar and pip goes from a slightly darker color to a slightly lighter one, with a small change of hue. 0 gives the flat color, 100 is the default and 200 is twice as strong.");

            var gradientColor = config.BarGradientColor;
            if (Widgets.ColorSetting("Gradient color##bar_gradient_color", ref gradientColor, new Vector4(1f, 1f, 1f, 1f)))
            {
                config.BarGradientColor = gradientColor;
                plugin.RequestSave();
            }

            Hint("The color the light end of the gradient goes toward. White is the default.");

            ImGui.Spacing();
            var barBorder = config.BarBorderPx;
            if (ImGui.SliderInt("Bar border (px)", ref barBorder, 0, 3))
            {
                config.BarBorderPx = barBorder;
                plugin.RequestSave();
            }

            var iconBorder = config.IconBorderPx;
            if (ImGui.SliderInt("Icon border (px)", ref iconBorder, 0, 3))
            {
                config.IconBorderPx = iconBorder;
                plugin.RequestSave();
            }

            Hint("The thickness of the border of frames, bars, gauges and nameplate bars, and the one of tracker and status icons. 1 is the default and 0 draws none. The border grows toward the inside. The text outline does not change.");
        });
    }

    // How the interface reacts to what happens in the game.
    private void DrawAppearanceBehavior()
    {
        Widgets.Card("##card_behavior", 8, () =>
        {
            plugin.HudBarEditorPage.DrawReachOption();
        });
    }

    // ---------------------------------------------------------------- layout page

    private void DrawLayout()
    {
        var layout = plugin.Layout;
        layout.MarkLayoutPageOpen();

        // The button and the slider stay pinned at the top; the rest of the page scrolls under them.
        if (Widgets.PrimaryButton("Unlock elements"))
            layout.UnlockMode = true;

        ImGui.SameLine();
        ResizeControls.Draw(plugin, "main");
        ImGui.Spacing();

        var collapse = plugin.Configuration.CollapseHiddenAnchors;
        if (ImGui.Checkbox("Close the gap when something is off or not learned yet", ref collapse))
        {
            plugin.Configuration.CollapseHiddenAnchors = collapse;
            plugin.RequestSave();
        }

        Widgets.Tip("What is anchored to a bar, a row of a gauge or a group of trackers that is switched off, or that your job does not have yet (an ability you have not learned), moves up to take its place, so nothing is left with a hole. With this off, everything stays where its saved position puts it.");
        ImGui.Spacing();

        using (Widgets.TabBody("##layout_body"))
        {
            // Alphabetical, so an element is found by its name.
            var movable = layout.Positionable.OrderBy(element => element.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            var selected = layout.SelectedElement;

            // One card (with an id that was never folded: the old "##card_elements" can be saved as folded): the list of elements folds into a drop-down and the settings of the one picked come right under it.
            Widgets.Card("##card_layout_element", 16, () =>
            {
                if (ImGui.BeginCombo("Element##layout_element", selected?.Name ?? "Select an element"))
                {
                    foreach (var element in movable)
                    {
                        if (ImGui.Selectable(element.Name + "##" + element.Id, layout.SelectedId == element.Id))
                            layout.SelectedId = element.Id;
                    }

                    ImGui.EndCombo();
                }

                if (selected is not null)
                {
                    ImGui.Spacing();
                    DrawElementEditor(selected);
                }
            });
        }
    }

    private void DrawElementEditor(LayoutElement element)
    {
        var data = element.Layout;

        // The element can be placed on the screen or on another element (the enfeeblements under the target bar, for example).
        if (AnchorControls.DrawAnchors(plugin.Layout, element))
            plugin.RequestSave();

        ImGui.Spacing();

        // The +/- buttons next to each field move by 1 px (10 px with Ctrl held).
        var x = data.OffsetX;
        if (OffsetField.Draw($"Offset X ({OffsetField.Unit})", ref x, false))
        {
            var keptY = data.OffsetY;
            LayoutManager.KeepOnScreen(element, ref x, ref keptY);
            data.OffsetX = x;
            data.OffsetY = keptY;
            plugin.RequestSave();
        }

        // Up is plus (the saved value counts downwards, so the sign is turned here).
        var y = data.OffsetY;
        if (OffsetField.Draw($"Offset Y ({OffsetField.Unit})", ref y, true))
        {
            var keptX = data.OffsetX;
            LayoutManager.KeepOnScreen(element, ref keptX, ref y);
            data.OffsetX = keptX;
            data.OffsetY = y;
            plugin.RequestSave();
        }

        ImGui.Spacing();

        // Every job shows the same position. A job with a big gauge and another without it can each have the bars where they fit.
        if (JobPositionControl.Draw(plugin.Layout, element))
            plugin.RequestSave();

        ImGui.Spacing();
        if (VisibilityControls.Draw(data))
            plugin.RequestSave();

        ImGui.Spacing();

        var locked = data.Locked;
        if (ImGui.Checkbox("Locked", ref locked))
        {
            data.Locked = locked;
            plugin.RequestSave();
        }

        if (ImGui.Button("Reset position"))
        {
            element.ResetToDefaults();
            plugin.RequestSave();
        }
    }
}
