using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using NahjaUI.Core.Layout;
using NahjaUI.Core.Ui;

namespace NahjaUI.Modules.Minimap;

/// <summary>When a text of the minimap (the coordinates, the weather, the compass) shows. It is always drawn on the map.</summary>
public enum MinimapTextMode
{
    Hidden,
    MouseOver,
    Always
}

/// <summary>What of the weather is drawn: its icon, its name or both (as one block).</summary>
public enum MinimapWeatherParts
{
    Both,
    Icon,
    Text
}

/// <summary>What the zone text says, with the names of the map window of the game (Coerthas > Coerthas Western Highlands > Twinpools): the area (the place), the zone (the map) or both, one under the other.</summary>
public enum MinimapZoneParts
{
    Area,
    Zone,
    Both
}

/// <summary>Which way a text of several lines grows from its point: the first line is at the point and the rest go down, or the last line is at the point and the rest go up.</summary>
public enum MinimapGrow
{
    Down,
    Up
}

/// <summary>Which of the three clocks of the game the time of the minimap shows.</summary>
public enum MinimapClock
{
    Eorzea,
    Local,
    Server
}

/// <summary>Which of the four points of the compass are drawn around the map.</summary>
public enum MinimapCompassMode
{
    None,
    NorthOnly,
    AllFour
}

/// <summary>A text of the minimap: when it shows, how big it is and where it goes (like every text of the plugin: one point of the map, the same point of the text, and an offset).</summary>
[Serializable]
public class MinimapLabel
{
    public MinimapTextMode Mode { get; set; } = MinimapTextMode.MouseOver;

    /// <summary>Height of the capital letters, in logical pixels.</summary>
    public int Size { get; set; } = 14;

    /// <summary>One position: a point of the map and the same point of the text, which is put there; the offsets move it (Y counts downwards).</summary>
    public AnchorPoint Anchor { get; set; } = AnchorPoint.Bottom;

    public int OffsetX { get; set; }

    public int OffsetY { get; set; } = -4;
}

/// <summary>What the user can change in the game's minimap.</summary>
[Serializable]
public class MinimapSettings
{
    /// <summary>On by default while NahjaUI is in beta, so that it gets tested.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>A square map with rounded corners: the game's round map stays as it is and NahjaUI paints the map in the four corners around it. Off keeps the round map.</summary>
    public bool Square { get; set; } = true;

    /// <summary>The zoom of the square map (the one the mouse wheel changes), kept between sessions. 0: not chosen yet, it starts at the game's.</summary>
    public float Zoom { get; set; }

    /// <summary>The coordinates of the player (never hidden: on mouse over or on the map).</summary>
    public MinimapLabel Coordinates { get; set; } = new() { Mode = MinimapTextMode.MouseOver, Size = 18, Anchor = AnchorPoint.Bottom, OffsetX = 0, OffsetY = 36 };

    /// <summary>The weather.</summary>
    public MinimapLabel Weather { get; set; } = new() { Mode = MinimapTextMode.MouseOver, Size = 18, Anchor = AnchorPoint.TopRight, OffsetX = -3, OffsetY = 3 };

    /// <summary>What of the weather is drawn.</summary>
    public MinimapWeatherParts WeatherParts { get; set; } = MinimapWeatherParts.Icon;

    /// <summary>Size of the weather icon, in logical pixels.</summary>
    public int WeatherIconSize { get; set; } = 36;

    /// <summary>The name of the area the player is in (the sub-area when there is one, like the game's own location text). Not shown by default.</summary>
    public MinimapZoneParts ZoneParts { get; set; } = MinimapZoneParts.Both;

    public MinimapLabel Zone { get; set; } = new() { Mode = MinimapTextMode.MouseOver, Size = 18, Anchor = AnchorPoint.Bottom, OffsetX = 0, OffsetY = 48 };

    /// <summary>The zone text is made of these lines (any combination): the area (the place), the zone (the map) and the world the player is on.</summary>
    public bool ZoneArea { get; set; } = true;

    public bool ZoneZone { get; set; } = true;

    public bool ZoneShowWorld { get; set; } = true;

    /// <summary>True once the old choice of <see cref="ZoneParts"/> has been turned into the two boxes above.</summary>
    public bool ZoneMigrated { get; set; }

    /// <summary>Which way the lines of the zone text grow from its point.</summary>
    public MinimapGrow ZoneGrow { get; set; } = MinimapGrow.Down;

    /// <summary>Space between the lines of the zone text, in logical pixels.</summary>
    public int ZoneLineGap { get; set; } = 6;

    /// <summary>A clock on the map (off by default).</summary>
    public bool TimeEnabled { get; set; } = true;

    public MinimapLabel Time { get; set; } = new() { Mode = MinimapTextMode.MouseOver, Size = 18, Anchor = AnchorPoint.Top, OffsetX = 0, OffsetY = -36 };

    /// <summary>Which clock: Eorzea time (ET), local time (LT) or server time (ST), the three of the game's server info bar.</summary>
    public MinimapClock TimeKind { get; set; } = MinimapClock.Eorzea;

    /// <summary>A small NahjaUI icon on the map: left click opens the window, right click turns unlock mode on or off (off by default). Its Size is the side of the icon.</summary>
    public bool ButtonEnabled { get; set; } = true;

    public MinimapLabel Button { get; set; } = new() { Mode = MinimapTextMode.MouseOver, Size = 32, Anchor = AnchorPoint.BottomLeft, OffsetX = 6, OffsetY = -6 };

    /// <summary>Which points of the compass are drawn around the map.</summary>
    public MinimapCompassMode Compass { get; set; } = MinimapCompassMode.AllFour;

    /// <summary>When the compass shows (the letters are drawn on the map).</summary>
    public MinimapTextMode CompassShow { get; set; } = MinimapTextMode.MouseOver;

    /// <summary>Height of the capital letters of the compass, in logical pixels.</summary>
    public int CompassSize { get; set; } = 18;

    /// <summary>Distance from the edge of the map to the letters, in logical pixels: negative inside the map, 0 on the edge, positive outside.</summary>
    public int CompassOffset { get; set; }

    /// <summary>The north letter in red, as the game's own minimap draws it.</summary>
    public bool CompassNorthRed { get; set; } = true;
}

/// <summary>
/// The game's minimap (the window "_NaviMap") keeps drawing the map and its markers, but everything around it is hidden: the frame, the north / south / east / west
/// letters, the zoom buttons, the weather icon and the coordinates bar. NahjaUI draws a clean frame around the map and, on mouse over, the coordinates and the weather.
/// Right before the game draws the window the pieces are made invisible for that draw only; right after, they are given back, so nothing is left changed.
/// The right click menu and the mouse wheel zoom of the game are not touched.
/// </summary>
internal sealed class MinimapModule : IDisposable
{
    private const string NativeName = "_NaviMap";
    private static readonly string[] Native = { NativeName };
    private static readonly string[] TooltipWindow = { "Tooltip" };

    // Pieces at the top level of the window, by node id (found with the window dump of the Debug page): images and the text of the coordinates...
    // 16 and 13 and 15 = corner decoration and the frame, 9-12 = the letters N S E W, 7 and 6 = background and text of the coordinates.
    private static readonly HashSet<uint> HideLeaves = new() { 16, 15, 13, 12, 11, 10, 9, 7, 6 };

    // ...and components whose images are all hidden: 14 = weather icon, 4 / 3 / 2 = the buttons of the right side (zoom in, zoom out and the other one).
    private static readonly HashSet<uint> HideComponents = new() { 14, 4, 3, 2 };

    private const uint MapImageId = 6;   // The picture of the zone, inside the map component.
    private const uint MapId = 18;        // The component with the map and its markers (the box of the map).
    private const uint CoordinatesId = 6; // The text with the coordinates.
    private const uint WeatherId = 14;    // The component with the weather icon.

    private readonly Plugin plugin;

    // The place of the minimap in unlock mode and in the Layout page: the box of the map (the square of the window without the space around it).
    internal LayoutElement Element { get; }

    // The size of the map box in logical pixels, as the game has it right now (the layout box follows it).
    private Vector2 logicalSize;
    private readonly List<(nint Node, byte Alpha)> hiddenNodes = new();
    private readonly Dictionary<uint, string> weatherNames = new();

    private Vector2 mapPos;
    private Vector2 mapSize;
    private string coordinates = string.Empty;
    private uint weatherIcon;
    private float addonScale = 1f;

    // The picture of the zone that the game draws inside the round window (a big texture that moves under the window), as the game has it right now.
    private string mapTexturePath = string.Empty;
    private bool mapImageUsable;

    // The picture turns with the camera, in radians, around the point of it where the player is (its origin, in units of the picture).
    private float mapImageTurn;

    // The game's own lock of the north (the map does not turn with the camera) and what NahjaUI asks of the game: a change of the lock from the settings.
    private bool northLocked;
    private bool? wantNorthLocked;
    private int pendingZoom;

    // The zoom of NahjaUI in the test with the window hidden (screen pixels per unit of the picture divided by the scale of the window: what the game keeps as the scale of its
    // picture, 0.5 to 2.0 in the dumps). The wheel changes it by this factor for each notch; the limits are the ones seen in the dumps. It is not the game's own and is not saved.
    private float ownZoom;
    private int ownZoomNotches;
    private const float OwnZoomStep = 1.25f;
    private const float OwnZoomMin = 0.5f;
    private const float OwnZoomMax = 2f;
    private bool pendingMapToggle;
    private Vector2 mapImageOrigin;

    private float gameImageUnit = 1f;     // Screen pixels per unit of the picture at the zoom the game's own window has (the sprites read from it are placed for this one).
    private float mapImageUnit = 1f;      // Screen pixels per unit of the picture.
    private float mapImageWidth = 2048f;  // Units of the picture.

    // The colour the game gives the picture (the node and the ones above it can multiply and add to its colours): the painted corners get the same.
    private uint mapImageTint = 0xFFFFFFFFu;
    private (short R, short G, short B) mapAdd;
    private (byte R, byte G, byte B) mapMultiply = (100, 100, 100);

    // The picture of the zone with the game's colour already applied, pixel by pixel (the exact result of the game's multiply and add, which a vertex colour cannot give).
    // It is made once per zone in the background; until it is ready the approximate colour is used.
    private IDalamudTextureWrap? correctedMap;
    private string correctedKey = string.Empty;
    private IDalamudTextureWrap? pendingMap;
    private string pendingKey = string.Empty;
    private string failedKey = string.Empty;
    private bool correcting;
    private readonly object correctionLock = new();
    private long collectedAt;

    // What the game shows on the map (the icons of the places and the people, the arrows at the edge, the cone of the player), read each frame so that NahjaUI can draw
    // all of it itself. A picture is an icon of the game (IconId) or a part of a texture file (Path and Part: x, y, width, height of the part).
    private readonly record struct MapSprite(uint IconId, string Path, Vector4 Part, Vector2 Center, Vector2 Size, float Rotation, float Alpha, float EdgeAngle = float.NaN);
    private readonly List<MapSprite> sprites = new();

    // True while NahjaUI draws the whole map (the square one) and the game's own drawing of it is invisible.
    private bool customDraw;
    // The fonts follow the rest of the plugin: numbers in the number font (Saira Condensed Bold, like timers and stacks), words in the display font (Saira Condensed,
    // like names), and the letters of the compass, which are read at a glance over a busy map, in the bold one.
    private const OverlayFont CoordinatesFont = OverlayFont.NahjaDisplayBold;
    private const OverlayFont WeatherFont = OverlayFont.NahjaDisplay;
    private const OverlayFont ZoneFont = OverlayFont.NahjaDisplay;
    private const OverlayFont TooltipFont = OverlayFont.NahjaDisplay;
    private const OverlayFont CompassFont = OverlayFont.NahjaDisplayBold;

    private uint sizeFactorMap = uint.MaxValue;
    private float sizeFactor = 1f;   // Units of the picture per yalm (the SizeFactor of the map divided by 100).

    public MinimapModule(Plugin plugin)
    {
        this.plugin = plugin;

        // Its size is the game's (the map box), so unlock mode does not offer width and height.
        Element = plugin.Layout.Register("minimap", "Minimap", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.TopRight,
            SelfAnchor = AnchorPoint.TopRight,
            OffsetX = -40,
            OffsetY = 100,
            Width = 176,
            Height = 176
        });
        Element.SizeIsAutomatic = true;

        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, Native, OnPreDraw);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostDraw, Native, OnPostDraw);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, Native, OnFinalize);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, TooltipWindow, OnTooltipPreDraw);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostDraw, TooltipWindow, OnTooltipPostDraw);
    }

    public void Dispose()
    {
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreDraw, Native, OnPreDraw);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PostDraw, Native, OnPostDraw);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreFinalize, Native, OnFinalize);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreDraw, TooltipWindow, OnTooltipPreDraw);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PostDraw, TooltipWindow, OnTooltipPostDraw);
        GiveBack();
        Unpark();
        hider.ShowAll();
        LockCursor(false);
        OnTooltipPostDraw(AddonEvent.PostDraw, null!);

        lock (correctionLock)
        {
            correctedMap?.Dispose();
            pendingMap?.Dispose();
            correctedMap = null;
            pendingMap = null;
        }
    }

    private bool Active => plugin.Configuration.Minimap.Enabled && plugin.CanHideNative("minimap");

    /// <summary>Debug: keeps the game's window alive (drawn, with its sprites) with the square map, which is needed to save dumps of it and to compare it with the data. Off by default: the square map hides the game's window completely and draws only what the data of the game explains.</summary>
    internal static bool KeepGameWindow;

    /// <summary>Debug: everything the minimap draws is semi-transparent, to see what the game still paints underneath (its tooltips, its window).</summary>
    internal static bool SeeThroughTest;

    // With the square map the game's window is not drawn at all (as the other modules do with theirs) and only what the data explains is drawn.
    private bool HideWindowTest => plugin.Configuration.Minimap.Square && !KeepGameWindow;

    private readonly NahjaUI.Game.NativeWindowHider hider = new();

    private unsafe void OnPreDraw(AddonEvent type, AddonArgs args)
    {
        GiveBack();
        collectedAt = 0;
        sprites.Clear();
        customDraw = false;
        coneShown = false;

        if (!Active)
        {
            Unpark();
            return;
        }

        var addon = args.GetAddonPointer<AtkUnitBase>();
        var hiddenTest = HideWindowTest && plugin.Configuration.Minimap.Square;
        if (addon == null || (!addon->IsVisible && !hiddenTest))
            return;

        // Test: the window is not drawn, so the screen positions of its nodes are not updated any more: the map box is where the layout puts it.
        var testPos = hiddenTest ? LayoutManager.GetRect(Element.Layout).Item1 : default;

        if (parkedAddon != (nint)addon)
        {
            parkedNodes.Clear();
            parkedAddon = (nint)addon;
        }

        // While the game has put its interface away nothing of NahjaUI is drawn, so the whole window of the minimap goes too (the game would leave its round map there, faded).
        if ((Plugin.InterfaceHidden || Plugin.GameHidingNow) && !plugin.Layout.UnlockMode && addon->RootNode != null)
        {
            Hide(addon->RootNode);
            return;
        }

        // The square map is drawn wholly by NahjaUI, so the game's window is invisible the whole time (not only while ours is on the screen): its pieces stay where they are
        // (the data, the mouse, the wheel and the menus keep working) but nothing of it is ever seen, whatever the game does around a teleport or a loading screen.
        if (plugin.Configuration.Minimap.Square && !plugin.Layout.UnlockMode && addon->RootNode != null)
            Hide(addon->RootNode);

        var settings = plugin.Configuration.Minimap;
        var manager = &addon->UldManager;
        var count = Math.Min((int)manager->NodeListCount, 200);
        var foundMap = false;

        for (var i = 0; i < count; i++)
        {
            var node = manager->NodeList[i];
            if (node == null)
                continue;

            var id = node->NodeId;

            if (id == MapId)
            {
                mapPos = hiddenTest ? new Vector2(testPos.X, testPos.Y) : new Vector2(node->ScreenX, node->ScreenY);
                mapSize = new Vector2(node->Width, node->Height) * addon->Scale * MathF.Abs(node->ScaleX);
                addonScale = addon->Scale;
                foundMap = mapSize.X > 8f && mapSize.Y > 8f;

                if ((int)node->Type >= 1000)
                {
                    var mapComponent = ((AtkComponentNode*)node)->Component;
                    mapImageUsable = mapComponent != null && ReadMapImage(&mapComponent->UldManager, addon->Scale);

                    gameImageUnit = mapImageUnit;

                    // Test with the window hidden: the game does not get the mouse for a window that is not visible, so the zoom is NahjaUI's own (the wheel over the map). It starts
                    // at the zoom the game had and does not change the game's. The picture and everything else drawn from the data use mapImageUnit, so only this changes.
                    if (hiddenTest && mapImageUsable)
                    {
                        if (ownZoom <= 0f)
                            ownZoom = settings.Zoom > 0f ? Math.Clamp(settings.Zoom, OwnZoomMin, OwnZoomMax) : mapImageUnit / addon->Scale;

                        if (ownZoomNotches != 0)
                        {
                            ownZoom = Math.Clamp(ownZoom * MathF.Pow(OwnZoomStep, ownZoomNotches), OwnZoomMin, OwnZoomMax);
                            ownZoomNotches = 0;
                            settings.Zoom = ownZoom;
                            plugin.RequestSave();
                        }

                        mapImageUnit = ownZoom * addon->Scale;
                    }
                    if (mapComponent != null)
                    {
                        CollectSprites(&mapComponent->UldManager, addon->Scale);
                        RecordEdgeFrame(&mapComponent->UldManager);
                    }

                    // The square map is drawn wholly by NahjaUI, whether the picture of the zone has loaded or not (until it has, a dark background is drawn), so the game's own
                    // round map is never seen: it is made invisible for this draw (its pieces stay in place, so the mouse, the wheel and the menus keep working).
                    UpdateMapData();
                    customDraw = settings.Square;
                    if (customDraw)
                        Hide(node);
                }
                else
                {
                    mapImageUsable = false;
                }
            }
            else if (id == CoordinatesId && (int)node->Type == 3)
            {
                var textNode = node->GetAsAtkTextNode();
                if (textNode != null)
                    coordinates = ReadCoordinates(textNode->NodeText.ToString());

                Hide(node);
            }
            else if (id == WeatherId && (int)node->Type >= 1000)
            {
                var component = ((AtkComponentNode*)node)->Component;
                if (component != null)
                {
                    weatherIcon = ReadWeatherIcon(&component->UldManager);
                    HideImages(&component->UldManager);
                }

                Park(node);
            }
            else if (HideComponents.Contains(id) && (int)node->Type >= 1000)
            {
                var component = ((AtkComponentNode*)node)->Component;
                if (component != null)
                    HideImages(&component->UldManager);

                Park(node);
            }
            else if (HideLeaves.Contains(id) && (int)node->Type != 1)
            {
                Hide(node);
            }
        }

        var naviMap = (AddonNaviMap*)addon;
        northLocked = naviMap->NaviMap.NorthLockedUp;

        // The game's own cone of where the player looks is a separate node of the window, cut by the round mask: with the map drawn by NahjaUI it would be left floating
        // over it as pale wedges, cut in a circle. It is hidden, and NahjaUI draws the same picture, turned the same way, without that cut.
        if (customDraw)
        {
            ReadCone(addon, naviMap);

            if (naviMap->PlayerCone != null)
                Hide(naviMap->PlayerCone);

            if (naviMap->NaviMap.PlayerCone != null)
                Hide((AtkResNode*)naviMap->NaviMap.PlayerCone);
        }
        if (wantNorthLocked is { } wanted)
        {
            wantNorthLocked = null;
            if (wanted != northLocked)
            {
                naviMap->NaviMap.NorthLockedUp = wanted;
                if (naviMap->LockNorthCheckbox != null)
                    naviMap->LockNorthCheckbox->SetChecked(wanted);

                northLocked = wanted;
            }
        }

        // A click over the corners (the game would not see it there) opens or closes the big map, which is what the click on the round map does.
        if (pendingMapToggle)
        {
            pendingMapToggle = false;
            ToggleBigMap();
        }

        // One click of the game's own zoom button for each notch of the wheel over the corners of the square (up is closer).
        while (pendingZoom != 0)
        {
            Click(addon, pendingZoom > 0 ? naviMap->ZoomInButton : naviMap->ZoomOutButton, pendingZoom > 0 ? "zoom in" : "zoom out");
            pendingZoom += pendingZoom > 0 ? -1 : 1;
        }

        if (foundMap)
        {
            // The window goes where the layout says: the map box is put at the place of the element (the game's window has some space around the map).
            var (target, _) = LayoutManager.GetRect(Element.Layout);
            var offset = mapPos - new Vector2(addon->X, addon->Y);
            var x = (short)MathF.Round(target.X - offset.X);
            var y = (short)MathF.Round(target.Y - offset.Y);
            if (!hiddenTest && (x != addon->X || y != addon->Y))
                addon->SetPosition(x, y);

            // What NahjaUI draws stays where the game is showing the map right now (mapPos as the nodes report it):
            // the game paints the window one frame behind the position it is given, so drawing at the new place would run ahead of the circle.
            logicalSize = mapSize / UiScale.Overlay;
            collectedAt = Stopwatch.GetTimestamp();
        }

        if (HideWindowTest && settings.Square)
            hider.Hide(args);
    }

    private void OnPostDraw(AddonEvent type, AddonArgs args) => GiveBack();

    private void OnFinalize(AddonEvent type, AddonArgs args)
    {
        // The window is going away with its nodes: nothing to give back.
        parkedNodes.Clear();
        parkedAddon = 0;
    }

    // The buttons of the game's minimap that are hidden here (zoom, the lock of the compass, the weather) still answer to the mouse where they were, which is on top of the
    // map NahjaUI draws. They are put far outside the screen for as long as the minimap is NahjaUI's (their clicks from here, like the wheel, are done by NahjaUI).
    private const float ParkedX = -6000f;
    private readonly List<(nint Node, float X)> parkedNodes = new();
    private nint parkedAddon;

    private unsafe void Park(AtkResNode* node)
    {
        if (node->X <= ParkedX + 1f)
            return;

        parkedNodes.Add(((nint)node, node->X));
        node->SetPositionFloat(ParkedX, node->Y);
    }

    private unsafe void Unpark()
    {
        if (parkedNodes.Count == 0)
            return;

        var pointer = Plugin.GameGui.GetAddonByName(NativeName);
        if (!pointer.IsNull && (nint)pointer.Address == parkedAddon)
        {
            foreach (var (node, x) in parkedNodes)
            {
                var resNode = (AtkResNode*)node;
                resNode->SetPositionFloat(x, resNode->Y);
            }
        }

        parkedNodes.Clear();
    }

    // The tooltip of the game (the name of an NPC, of a FATE...) is a window of the game, so it comes out under what NahjaUI draws over the map. While the mouse is on the
    // map its text is taken here, the window is made invisible and the text is shown in the box that NahjaUI draws by the cursor.
    private string gameTooltip = string.Empty;
    private long gameTooltipAt;
    private bool mouseOverMap;
    private bool mouseOverButton;
    private bool buttonLit;
    private bool mouseOverClock;
    private bool clockLit;
    private bool clockVisible;
    private Vector2 clockMin;
    private Vector2 clockMax;
    private bool labelDrawn;
    private Vector2 lastLabelMin;
    private Vector2 lastLabelMax;
    private nint tooltipRoot;
    private byte tooltipAlpha;

    private unsafe void OnTooltipPreDraw(AddonEvent type, AddonArgs args)
    {
        if (!mouseOverMap || !Active || !plugin.Configuration.Tooltip.Minimap)
            return;

        var addon = args.GetAddonPointer<AtkUnitBase>();
        if (addon == null || !addon->IsVisible || addon->RootNode == null)
            return;

        var lines = new List<string>();
        CollectTexts(&addon->UldManager, lines, 0);
        if (lines.Count == 0)
            return;

        gameTooltip = string.Join("\n", lines);
        gameTooltipAt = Stopwatch.GetTimestamp();
        if (CompareData)
            LogGameTooltip(gameTooltip);

        // The game's own box is not drawn at all (before it was only made transparent, and the game still showed part of it outside the minimap: the party's one).
        args.PreventOriginal();
    }

    private static readonly HashSet<string> loggedTooltips = new();
    private static bool addonRowsLogged;

    // Where the map was drawn and how many pixels a yalm is (for the debug log of the tooltips).
    private Vector2 lastMapCenter;
    private float lastPixelsPerYalm;

    // Debug (with the comparison on): the text the game shows over its map, with what the data of the running FATEs says at that moment (level, progress, time left), to see
    // how the game writes it. A few samples (the time left changes each second, so each sample is different).
    private unsafe void LogGameTooltip(string text)
    {
        if (loggedTooltips.Count >= 80 || !loggedTooltips.Add(text))
            return;

        var report = new List<string> { $"[{DateTime.Now:HH:mm:ss}] game tooltip: {text.Replace("\n", " | ")}" };
        foreach (var fate in Plugin.FateTable)
        {
            report.Add($"    fate \"{fate.Name}\"  state {fate.State}  level {fate.Level}-{fate.MaxLevel}  progress {fate.Progress}  duration {fate.Duration}  start {fate.StartTimeEpoch}  time remaining {fate.TimeRemaining}  now {DateTimeOffset.UtcNow.ToUnixTimeSeconds()}");
        }

        // The rows of the game's text sheet that look like the FATE tooltip, as the game keeps them (with their codes), once: to see how the words could be read in the client's language.
        if (!addonRowsLogged)
        {
            addonRowsLogged = true;
            try
            {
                var addons = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Addon>();
                if (addons != null)
                {
                    foreach (var id in new uint[] { 3208, 16817, 16818, 2842, 14874 })
                    {
                        if (addons.TryGetRow(id, out var row))
                            report.Add($"    text sheet row {id}: {row.Text.ToMacroString().Replace("\n", " | ")}");
                    }
                }
            }
            catch (Exception exception)
            {
                report.Add($"    could not read the text sheet: {exception.Message}");
            }
        }

        // The fixed marker of the agent nearest to the mouse, with the text of the tooltip above: it says which data (type and key, the text under the icon, the rows of the game's
        // sheet of markers with the same icon) go with each text the game shows.
        try
        {
            var agent = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentMap.Instance();
            if (agent != null && Plugin.ObjectTable.LocalPlayer is { } player)
            {
                var mouse = ImGui.GetMousePos();
                var cos = MathF.Cos(mapImageTurn);
                var sin = MathF.Sin(mapImageTurn);
                var mini = agent->MiniMapMarkers;
                var best = -1;
                var bestDistance = 26f * addonScale / 1.5f;
                for (var i = 0; i < Math.Min((int)agent->MiniMapMarkerCount, mini.Length); i++)
                {
                    var m = mini[i];
                    if (m.MapMarker.IconId == 0)
                        continue;

                    var flat = new Vector2(m.MapMarker.X / 16f - player.Position.X, m.MapMarker.Y / 16f - player.Position.Z) * lastPixelsPerYalm;
                    var spot = lastMapCenter + new Vector2(flat.X * cos - flat.Y * sin, flat.X * sin + flat.Y * cos);
                    var distance = (mouse - spot).Length();
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        best = i;
                    }
                }

                if (best >= 0)
                {
                    var m = mini[best];
                    var subtext = m.MapMarker.Subtext.Value != null ? m.MapMarker.Subtext.ToString() : string.Empty;
                    report.Add($"    nearest marker of the agent: index {best}  type/key {m.DataType}/{m.DataKey}  icon {m.MapMarker.IconId}  secondary {m.MapMarker.SecondaryIconId}  subtext \"{subtext}\"  at {bestDistance:0} px");
                    var maps = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Map>();
                    var markers = Plugin.DataManager.GetSubrowExcelSheet<Lumina.Excel.Sheets.MapMarker>();
                    if (maps != null && markers != null && maps.TryGetRow(agent->CurrentMapId, out var mapRow) && markers.TryGetRow(mapRow.MapMarkerRange, out var rows))
                    {
                        foreach (var row in rows)
                        {
                            if (row.Icon == m.MapMarker.IconId)
                                report.Add($"      sheet row  icon {row.Icon}  x,y {row.X},{row.Y}  type {row.Type}  dataType {row.DataType}  dataKey {row.DataKey.RowId}  place name under the icon \"{row.PlaceNameSubtext.ValueNullable?.Name.ToString()}\"");
                        }
                    }
                }
                else
                {
                    report.Add("    no fixed marker of the agent near the mouse");
                }
            }
        }
        catch (Exception exception)
        {
            report.Add($"    could not read the marker: {exception.Message}");
        }

        try
        {
            var folder = System.IO.Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "debug-icons");
            System.IO.Directory.CreateDirectory(folder);
            System.IO.File.AppendAllLines(System.IO.Path.Combine(folder, "minimap-tooltips.txt"), report);
        }
        catch
        {
            // A debug aid only.
        }
    }

    private unsafe void OnTooltipPostDraw(AddonEvent type, AddonArgs args)
    {
        if (tooltipRoot == 0)
            return;

        ((AtkResNode*)tooltipRoot)->Alpha_2 = tooltipAlpha;
        tooltipRoot = 0;
    }

    // The text of a node of the game as lines: the game keeps its line breaks (and its icons, colours...) as small codes between the letters (a 2, a type, a length, the data and
    // a 3), which came out joined in one line. A line break is a line break here; every other code is skipped, and so are the characters of the game's own icons (the private
    // area of Unicode, which our font does not have and would come out as a question mark).
    private static readonly HashSet<string> loggedTexts = new();

    private static List<string> ReadLines(ReadOnlySpan<byte> raw)
    {
        var text = new List<byte>(raw.Length);
        for (var i = 0; i < raw.Length; i++)
        {
            if (raw[i] != 0x02)
            {
                text.Add(raw[i]);
                continue;
            }

            // A code: 2, type, length, data, 3. The length is one byte plus one while it is small; if it is not, look for the 3.
            var end = i + 1;
            if (i + 2 < raw.Length && raw[i + 2] != 0 && raw[i + 2] < 0xD0)
                end = i + 3 + (raw[i + 2] - 1);
            else
                while (end < raw.Length && raw[end] != 0x03)
                    end++;

            if (i + 1 < raw.Length && raw[i + 1] == 0x10)
                text.Add((byte)'\n');

            i = Math.Min(end, raw.Length - 1);
        }

        var decoded = Encoding.UTF8.GetString(text.ToArray()).Replace("\r\n", "\n").Replace('\r', '\n').Replace('\v', '\n').Replace('\f', '\n').Replace('\u2028', '\n').Replace('\u2029', '\n');
        if (raw.Length > 0 && loggedTexts.Count < 20 && loggedTexts.Add(decoded))
            Plugin.Log.Information($"NahjaUI minimap: tooltip text bytes {Convert.ToHexString(raw.Slice(0, Math.Min(raw.Length, 160)))}");

        var lines = new List<string>();
        foreach (var part in decoded.Split('\n'))
        {
            var clean = new StringBuilder(part.Length);
            foreach (var character in part)
            {
                if (character >= '\uE000' && character <= '\uF8FF')
                    continue;

                if (!char.IsControl(character))
                    clean.Append(character);
            }

            var line = clean.ToString().Trim();
            if (line.Length > 0)
                lines.Add(line);
        }

        return lines;
    }

    private static unsafe void CollectTexts(AtkUldManager* manager, List<string> lines, int depth)
    {
        var count = Math.Min((int)manager->NodeListCount, 60);
        for (var i = 0; i < count; i++)
        {
            var node = manager->NodeList[i];
            if (node == null || !node->IsVisible())
                continue;

            if ((int)node->Type == 3)
            {
                var textNode = node->GetAsAtkTextNode();
                if (textNode != null)
                {
                    foreach (var line in ReadLines(textNode->NodeText.AsSpan()))
                        lines.Add(line);
                }
            }
            else if ((int)node->Type >= 1000 && depth < 2)
            {
                var component = ((AtkComponentNode*)node)->Component;
                if (component != null)
                    CollectTexts(&component->UldManager, lines, depth + 1);
            }
        }
    }

    // Presses a button of the window the way the mouse does: the event of its click is given to the window (the first one the button has if it has no click event).
    // What events a button has is written once to the log, to see what the game has there.
    private readonly HashSet<string> loggedClicks = new();

    private unsafe void Click(AtkUnitBase* addon, AtkComponentButton* button, string name)
    {
        if (button == null || button->AtkComponentBase.OwnerNode == null)
        {
            if (loggedClicks.Add(name + " missing"))
                Plugin.Log.Information($"NahjaUI minimap: the button {name} does not exist in the window.");

            return;
        }

        var node = (AtkResNode*)button->AtkComponentBase.OwnerNode;
        var first = node->AtkEventManager.Event;
        if (first == null)
        {
            if (loggedClicks.Add(name))
                Plugin.Log.Information($"NahjaUI minimap: the button {name} has no events.");

            return;
        }

        AtkEvent* chosen = null;
        var chain = new StringBuilder();
        for (var e = first; e != null; e = e->NextEvent)
        {
            chain.Append($"{e->State.EventType}/{e->Param} ");
            if (chosen == null && e->State.EventType == AtkEventType.ButtonClick)
                chosen = e;
        }

        if (chosen == null)
            chosen = first;

        if (loggedClicks.Add(name))
            Plugin.Log.Information($"NahjaUI minimap: the button {name} has the events {chain}; using {chosen->State.EventType}/{chosen->Param}.");

        addon->ReceiveEvent(chosen->State.EventType, (int)chosen->Param, chosen);
    }

    // The click of the round map (its collision has the events MouseClick, MouseWheel, MouseMove and MouseOut) needs the data of the mouse, which cannot be given from here
    // (the first try closed the game). The big map is opened and closed by its agent instead.
    private unsafe void ToggleBigMap()
    {
        var agent = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentMap.Instance();
        if (agent == null)
            return;

        var pointer = Plugin.GameGui.GetAddonByName("AreaMap");
        var open = !pointer.IsNull && ((AtkUnitBase*)pointer.Address)->IsVisible;
        if (open)
            agent->AgentInterface.Hide();
        else
            agent->AgentInterface.Show();
    }

    private unsafe void Hide(AtkResNode* node)
    {
        if (node->Alpha_2 == 0)
            return;

        hiddenNodes.Add(((nint)node, (byte)node->Alpha_2));
        node->Alpha_2 = 0;
    }

    // Every image and nine-grid inside a component (its collision stays, so the game keeps its clicks and wheel).
    private unsafe void HideImages(AtkUldManager* manager)
    {
        var count = Math.Min((int)manager->NodeListCount, 60);
        for (var i = 0; i < count; i++)
        {
            var node = manager->NodeList[i];
            if (node != null && ((int)node->Type == 2 || (int)node->Type == 4))
                Hide(node);
        }
    }

    // ---------------------------------------------------------------- the picture from the data of the game
    //
    // Where the picture goes does not have to be read from the game's window: the map of the zone says which file it is, how big a yalm is on it and where its middle is; the
    // player says where he is, and the camera says where it looks. The window's own numbers are still read and kept: they are what the picture uses until the data has been
    // seen to give the same ones (the origin of the picture must match to a couple of units, the camera to a few hundredths of a radian), which is written to the log.
    private uint mapDataId = uint.MaxValue;
    private bool mapDataOk;
    private string computedMapPath = string.Empty;
    private float mapSizeFactor = 1f;
    private float mapOffsetX;
    private float mapOffsetY;

    private Vector2 nodeOrigin;
    private float nodeTurn;
    private int dataSamples;
    private float originErrorAverage;
    private int turnSamples;
    private readonly float[] turnErrorAverage = new float[4];
    private bool dataLogged;

    private unsafe void UpdateMapData()
    {
        var agent = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentMap.Instance();
        if (agent == null)
        {
            mapDataOk = false;
            return;
        }

        var id = agent->CurrentMapId;
        if (id == mapDataId)
            return;

        mapDataId = id;
        mapDataOk = false;
        computedMapPath = string.Empty;
        dataSamples = 0;
        turnSamples = 0;
        dataLogged = false;

        try
        {
            var maps = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Map>();
            if (maps == null || !maps.TryGetRow(id, out var row) || row.SizeFactor == 0)
                return;

            mapSizeFactor = row.SizeFactor / 100f;
            mapOffsetX = row.OffsetX;
            mapOffsetY = row.OffsetY;
            mapDataOk = true;

            // ui/map/y6f2/00/y6f200_m.tex for the map "y6f2/00".
            var name = row.Id.ToString();
            if (name.Length > 0)
            {
                var path = $"ui/map/{name}/{name.Replace("/", string.Empty)}_m.tex";
                if (Plugin.DataManager.FileExists(path))
                    computedMapPath = path;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "NahjaUI: the data of the map {0} could not be read.", id);
        }
    }

    private static float WrapAngle(float angle) => MathF.Atan2(MathF.Sin(angle), MathF.Cos(angle));

    // Sets the origin and the turn of the picture for this frame: the data's when it has matched the window's long enough, the window's if not.
    private unsafe void ChoosePictureValues()
    {
        mapImageOrigin = nodeOrigin;
        mapImageTurn = nodeTurn;

        if (!mapDataOk || Plugin.ObjectTable.LocalPlayer is not { } player)
            return;

        // The point of the picture where the player is (the picture is 2048 units wide for the map table; the window may use another width).
        var origin = new Vector2((player.Position.X + mapOffsetX) * mapSizeFactor + 1024f, (player.Position.Z + mapOffsetY) * mapSizeFactor + 1024f) * (mapImageWidth / 2048f);
        var originError = (origin - nodeOrigin).Length();
        originErrorAverage = dataSamples == 0 ? originError : originErrorAverage + (originError - originErrorAverage) * 0.1f;
        dataSamples++;
        var originTrusted = dataSamples >= 30 && originErrorAverage < 2f;
        if (originTrusted)
            mapImageOrigin = origin;

        // The camera: which of four ways of turning its angle gives the window's turn is found by watching (the angle of the camera is 0 looking north and grows clockwise).
        var turnTrusted = false;
        var camera = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager.Instance()->GetActiveCamera();
        if (camera != null)
        {
            var direction = camera->DirH;
            var candidates = new[] { direction, -direction, direction + MathF.PI, MathF.PI - direction };

            if (!northLocked && MathF.Abs(MathF.Sin(direction)) > 0.2f)
            {
                for (var i = 0; i < 4; i++)
                {
                    var error = MathF.Abs(WrapAngle(candidates[i] - nodeTurn));
                    turnErrorAverage[i] = turnSamples == 0 ? error : turnErrorAverage[i] + (error - turnErrorAverage[i]) * 0.05f;
                }

                turnSamples++;
            }

            var best = 0;
            for (var i = 1; i < 4; i++)
            {
                if (turnErrorAverage[i] < turnErrorAverage[best])
                    best = i;
            }

            var second = float.MaxValue;
            for (var i = 0; i < 4; i++)
            {
                if (i != best && turnErrorAverage[i] < second)
                    second = turnErrorAverage[i];
            }

            turnTrusted = turnSamples >= 60 && turnErrorAverage[best] < 0.05f && second > 0.3f;
            if (turnTrusted && !northLocked)
                mapImageTurn = WrapAngle(candidates[best]);

            if (!dataLogged && dataSamples >= 240)
            {
                dataLogged = true;
                Plugin.Log.Information($"NahjaUI minimap: map {mapDataId} ({computedMapPath}): origin error {originErrorAverage:0.00} units ({(originTrusted ? "data used" : "window used")}), camera way {best} error {turnErrorAverage[best]:0.000} / next {second:0.000} after {turnSamples} samples ({(turnTrusted ? "data used" : "window used")}).");
            }
        }
    }

    // The big picture of the zone inside the map component: which file it is, how it is turned and coloured. Not usable if the game flips it.
    private unsafe bool ReadMapImage(AtkUldManager* manager, float scale)
    {
        var count = Math.Min((int)manager->NodeListCount, 60);
        for (var i = 0; i < count; i++)
        {
            var node = manager->NodeList[i];
            if (node == null || (int)node->Type != 2 || node->NodeId != MapImageId)
                continue;

            var image = (AtkImageNode*)node;

            // The file of the picture: the one the game's node is showing when it has it loaded, and if not (a zone that has just loaded) the one the map table says,
            // so the picture can start loading at once and the node does not have to be ready.
            var nodePath = string.Empty;
            var list = image->PartsList;
            if (list != null && image->PartId < list->PartCount)
            {
                var asset = list->Parts[image->PartId].UldAsset;
                if (asset != null && asset->AtkTexture.TextureType == TextureType.Resource && asset->AtkTexture.Resource != null)
                {
                    var handle = asset->AtkTexture.Resource->TexFileResourceHandle;
                    if (handle != null)
                    {
                        var candidate = handle->ResourceHandle.FileName.ToString();
                        if (candidate.StartsWith("ui/map/", StringComparison.OrdinalIgnoreCase))
                            nodePath = candidate;
                    }
                }
            }

            var path = nodePath.Length > 0 ? nodePath : computedMapPath;
            if (path.Length == 0)
                return false;

            mapTexturePath = path;
            var size = new Vector2(node->Width, node->Height) * scale * MathF.Abs(node->ScaleX);

            // The game gives the picture a colour: the multiply values are percentages (100 is no change) and the add values are taken from (or given to) each channel
            // of the picture (a negative add on the blue most is the yellow tone of the parchment). A vertex colour can only multiply, so a negative add is made into the
            // multiply that gives the same result on a light map (the maps are light parchment: about 210 of 255); a positive add cannot be copied and is left out.
            const float reference = 210f;
            float Channel(byte multiply, short add) => MathF.Min(1f, multiply / 100f) * Math.Clamp(1f + add / reference, 0f, 1f);
            mapImageTint = Pack(
                Channel(node->MultiplyRed_2, node->AddRed_2),
                Channel(node->MultiplyGreen_2, node->AddGreen_2),
                Channel(node->MultiplyBlue_2, node->AddBlue_2),
                1f);

            // The game turns the picture with the camera around the player, who is at the middle of the window: the origin of the node is where the player is on the picture.
            mapAdd = (node->AddRed_2, node->AddGreen_2, node->AddBlue_2);
            mapMultiply = (node->MultiplyRed_2, node->MultiplyGreen_2, node->MultiplyBlue_2);

            nodeOrigin = new Vector2(node->OriginX, node->OriginY);
            mapImageOrigin = nodeOrigin;
            mapImageUnit = size.X / MathF.Max(1f, node->Width);
            mapImageWidth = MathF.Max(1f, node->Width);
            nodeTurn = node->Rotation;
            mapImageTurn = nodeTurn;

            // Only a flipped picture is a problem; the other flag bits of the node do not change how it is drawn.
            return (image->Flags & (ImageNodeFlags.FlipH | ImageNodeFlags.FlipV)) == 0 && size.X > 64f;
        }

        return false;
    }

    // The cone of where the player looks. The game's picture of it (a part of NaviMap_hr1 with a piece of the golden frame in it) cannot be used as it is, so only its
    // angle is taken (the node turns with where the player looks, with the map turned or with the north up) and the cone is drawn here as a light wedge.
    private float coneAngle;
    private Vector2 coneCenter;
    private bool coneShown;

    private const float ConeAperture = MathF.PI / 2f;   // The opening of the wedge, in radians.
    private const float ConeReach = 0.78f;              // How far it goes, as a part of the half of the map.
    private const int ConeLayers = 14;
    private const int ConeSteps = 12;
    private const float ConeLayerAlpha = 0.07f;

    private unsafe void ReadCone(AtkUnitBase* addon, AddonNaviMap* naviMap)
    {
        coneShown = false;
        var res = (AtkResNode*)naviMap->PlayerCone;
        if (res == null || (int)res->Type != 1 || !res->IsVisible() || res->Alpha_2 == 0)
            return;

        coneAngle = res->Rotation;
        coneCenter = mapPos + new Vector2(res->X + res->OriginX, res->Y + res->OriginY) * addon->Scale;
        coneShown = true;
    }

    // Layers of the same wedge, each a little shorter than the one before, add up to a light that fades out away from the player.
    private void DrawCone(ImDrawListPtr drawList, Vector2 min, Vector2 max)
    {
        var half = MathF.Min(max.X - min.X, max.Y - min.Y) / 2f;
        var color = Pack(1f, 1f, 1f, ConeLayerAlpha);
        drawList.PushClipRect(min, max, true);
        for (var layer = 1; layer <= ConeLayers; layer++)
        {
            var radius = half * ConeReach * layer / ConeLayers;
            var previous = coneCenter + Direction(coneAngle - ConeAperture / 2f) * radius;
            for (var step = 1; step <= ConeSteps; step++)
            {
                var point = coneCenter + Direction(coneAngle - ConeAperture / 2f + ConeAperture * step / ConeSteps) * radius;
                drawList.AddTriangleFilled(coneCenter, previous, point, color);
                previous = point;
            }
        }

        drawList.PopClipRect();
    }

    // The direction on the screen of an angle that grows clockwise from up.
    private static Vector2 Direction(float angle) => new(MathF.Sin(angle), -MathF.Cos(angle));

    // What is drawn on the map: every marker that is shown (a component with an icon of the game in it, and the arrow at the edge).
    private unsafe void CollectSprites(AtkUldManager* manager, float scale)
    {
        var count = Math.Min((int)manager->NodeListCount, 200);
        for (var i = 0; i < count; i++)
        {
            var node = manager->NodeList[i];
            if (node == null)
                continue;

            if (((int)node->Type != 1004 && (int)node->Type != 1001) || !node->IsVisible())
                continue;

            var component = ((AtkComponentNode*)node)->Component;
            if (component == null)
                continue;

            var inner = &component->UldManager;

            // The members of the party and the flag are drawn by NahjaUI from the data (inside the map and at the edge of the square), so the window's own are left out.
            if (plugin.Configuration.Minimap.Square && IsGroupMarker(inner))
                continue;

            var innerCount = Math.Min((int)inner->NodeListCount, 30);
            var markerScale = scale * MathF.Abs(node->ScaleX);
            var markerAlpha = node->Alpha_2 / 255f;
            for (var j = 0; j < innerCount; j++)
            {
                var child = inner->NodeList[j];
                if (child == null || (int)child->Type != 2)
                    continue;

                // The icon (id 3) and, on the markers at the edge, the arrow (id 4). The other images are for hovering and selecting.
                var wanted = child->NodeId == 3 || ((int)node->Type == 1001 && child->NodeId == 4);
                if (wanted && ReadSprite(child, markerScale, markerAlpha, node->Rotation, out var sprite))
                {
                    // The screen position the game reports for a turned node is not its centre (the player's marker turns with the character and went round the middle).
                    // The place of the marker inside the map (X, Y: its top left corner without any turn, in the units of the map) and its origin (the point it turns
                    // around) are always right, so the centre is worked out from them: the player's marker is the one that sits at the middle of the map.
                    var markerCenter = mapPos + new Vector2(node->X + node->OriginX, node->Y + node->OriginY) * scale;
                    var offset = new Vector2(child->X + child->Width / 2f - node->OriginX, child->Y + child->Height / 2f - node->OriginY) * markerScale;
                    // A marker that turns (the ones at the edge: a fixed piece at the top of the map that the game turns around the middle of it) turns its pieces around its origin,
                    // so they are placed where the turn puts them, not only drawn turned. Checked with the dump of a far flag: it gave the place in the direction of the flag.
                    if (node->Rotation != 0f)
                    {
                        var turnCos = MathF.Cos(node->Rotation);
                        var turnSin = MathF.Sin(node->Rotation);
                        offset = new Vector2(offset.X * turnCos - offset.Y * turnSin, offset.X * turnSin + offset.Y * turnCos);
                    }

                    sprite = sprite with { Center = markerCenter + offset };
                    if ((int)node->Type == 1001)
                        sprite = sprite with { EdgeAngle = node->Rotation };   // An arrow at the edge: its direction (clockwise from up) is what the game's node turns by.

                    sprites.Add(sprite);
                }
            }
        }
    }

    private static unsafe bool IsGroupMarker(AtkUldManager* inner)
    {
        var count = Math.Min((int)inner->NodeListCount, 30);
        for (var i = 0; i < count; i++)
        {
            var child = inner->NodeList[i];
            if (child != null && child->NodeId == 3 && ReadSprite(child, 1f, 1f, 0f, out var sprite))
                return sprite.IconId == PartyIcon || sprite.IconId == FlagIcon;
        }

        return false;
    }

    private static unsafe bool ReadSprite(AtkResNode* node, float scale, float parentAlpha, float parentRotation, out MapSprite sprite)
    {
        sprite = default;
        if ((int)node->Type != 2 || !node->IsVisible())
            return false;

        var image = (AtkImageNode*)node;
        var list = image->PartsList;
        if (list == null || image->PartId >= list->PartCount)
            return false;

        var part = &list->Parts[image->PartId];
        var asset = part->UldAsset;
        if (asset == null || asset->AtkTexture.TextureType != TextureType.Resource || asset->AtkTexture.Resource == null)
            return false;

        var alpha = node->Color.A / 255f * node->Alpha_2 / 255f * parentAlpha;
        if (alpha <= 0.01f)
            return false;

        var size = new Vector2(node->Width, node->Height) * scale * MathF.Abs(node->ScaleX);
        var center = new Vector2(node->ScreenX, node->ScreenY) + size / 2f;
        var rotation = node->Rotation + parentRotation;

        var resource = asset->AtkTexture.Resource;
        if (resource->IconId != 0 && resource->IconId != uint.MaxValue)
        {
            sprite = new MapSprite(resource->IconId, string.Empty, default, center, size, rotation, alpha);
            return true;
        }

        if (resource->TexFileResourceHandle == null)
            return false;

        var path = resource->TexFileResourceHandle->ResourceHandle.FileName.ToString();
        sprite = new MapSprite(0, path, new Vector4(part->U, part->V, part->Width, part->Height), center, size, rotation, alpha);
        return true;
    }

    // The weather icon is the image that shows an icon of the game in the weather range (060201 and on).
    private static unsafe uint ReadWeatherIcon(AtkUldManager* manager)
    {
        var count = Math.Min((int)manager->NodeListCount, 60);
        for (var i = 0; i < count; i++)
        {
            var node = manager->NodeList[i];
            if (node == null || (int)node->Type != 2)
                continue;

            var image = (AtkImageNode*)node;
            var list = image->PartsList;
            if (list == null || image->PartId >= list->PartCount)
                continue;

            var asset = list->Parts[image->PartId].UldAsset;
            if (asset == null || asset->AtkTexture.TextureType != TextureType.Resource || asset->AtkTexture.Resource == null)
                continue;

            var icon = asset->AtkTexture.Resource->IconId;
            if (icon >= 60201 && icon <= 60300)
                return icon;
        }

        return 0;
    }

    private unsafe void GiveBack()
    {
        if (hiddenNodes.Count == 0)
            return;

        foreach (var (node, alpha) in hiddenNodes)
            ((AtkResNode*)node)->Alpha_2 = alpha;

        hiddenNodes.Clear();
    }

    // The game writes the decimals as small digits ("X: 8₄ Y: 7₇" is 8.4 and 7.7). Only the letters of the NahjaUI font are kept: any other symbol is dropped.
    private static string ReadCoordinates(string raw)
    {
        var builder = new StringBuilder(raw.Length + 4);
        foreach (var c in raw)
        {
            if (c >= '\u2080' && c <= '\u2089')
            {
                if (builder.Length == 0 || builder[^1] != '.')
                    builder.Append('.');

                builder.Append((char)('0' + (c - '\u2080')));
            }
            else if (c >= '\uFF10' && c <= '\uFF19')
            {
                builder.Append((char)('0' + (c - '\uFF10')));
            }
            else if (c >= 0x20 && c <= 0x7E)
            {
                builder.Append(c);
            }
        }

        return builder.ToString().Trim();
    }

    // The name of the place the player is in, as the game says it: the sub-area when there is one and, if not, the area.
    private readonly Dictionary<uint, string> placeNames = new();

    private unsafe string ZoneName()
    {
        var settings = plugin.Configuration.Minimap;

        // The old choice (area, zone or both) is turned once into the two boxes that replace it.
        if (!settings.ZoneMigrated)
        {
            settings.ZoneArea = settings.ZoneParts != MinimapZoneParts.Zone;
            settings.ZoneZone = settings.ZoneParts != MinimapZoneParts.Area;
            settings.ZoneMigrated = true;
            plugin.RequestSave();
        }

        if (settings.Zone.Mode == MinimapTextMode.Hidden)
            return string.Empty;

        var info = FFXIVClientStructs.FFXIV.Client.Game.UI.TerritoryInfo.Instance();
        if (info == null)
            return string.Empty;

        // The area is the place the player is in (the sub-area when the game gives one); the zone is the name of the map (Coerthas Western Highlands, Western Thanalan...).
        var area = PlaceNameOf(info->SubAreaPlaceNameId);
        if (area.Length == 0)
            area = PlaceNameOf(info->AreaPlaceNameId);

        var zone = ZoneOfMap();

        // From the biggest to the smallest: the world, the zone (the map) and the area (the place).
        var lines = new List<string>();
        if (settings.ZoneShowWorld)
        {
            var world = WorldName();
            if (world.Length > 0)
                lines.Add(world);
        }

        if (settings.ZoneZone && zone.Length > 0)
            lines.Add(zone);

        if (settings.ZoneArea && area.Length > 0 && !(settings.ZoneZone && zone == area))
            lines.Add(area);

        // With only one of the two on and nothing to say, the other one says it (a map without areas, an instance without a zone name).
        if (lines.Count == 0 || (!settings.ZoneShowWorld && lines.Count == 0))
        {
            if (settings.ZoneZone && !settings.ZoneArea && area.Length > 0)
                lines.Add(area);
            else if (settings.ZoneArea && !settings.ZoneZone && zone.Length > 0)
                lines.Add(zone);
        }

        var text = string.Join("\n", lines);
        return text;
    }

    // The world the player is on now (the one in the game's server info bar), from the player character.
    private static string WorldName()
    {
        try
        {
            var player = Plugin.ObjectTable.LocalPlayer;
            return player is null ? string.Empty : player.CurrentWorld.ValueNullable?.Name.ToString() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    // The clock of the game that was chosen: ET from the game's own Eorzea clock, LT from the computer, ST from the time the game gets from the server (it is UTC).
    private static unsafe string ClockText(MinimapClock kind)
    {
        try
        {
            if (kind == MinimapClock.Local)
                return "LT " + DateTime.Now.ToString("HH:mm");

            if (kind == MinimapClock.Server)
                return "ST " + DateTimeOffset.FromUnixTimeSeconds(FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.GetServerTime()).UtcDateTime.ToString("HH:mm");

            var framework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.Instance();
            if (framework == null)
                return string.Empty;

            var seconds = framework->ClientTime.IsEorzeaTimeOverridden ? framework->ClientTime.EorzeaTimeOverride : framework->ClientTime.EorzeaTime;
            return "ET " + DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime.ToString("HH:mm");
        }
        catch
        {
            return string.Empty;
        }
    }

    private uint zoneMapId = uint.MaxValue;
    private string zoneOfMap = string.Empty;

    // The name of the map the player is on, from the same map the minimap shows (it also covers the maps of instances).
    private unsafe string ZoneOfMap()
    {
        var agent = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentMap.Instance();
        if (agent == null)
            return string.Empty;

        var id = agent->CurrentMapId;
        if (id == zoneMapId)
            return zoneOfMap;

        zoneMapId = id;
        zoneOfMap = string.Empty;
        try
        {
            var maps = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Map>();
            if (maps != null && maps.TryGetRow(id, out var row))
                zoneOfMap = PlaceNameOf(row.PlaceName.RowId);
        }
        catch
        {
            zoneOfMap = string.Empty;
        }

        return zoneOfMap;
    }

    private string PlaceNameOf(uint id)
    {
        if (id == 0)
            return string.Empty;

        if (placeNames.TryGetValue(id, out var cached))
            return cached;

        var name = string.Empty;
        try
        {
            var places = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.PlaceName>();
            if (places != null && places.TryGetRow(id, out var row))
                name = row.Name.ToString();
        }
        catch
        {
            name = string.Empty;
        }

        placeNames[id] = name;
        return name;
    }

    private string WeatherName()
    {
        if (weatherIcon == 0)
            return string.Empty;

        if (weatherNames.TryGetValue(weatherIcon, out var cached))
            return cached;

        var name = string.Empty;
        try
        {
            foreach (var row in Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Weather>())
            {
                if (row.Icon == (int)weatherIcon)
                {
                    name = row.Name.ToString();
                    break;
                }
            }
        }
        catch
        {
            name = string.Empty;
        }

        weatherNames[weatherIcon] = name;
        return name;
    }

    // ---------------------------------------------------------------- drawing

    /// <summary>Draws the frame and, on mouse over, the coordinates and the weather. Runs every frame from Plugin.Draw.</summary>
    // While the mouse is taken from the game over the corners, the cursor must stay the game's one (Dalamud would show the arrow of Windows for what ImGui owns).
    private bool cursorLocked;

    private void LockCursor(bool locked)
    {
        if (cursorLocked == locked)
            return;

        var io = ImGui.GetIO();
        io.ConfigFlags = locked ? io.ConfigFlags | ImGuiConfigFlags.NoMouseCursorChange : io.ConfigFlags & ~ImGuiConfigFlags.NoMouseCursorChange;
        cursorLocked = locked;
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    private bool rightWasDown;
    private bool leftWasDown;
    private bool buttonPressedNow;       // A mouse button (left or right) went down this frame, read from Windows.

    public void Draw()
    {
        // The map is not cut by its own window (the cut of the game's windows is for everything else that is drawn over it).
        plugin.GameCover.IgnoreName = "_NaviMap";
        try
        {
            DrawInner();
        }
        finally
        {
            plugin.GameCover.IgnoreName = null;
        }
    }

    private void DrawInner()
    {
        LockCursor(false);

        // The window the test hid is given back as soon as the test is off (or the minimap stops being NahjaUI's).
        hider.ShowAgain(_ => HideWindowTest && Active && plugin.Configuration.Minimap.Square);

        // The right button is read from Windows itself: over the middle of the map the game keeps its mouse, and ImGui is not given the click there.
        var rightDown = (GetAsyncKeyState(0x02) & 0x8000) != 0;
        var rightPressed = rightDown && !rightWasDown;
        rightWasDown = rightDown;

        var leftDown = (GetAsyncKeyState(0x01) & 0x8000) != 0;
        buttonPressedNow = rightPressed || (leftDown && !leftWasDown);
        leftWasDown = leftDown;

        // In unlock mode and in the Layout page the minimap is there only while the feature is on, with the size the game gives the map.
        Element.IsHidden = !plugin.Configuration.Minimap.Enabled;
        if (logicalSize.X > 8f && logicalSize.Y > 8f)
        {
            Element.Layout.Width = (int)MathF.Round(logicalSize.X);
            Element.Layout.Height = (int)MathF.Round(logicalSize.Y);
        }

        mouseOverMap = false;
        mouseOverButton = false;
        mouseOverClock = false;
        if (collectedAt == 0 || !Active)
            return;

        // Data older than a moment belongs to a window that is not drawn any more.
        if (Stopwatch.GetElapsedTime(collectedAt).TotalMilliseconds > 150)
            return;

        var settings = plugin.Configuration.Minimap;
        var scale = addonScale / 1.5f;
        var min = mapPos;
        var max = mapPos + mapSize;

        var mouse = ImGui.GetIO().MousePos;
        var over = mouse.X >= min.X && mouse.X <= max.X && mouse.Y >= min.Y && mouse.Y <= max.Y && !plugin.GameCover.Contains(mouse);
        mouseOverMap = over && !ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow);

        ChoosePictureValues();
        weatherIconShown = false;
        fateSpots.Clear();
        fateSeenAngles.Clear();
        fateMarkers.Clear();
        hoverItems.Clear();
        clockVisible = false;

        plugin.GameCover.Draw(min, mapSize, 40f * scale, () =>
        {
            var drawList = ImGui.GetBackgroundDrawList();
            var seeThroughMark = SeeThroughTest ? DrawListFade.Mark(drawList) : -1;
            if (settings.Square && (mapImageUsable || customDraw))
            {
                // While the picture of the zone is not known (a change of zone) there is only a dark background: the game's round map is never seen.
                if (!mapImageUsable)
                    drawList.AddRectFilled(min, max, Pack(0.10f, 0.11f, 0.13f, 1f), MathF.Min(CornerRadius(scale), MathF.Min(max.X - min.X, max.Y - min.Y) / 2f));
                else
                    FillCorners(drawList, min, max, CornerRadius(scale), customDraw);

                if (customDraw && mapImageUsable)
                {
                    DrawFates(drawList, min, max);
                    if (coneShown)
                        DrawCone(drawList, min, max);

                    DrawSprites(drawList, min, max);
                    if (CompareData)
                        DrawDataCompare(drawList, min, max);
                }

                DrawSquareFrame(drawList, min, max, scale, CornerRadius(scale));
            }
            else
            {
                DrawRoundFrame(drawList, min, max, scale);
            }

            DrawCompass(drawList, settings, min, max, scale);
            DrawLabelOnMap(drawList, label: settings.Coordinates, text: coordinates, font: CoordinatesFont, min, max, scale);
            DrawLabelOnMap(drawList, label: settings.Zone, text: ZoneName(), font: ZoneFont, min, max, scale, grow: settings.ZoneGrow, lineGapPx: settings.ZoneLineGap);
            DrawLabelOnMap(drawList, label: settings.Weather, text: settings.WeatherParts == MinimapWeatherParts.Icon ? string.Empty : WeatherName(), font: WeatherFont, min, max, scale,
                settings.WeatherParts == MinimapWeatherParts.Text ? 0u : weatherIcon, settings.WeatherIconSize);

            if (settings.TimeEnabled)
            {
                DrawLabelOnMap(drawList, label: settings.Time, text: ClockText(settings.TimeKind), font: CoordinatesFont, min, max, scale, forceShow: clockLit);
                if (labelDrawn)
                {
                    clockVisible = true;
                    clockMin = lastLabelMin;
                    clockMax = lastLabelMax;
                }
            }

            if (settings.ButtonEnabled)
                DrawButton(drawList, settings, min, max, scale);

            if (seeThroughMark >= 0)
                DrawListFade.FadeSince(drawList, seeThroughMark, 0.35f);
        });

        HandleButton(settings, min, max, scale, mouse, rightPressed);
        HandleClock(settings, scale, mouse);

        // The right click menu: the lock of the compass (the game's own setting, the one of the north letter of its minimap, which is hidden here).
        if (mouseOverMap && !mouseOverButton && (rightPressed || ImGui.IsMouseClicked(ImGuiMouseButton.Right)))
        {
            menuOpen = true;
            menuJustOpened = true;
            menuPos = mouse;
            menuSize = Vector2.Zero;
            var screen = ImGui.GetMainViewport();
            var center = screen.Pos + screen.Size / 2f;
            menuPivot = new Vector2(mouse.X > center.X ? 1f : 0f, mouse.Y > center.Y ? 1f : 0f);
        }

        DrawMenu();

        if (mouseOverMap)
        {
            DrawHover(settings, mouse, scale);

            // The game gives the wheel to the zoom of its map only over its round map; over the corners of the square it would zoom the camera. There the mouse is taken from
            // the game (as the other modules do over what they draw) and each notch of the wheel is passed to the zoom of the map. Over an icon (a shop, an aetheryte) the
            // mouse is left to the game, so that it shows the name of the icon: without the mouse it does not know that it is over it.
            // With the window hidden the game gets no mouse at all, so the whole map is NahjaUI's (the wheel is its own zoom, the click opens the big map, the names come from here).
            var hideActive = HideWindowTest && settings.Square && customDraw;
            if (settings.Square && customDraw
                && (hideActive || ((mouse - (min + max) / 2f).Length() > MathF.Min(max.X - min.X, max.Y - min.Y) / 2f && !OverSomethingDrawn(mouse, scale)))
                && !mouseOverButton
                && !mouseOverClock
                && plugin.HudBarSystem.MayCapture())
            {
                ImGui.SetNextFrameWantCaptureMouse(true);
                LockCursor(true);
                if (ImGui.IsMouseClicked(ImGuiMouseButton.Left) && !menuOpen)
                    pendingMapToggle = true;

                var wheel = ImGui.GetIO().MouseWheel;
                if (wheel != 0f)
                {
                    if (hideActive)
                        ownZoomNotches = Math.Clamp(ownZoomNotches + (wheel > 0f ? 1 : -1), -4, 4);
                    else
                        pendingZoom = Math.Clamp(pendingZoom + (wheel > 0f ? 1 : -1), -4, 4);
                }
            }
        }
    }

    private bool menuOpen;
    private bool menuJustOpened;
    private Vector2 menuPos;
    private Vector2 menuPivot;
    private Vector2 menuSize;

    // The small menu of the right click, drawn the way the menu of the damage meter is (the clicks are read straight from the mouse over the row).
    private void DrawMenu()
    {
        if (!menuOpen)
            return;

        var picked = false;
        var pickedLock = false;
        MinimapClock? chosenClock = null;
        bool hovered;

        using (new ThemeScope(plugin.Configuration))
        {
            var screen = ImGui.GetMainViewport();
            var min = menuPos - menuPivot * menuSize;
            var lowest = screen.Pos;
            var highest = screen.Pos + screen.Size - menuSize;
            min = new Vector2(
                MathF.Max(lowest.X, MathF.Min(min.X, MathF.Max(lowest.X, highest.X))),
                MathF.Max(lowest.Y, MathF.Min(min.Y, MathF.Max(lowest.Y, highest.Y))));
            ImGui.SetNextWindowPos(min + menuPivot * menuSize, ImGuiCond.Always, menuPivot);
            var flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings
                        | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar;

            if (ImGui.Begin("##nui_minimap_menu", flags))
            {
                bool Row(string text)
                {
                    var hit = ImGui.Selectable(text, false);
                    return hit | (ImGui.IsMouseClicked(ImGuiMouseButton.Left) && !menuJustOpened
                                  && ImGui.IsMouseHoveringRect(ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), false));
                }

                pickedLock = Row(northLocked ? "Unlock the compass##minimap_menu_lock" : "Lock the compass##minimap_menu_lock");
                picked = pickedLock;

                // The two clocks that are not the one on the map (when the clock is on), to change straight to one of them.
                var current = plugin.Configuration.Minimap;
                if (current.TimeEnabled)
                {
                    foreach (var kind in new[] { MinimapClock.Eorzea, MinimapClock.Local, MinimapClock.Server })
                    {
                        if (kind != current.TimeKind && Row($"{ClockName(kind)}##minimap_menu_{kind}"))
                        {
                            chosenClock = kind;
                            picked = true;
                        }
                    }
                }
            }

            hovered = ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows)
                      || ImGui.IsMouseHoveringRect(ImGui.GetWindowPos(), ImGui.GetWindowPos() + ImGui.GetWindowSize(), false);
            if (hovered)
            {
                ImGui.SetNextFrameWantCaptureMouse(true);
                LockCursor(true);
            }

            menuSize = ImGui.GetWindowSize();
            ImGui.End();
        }

        if (pickedLock)
            wantNorthLocked = !northLocked;

        if (chosenClock is { } clock)
        {
            plugin.Configuration.Minimap.TimeKind = clock;
            plugin.RequestSave();
        }

        // It closes after a pick, with Escape, or with a click anywhere else (the click that opened it does not count).
        if (picked || ImGui.IsKeyPressed(ImGuiKey.Escape)
            || (!menuJustOpened && !hovered && (buttonPressedNow || ImGui.IsMouseClicked(ImGuiMouseButton.Left) || ImGui.IsMouseClicked(ImGuiMouseButton.Right))))
            menuOpen = false;

        menuJustOpened = false;
    }

    // The text colour of the whole interface (the global one), not a white of its own.
    private static uint TextColor => ImGui.GetColorU32(GlobalColors.Current.Text);
    private static readonly uint TextEdge = Pack(0f, 0f, 0f, 0.75f);

    // A click on the clock changes to the next clock, in the order of the game's server info bar (ET, LT, ST). The right click is left to the map's own menu, which
    // has the other two clocks. The click does not open the big map.
    private void HandleClock(MinimapSettings settings, float scale, Vector2 mouse)
    {
        clockLit = false;
        if (!settings.TimeEnabled || !clockVisible || menuOpen)
            return;

        var pad = new Vector2(3f * scale);
        var boxMin = clockMin - pad;
        var boxMax = clockMax + pad;
        var over = mouse.X >= boxMin.X && mouse.X <= boxMax.X && mouse.Y >= boxMin.Y && mouse.Y <= boxMax.Y
                   && !plugin.GameCover.Contains(mouse) && !ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow);
        if (!over || !plugin.HudBarSystem.MayCapture())
            return;

        mouseOverClock = true;
        clockLit = true;
        ImGui.SetNextFrameWantCaptureMouse(true);
        LockCursor(true);

        ImGui.GetBackgroundDrawList().AddRectFilled(boxMin, boxMax, Pack(1f, 1f, 1f, 0.12f), 3f * scale);

        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            settings.TimeKind = settings.TimeKind == MinimapClock.Eorzea ? MinimapClock.Local : settings.TimeKind == MinimapClock.Local ? MinimapClock.Server : MinimapClock.Eorzea;
            plugin.RequestSave();
        }
    }

    private static string ClockName(MinimapClock kind) => kind == MinimapClock.Eorzea ? "Eorzea time (ET)" : kind == MinimapClock.Local ? "Local time (LT)" : "Server time (ST)";

    // The place of the NahjaUI icon: a point of the map and the same point of the icon, and an offset (like the texts).
    private static (Vector2 Min, Vector2 Max) ButtonRect(MinimapSettings settings, Vector2 min, Vector2 max, float scale)
    {
        var label = settings.Button;
        var side = MathF.Max(8f, label.Size) * scale;
        var box = new Vector2(side, side);
        var anchor = min + (max - min) * label.Anchor.Fraction() + new Vector2(label.OffsetX, label.OffsetY) * scale;
        var origin = anchor - box * label.Anchor.Fraction();
        return (origin, origin + box);
    }

    private void DrawButton(ImDrawListPtr drawList, MinimapSettings settings, Vector2 min, Vector2 max, float scale)
    {
        if (settings.Button.Mode == MinimapTextMode.MouseOver && !mouseOverMap && !buttonLit)
            return;

        var (boxMin, boxMax) = ButtonRect(settings, min, max, scale);
        if (buttonLit)
            drawList.AddRectFilled(boxMin - new Vector2(2f * scale), boxMax + new Vector2(2f * scale), Pack(1f, 1f, 1f, 0.16f), 4f * scale);

        NahjaMark.Draw(drawList, boxMin, boxMax.X - boxMin.X, crisp: true);
    }

    // Mouse over the icon: a note says what the clicks do, the left click opens or closes the NahjaUI window and the right click turns unlock mode on or off (what the
    // entry of the server info bar does). The click is taken from the game and does not open the big map.
    private void HandleButton(MinimapSettings settings, Vector2 min, Vector2 max, float scale, Vector2 mouse, bool rightPressed)
    {
        // The icon is drawn before this runs, so it lights up with what this found the frame before.
        buttonLit = false;
        if (!settings.ButtonEnabled || menuOpen)
            return;

        var (boxMin, boxMax) = ButtonRect(settings, min, max, scale);
        var visible = settings.Button.Mode == MinimapTextMode.Always || mouseOverMap
                      || (mouse.X >= boxMin.X && mouse.X <= boxMax.X && mouse.Y >= boxMin.Y && mouse.Y <= boxMax.Y);
        var over = visible && mouse.X >= boxMin.X && mouse.X <= boxMax.X && mouse.Y >= boxMin.Y && mouse.Y <= boxMax.Y
                   && !plugin.GameCover.Contains(mouse) && !ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow);
        if (!over || !plugin.HudBarSystem.MayCapture())
            return;

        mouseOverButton = true;
        buttonLit = true;
        ImGui.SetNextFrameWantCaptureMouse(true);
        LockCursor(true);

        using (new ThemeScope(plugin.Configuration))
        {
            ImGui.BeginTooltip();
            ImGui.TextUnformatted("NahjaUI");
            ImGui.TextUnformatted("Left click: open or close the window.");
            ImGui.TextUnformatted("Right click: unlock mode, to move the elements on screen.");
            ImGui.EndTooltip();
        }

        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            plugin.ToggleMainUi();

        if (rightPressed || ImGui.IsMouseClicked(ImGuiMouseButton.Right))
        {
            if (plugin.Layout.UnlockMode)
                plugin.Layout.RequestExitUnlock();
            else
                plugin.Layout.UnlockMode = true;
        }
    }

    // A text that stays on the map, with the icon of the game before it when there is one (they go together as one block): the point of the map and the same
    // point of the block are put together, then the offset moves it (Y counts downwards, as saved everywhere).
    private bool weatherIconShown;
    private Vector2 weatherIconMin;
    private Vector2 weatherIconMax;

    private void DrawLabelOnMap(ImDrawListPtr drawList, MinimapLabel label, string text, OverlayFont font, Vector2 min, Vector2 max, float scale, uint iconId = 0, float iconPx = 0f,
        MinimapGrow? grow = null, float lineGapPx = 2f, bool forceShow = false)
    {
        labelDrawn = false;
        if (label.Mode == MinimapTextMode.Hidden || (label.Mode == MinimapTextMode.MouseOver && !mouseOverMap && !forceShow) || (text.Length == 0 && iconId == 0))
            return;

        using var face = plugin.Fonts.PushCap(font, label.Size * scale / UiScale.Overlay);
        var lines = text.Length > 0 ? text.Split('\n') : Array.Empty<string>();
        var widths = new float[lines.Length];
        var lineHeight = 0f;
        var textWidth = 0f;
        for (var i = 0; i < lines.Length; i++)
        {
            var measured = face.Measure(lines[i]);
            widths[i] = measured.X;
            lineHeight = MathF.Max(lineHeight, measured.Y);
            textWidth = MathF.Max(textWidth, measured.X);
        }

        var lineGap = MathF.Round(Math.Max(0f, lineGapPx) * scale);
        var size = lines.Length > 0 ? new Vector2(textWidth, lines.Length * lineHeight + (lines.Length - 1) * lineGap) : Vector2.Zero;
        var iconSize = iconId != 0 ? iconPx * scale : 0f;
        var gap = iconId != 0 && text.Length > 0 ? 3f * scale : 0f;
        var box = new Vector2(size.X + iconSize + gap, MathF.Max(size.Y, iconSize));
        var anchor = min + (max - min) * label.Anchor.Fraction() + new Vector2(label.OffsetX, label.OffsetY) * scale;
        var origin = anchor - box * label.Anchor.Fraction();

        // A text that says which way it grows has its first line at the point (down) or its last line at the point (up), whatever the point is.
        if (grow is { } direction)
            origin.Y = direction == MinimapGrow.Down ? anchor.Y : anchor.Y - box.Y;

        lastLabelMin = origin;
        lastLabelMax = origin + box;
        labelDrawn = true;

        // With only the icon, its name shows in the box of the mouse when the cursor is over it.
        if (lines.Length == 0 && iconId != 0)
        {
            weatherIconShown = true;
            weatherIconMin = origin;
            weatherIconMax = origin + box;
        }

        if (iconId != 0)
            DrawIcon(drawList, iconId, origin + new Vector2(iconSize / 2f, box.Y / 2f), iconSize);

        // Each line is aligned like the anchor: to the left, centred or to the right of the block.
        var top = origin.Y + (box.Y - size.Y) / 2f;
        for (var i = 0; i < lines.Length; i++)
        {
            var x = origin.X + iconSize + gap + (textWidth - widths[i]) * label.Anchor.Fraction().X;
            face.Draw(drawList, new Vector2(x, top + i * (lineHeight + lineGap)), lines[i], TextColor, TextEdge);
        }
    }

    // The letters of the compass around the edge of the map, turning with the camera (north is where the north of the picture of the zone points).
    private void DrawCompass(ImDrawListPtr drawList, MinimapSettings settings, Vector2 min, Vector2 max, float scale)
    {
        if (settings.Compass == MinimapCompassMode.None || (settings.CompassShow == MinimapTextMode.MouseOver && !mouseOverMap))
            return;

        var cos = MathF.Cos(mapImageTurn);
        var sin = MathF.Sin(mapImageTurn);
        var north = new Vector2(sin, -cos);
        var east = new Vector2(cos, sin);

        var center = (min + max) / 2f;
        var half = MathF.Min(max.X - min.X, max.Y - min.Y) / 2f;
        var square = settings.Square && customDraw;

        using var face = plugin.Fonts.PushCap(CompassFont, settings.CompassSize * scale / UiScale.Overlay);

        void Letter(string text, Vector2 direction, uint color)
        {
            var edge = square ? OuterDistance(direction, half, MathF.Min(CornerRadius(scale), half)) : half * (156f / 176f);
            var position = center + direction * (edge + settings.CompassOffset * scale);
            face.Draw(drawList, position - face.Measure(text) / 2f, text, color, TextEdge);
        }

        Letter("N", north, settings.CompassNorthRed ? NorthColor : TextColor);
        if (settings.Compass == MinimapCompassMode.AllFour)
        {
            Letter("E", east, TextColor);
            Letter("S", -north, TextColor);
            Letter("W", -east, TextColor);
        }
    }

    // Colour as the packed value the draw lists take (red in the lowest byte), without needing a frame to be running.
    private static uint Pack(float r, float g, float b, float a) =>
        ((uint)(a * 255f) << 24) | ((uint)(b * 255f) << 16) | ((uint)(g * 255f) << 8) | (uint)(r * 255f);

    private static readonly uint NorthColor = Pack(0.93f, 0.30f, 0.12f, 1f);
    private static readonly uint FrameColor = Pack(0.06f, 0.07f, 0.09f, 0.96f);
    private static readonly uint LineColor = Pack(0.80f, 0.84f, 0.90f, 0.35f);

    // The corners are as round as every other frame of the plugin (the corner rounding of the Appearance page).
    private static float CornerRadius(float scale) => MathF.Max(0f, GlobalColors.Current.Rounding) * scale;

    private static void DrawSquareFrame(ImDrawListPtr drawList, Vector2 min, Vector2 max, float scale, float radius)
    {
        var border = 3f * scale;
        var half = border / 2f;

        drawList.AddRect(min - new Vector2(half), max + new Vector2(half), FrameColor, radius + half, ImDrawFlags.None, border);
        drawList.AddRect(min + new Vector2(0.5f), max - new Vector2(0.5f), LineColor, radius, ImDrawFlags.None, 1f);
    }

    // The game's window shows the zone only inside a circle. The rest of the square (the four corners and the bits along the sides) is painted here with the same picture
    // of the zone, in the same place and scale, so the round map (with its markers, which stay the game's) is the middle of a square map with rounded corners.
    private void FillCorners(ImDrawListPtr drawList, Vector2 min, Vector2 max, float cornerRadius, bool whole)
    {
        // The picture of the zone, if the game's file is loaded already (it loads in the background the first time).
        if (!Plugin.TextureProvider.GetFromGame(mapTexturePath).TryGetWrap(out var wrap, out _) || wrap == null)
        {
            // Not loaded yet: a dark background in the shape of the map until it comes.
            if (whole)
                drawList.AddRectFilled(min, max, Pack(0.10f, 0.11f, 0.13f, 1f), MathF.Min(cornerRadius, MathF.Min(max.X - min.X, max.Y - min.Y) / 2f));

            return;
        }

        var texture = wrap.Handle;
        var tint = mapImageTint;
        var neutral = mapAdd == (0, 0, 0) && mapMultiply == (100, 100, 100);
        if (neutral)
        {
            tint = 0xFFFFFFFFu;
        }
        else
        {
            var key = $"{mapTexturePath}|{mapAdd}|{mapMultiply}";
            lock (correctionLock)
            {
                if (pendingMap != null)
                {
                    correctedMap?.Dispose();
                    correctedMap = pendingMap;
                    correctedKey = pendingKey;
                    pendingMap = null;
                }
            }

            if (correctedMap != null && correctedKey == key)
            {
                texture = correctedMap.Handle;
                tint = 0xFFFFFFFFu;
            }
            else
            {
                StartCorrection(wrap, key);
            }
        }

        var center = (min + max) / 2f;
        var half = MathF.Min(max.X - min.X, max.Y - min.Y) / 2f;

        // The game's round map does not touch the sides of its box: its circle is 156 of the 176 units of the box (the size of the window's collision). A hair
        // inside that circle so that the pictures overlap and no line of the game's edge is left.
        // When NahjaUI draws the whole map there is no game circle in the middle: the picture goes from the centre.
        var inner = whole ? 0f : half * (156f / 176f) - 1.5f;
        var corner = MathF.Min(cornerRadius, half);

        const int steps = 28;
        for (var quadrant = 0; quadrant < 4; quadrant++)
        {
            var start = MathF.PI / 2f * quadrant;
            var previousInner = default(Vector2);
            var previousOuter = default(Vector2);

            for (var i = 0; i <= steps; i++)
            {
                var angle = start + MathF.PI / 2f * i / steps;
                var direction = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                var innerPoint = center + direction * inner;
                var outerPoint = center + direction * OuterDistance(direction, half, corner);

                if (i > 0)
                    DrawPiece(drawList, texture, tint, previousOuter, outerPoint, innerPoint, previousInner);

                previousInner = innerPoint;
                previousOuter = outerPoint;
            }
        }
    }

    /// <summary>Debug: draws the icons that the data of the game says there are (a ring each) over the ones the window drew, and logs what does not match.</summary>
    internal static bool CompareData;

    // The icons of the minimap from the data of the game, only the sources that are known (see the Project doc "minimapa-fuentes-de-datos"): the fixed markers of the agent of the
    // map and the quest marks of the NPCs (their nameplate icon, translated by the sheet of event icons). Anything else is not here until its source is known.
    private unsafe List<(uint Icon, Vector2 Spot, string Source, float Turn)> CollectData(Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player, FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentMap* agent,
        Vector2 center, float pixelsPerYalm, SortedSet<string> noMapIcon)
    {
        var cos = MathF.Cos(mapImageTurn);
        var sin = MathF.Sin(mapImageTurn);
        var data = new List<(uint Icon, Vector2 Spot, string Source, float Turn)>();
        Vector2 Spot(float worldX, float worldZ)
        {
            var flat = new Vector2(worldX - player.Position.X, worldZ - player.Position.Z) * pixelsPerYalm;
            return center + new Vector2(flat.X * cos - flat.Y * sin, flat.X * sin + flat.Y * cos);
        }

        var mini = agent->MiniMapMarkers;
        for (var i = 0; i < Math.Min((int)agent->MiniMapMarkerCount, mini.Length); i++)
        {
            var marker = mini[i];
            if (marker.MapMarker.IconId != 0)
                data.Add((marker.MapMarker.IconId, Spot(marker.MapMarker.X / 16f, marker.MapMarker.Y / 16f), $"agent {i} ({FixedMarkerName(marker.DataType, marker.DataKey, marker.MapMarker.IconId)})", 0f));
        }

        // The markers of the events of the map (the plots of the housing districts and the like): world position and icon in AgentMap.EventMarkers; only those of this map
        // (the list also holds other maps). Same place formula as the rest; whether it matches the window to the pixel is still to be checked (a first look gave about 6 % of difference).
        try
        {
            for (var i = 0; i < agent->EventMarkers.Count && i < 200; i++)
            {
                var marker = agent->EventMarkers[i];
                if (marker.IconId != 0 && marker.MapId == agent->CurrentMapId)
                    data.Add((marker.IconId, Spot(marker.Position.X, marker.Position.Z), $"event {i}", 0f));
                // A FATE that an NPC has to start comes with map 0 (as the events of other zones do), so it is told apart by its territory, which the marker carries.
                // If the game leaves that empty, this adds nothing and the copy of the window (PvpPlayerIcons) is what is drawn.
                else if (marker.IconId != 0 && marker.MapId == 0 && marker.MarkerType == 1 && marker.Radius <= 0f && marker.TerritoryTypeId != 0 && marker.TerritoryTypeId == agent->CurrentTerritoryId)
                    data.Add((marker.IconId, Spot(marker.Position.X, marker.Position.Z), $"fatestart {FateName(marker.DataId)}", 0f));
            }
        }
        catch
        {
            // A debug-grade read of the game's list: a failure draws nothing.
        }

        // The arrows of the exits (icon 60457): the "warp" markers of the agent. Verified against the window: same place as any marker, and the arrow turns by
        // its "scale" taken as degrees plus the turn of the picture (6 of 6 markers, error under 0.002 radians).
        var warp = agent->WarpMarkers;
        for (var i = 0; i < Math.Min((int)agent->WarpMarkerCount, warp.Length); i++)
        {
            var marker = warp[i];
            if (marker.IconId != 0)
                data.Add((marker.IconId, Spot(marker.X / 16f, marker.Y / 16f), $"warp {i}", marker.Scale * MathF.PI / 180f + mapImageTurn));
        }

        foreach (var obj in Plugin.ObjectTable)
        {
            if (obj is null || obj.Address == player.Address)
                continue;

            if (obj.ObjectKind != Dalamud.Game.ClientState.Objects.Enums.ObjectKind.EventNpc && obj.ObjectKind != Dalamud.Game.ClientState.Objects.Enums.ObjectKind.BattleNpc)
                continue;

            // The pet of the player (a battle NPC of the kind "pet" whose owner is the player). Verified against the window in three dumps: the own pet has this icon and
            // the pets of other players (three of them, one right next to it) have none.
            if (obj.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.BattleNpc && obj.SubKind == PetSubKind && obj.OwnerId == player.EntityId)
                data.Add((PetIcon, Spot(obj.Position.X, obj.Position.Z), $"pet {obj.Name}", 0f));

            var icon = ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)obj.Address)->NamePlateIconId;
            if (icon == 0)
                continue;

            // The icon over the head of a NPC is not the one of the minimap: the game's sheet of event icons says which minimap icon goes with each (none for some: the shops).
            if (NameplateToMapIcon().TryGetValue(icon, out var mapIcon))
                data.Add((mapIcon, Spot(obj.Position.X, obj.Position.Z), $"npc {NpcLabel(obj.BaseId, obj.Name.ToString())} (nameplate {icon})", 0f));
            else
                noMapIcon.Add($"{icon} {obj.Name}");
        }

        return data;
    }

    /// <summary>Debug: until this moment (Environment.TickCount64), every frame writes what the window shows for the flag and the party members (inside the map or at its edge) and how far they are.</summary>
    internal static long EdgeRecordUntil;

    /// <summary>Debug: what the recording says (the name of the file it saved).</summary>
    internal static string EdgeRecordMessage = string.Empty;

    private static long edgeRecordStart;
    private static readonly List<string> edgeLog = new();

    internal static void StartEdgeRecord()
    {
        edgeLog.Clear();
        edgeRecordStart = Environment.TickCount64;
        EdgeRecordUntil = edgeRecordStart + 10000;
        EdgeRecordMessage = "Recording for 10 seconds...";
    }

    // Debug: one line per frame while recording. It is how the distance at which the game moves a marker to the edge of the map is learned: the distance in units of the window
    // (yalms times the scale of the map's picture) with what the window shows for it (a marker inside the map, or one at the edge). Only reads.
    private unsafe void RecordEdgeFrame(AtkUldManager* manager)
    {
        if (EdgeRecordUntil == 0)
            return;

        var now = Environment.TickCount64;
        if (now >= EdgeRecordUntil)
        {
            try
            {
                var folder = System.IO.Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "debug-icons");
                System.IO.Directory.CreateDirectory(folder);
                var name = $"edge-record_{DateTime.Now:HHmmss}.txt";
                System.IO.File.WriteAllLines(System.IO.Path.Combine(folder, name), edgeLog);
                EdgeRecordMessage = $"Saved: {name} ({edgeLog.Count} frames)";
            }
            catch (Exception exception)
            {
                EdgeRecordMessage = $"Could not save: {exception.Message}";
            }

            EdgeRecordUntil = 0;
            return;
        }

        var agent = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentMap.Instance();
        if (agent == null || Plugin.ObjectTable.LocalPlayer is not { } player)
            return;

        var scale = 0f;
        int flagIn = 0, flagEdge = 0, partyIn = 0, partyEdge = 0;
        var count = Math.Min((int)manager->NodeListCount, 200);
        for (var i = 0; i < count; i++)
        {
            var node = manager->NodeList[i];
            if (node == null)
                continue;

            if (node->NodeId == 6 && (int)node->Type == 2)
                scale = MathF.Abs(node->ScaleX);

            var edge = (int)node->Type == 1001;
            if ((!edge && (int)node->Type != 1004) || !node->IsVisible())
                continue;

            var component = ((AtkComponentNode*)node)->Component;
            if (component == null)
                continue;

            var inner = &component->UldManager;
            for (var j = 0; j < Math.Min((int)inner->NodeListCount, 30); j++)
            {
                var child = inner->NodeList[j];
                if (child == null || child->NodeId != 3 || !ReadSprite(child, 1f, 1f, 0f, out var sprite))
                    continue;

                if (sprite.IconId == 60561)
                    _ = edge ? flagEdge++ : flagIn++;
                else if (sprite.IconId == PartyIcon)
                    _ = edge ? partyEdge++ : partyIn++;
            }
        }

        var line = new StringBuilder();
        line.Append($"{now - edgeRecordStart} ms  scale {scale:0.###}  player {player.Position.X:0.0},{player.Position.Z:0.0}  ");
        var flags = agent->FlagMapMarkers;
        if (agent->FlagMarkerCount > 0 && flags[0].TerritoryId == agent->CurrentTerritoryId && flags[0].MapId == agent->CurrentMapId)
        {
            var distance = MathF.Sqrt(MathF.Pow(flags[0].MapMarker.X / 16f - player.Position.X, 2) + MathF.Pow(flags[0].MapMarker.Y / 16f - player.Position.Z, 2));
            line.Append($"flag {distance:0.0} yalms = {distance * scale:0.0} units  window: {(flagIn > 0 ? "INSIDE" : flagEdge > 0 ? "EDGE" : "none")}  ");
        }
        else
        {
            line.Append("flag none  ");
        }

        line.Append($"party window: inside {partyIn}, edge {partyEdge}  members (units):");
        var ownName = player.Name.ToString();
        foreach (var member in Plugin.PartyList)
        {
            if (member.Name.ToString() == ownName || member.Territory.RowId != (uint)Plugin.ClientState.TerritoryType)
                continue;

            var distance = MathF.Sqrt(MathF.Pow(member.Position.X - player.Position.X, 2) + MathF.Pow(member.Position.Z - player.Position.Z, 2));
            line.Append($" {distance * scale:0.0}");
        }

        edgeLog.Add(line.ToString());
    }

    private const uint FlagIcon = 60561;   // The red flag the player puts on the map.

    // The direction the game gives to a marker at the edge: atan2(dx, -dz) plus the turn of the picture (the offset is from the place the object would have on the map, already turned).
    // Is this arrow at the edge pointing at a FATE that NahjaUI's map already shows (same direction, within about three degrees)?
    private bool EdgeOfSeenFate(float angle)
    {
        foreach (var seen in fateSeenAngles)
        {
            var difference = MathF.Abs(MathF.IEEERemainder(angle - seen, MathF.Tau));
            if (difference < 0.05f)
                return true;
        }

        return false;
    }

    private static float EdgeAngle(Vector2 fromCenter) => MathF.Atan2(fromCenter.X, -fromCenter.Y);

    // How far from the middle of the square the frame is along a direction (the direction is a unit vector, half the side of the square).
    private static float EdgeDistance(Vector2 direction, float half) => half / MathF.Max(MathF.Abs(direction.X), MathF.Abs(direction.Y));

    // How far (units of the window; a unit is addonScale pixels) inside the frame the icon of a marker at the edge sits: the game puts the icon of a member of the party at 68 on
    // its round map (visible radius 78, so 10 in) and the icon of the flag at 54 (24 in). The same distances are kept
    // from the frame of the square: a marker is drawn at its place on the map until its icon would pass them, and from then on it stays on the line, in its direction.
    // This is NahjaUI's own rule (the game's is a circle of 66 units, measured and recorded 23:30), chosen so the markers go as far as the bigger square allows.
    private const float PartyInset = 16f;   // Half the size of the icon at the edge (32 units): it touches the frame, like the letters of the compass with a distance of 0.
    private const float FlagInset = 10f;   // Half the size of the flag at the edge (20 units).

    // The other members of the party and the flag, from the data. Verified against the window: the party icons are the other members (to under 0.06 units, 7 and 5 of them), the
    // flag has the place the window gave it (error 0). The ones whose icon fits on the map go to inside (with the name), the others go to edgeData (icon, angle, is the flag).
    private unsafe void CollectGroup(Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player, FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentMap* agent,
        Vector2 center, float pixelsPerYalm, float half, List<(uint Icon, Vector2 Spot, string Label)> inside)
    {
        var cos = MathF.Cos(mapImageTurn);
        var sin = MathF.Sin(mapImageTurn);
        Vector2 Spot(float worldX, float worldZ)
        {
            var flat = new Vector2(worldX - player.Position.X, worldZ - player.Position.Z) * pixelsPerYalm;
            return center + new Vector2(flat.X * cos - flat.Y * sin, flat.X * sin + flat.Y * cos);
        }

        void Place(uint icon, Vector2 spot, string label, bool isFlag)
        {
            var offset = spot - center;
            var angle = EdgeAngle(offset);
            var reach = MathF.Max(half - (isFlag ? FlagInset : PartyInset) * addonScale, 0f);   // The square where the whole icon fits.
            if (MathF.Abs(offset.X) > reach || MathF.Abs(offset.Y) > reach)
                edgeData.Add((icon, angle, isFlag, label));
            else
                inside.Add((icon, spot, label));
        }

        var ownName = player.Name.ToString();
        foreach (var member in Plugin.PartyList)
        {
            if (member.Name.ToString() == ownName || member.Territory.RowId != (uint)Plugin.ClientState.TerritoryType)
                continue;

            // The name shown is the one of streamer mode when it is on, as everywhere else in NahjaUI.
            Place(PartyIcon, Spot(member.Position.X, member.Position.Z), NahjaUI.Game.StreamerMode.Name(member.Name.ToString(), true, member.EntityId), false);
        }

        // Only when the flag is on this map.
        var flags = agent->FlagMapMarkers;
        for (var i = 0; i < Math.Min((int)agent->FlagMarkerCount, flags.Length); i++)
        {
            var flag = flags[i];
            if (flag.MapMarker.IconId == 0 || flag.TerritoryId != agent->CurrentTerritoryId || flag.MapId != agent->CurrentMapId)
                continue;

            Place(flag.MapMarker.IconId, Spot(flag.MapMarker.X / 16f, flag.MapMarker.Y / 16f), string.Empty, true);
        }
    }

    // The markers at the edge: the icon, the angle (clockwise from up) of its direction and whether it is the flag.
    private readonly List<(uint Icon, float Angle, bool Flag, string Label)> edgeData = new();

    // What is drawn of a marker at the edge: only its icon (the icon of a member 1.6 times its size and half transparent; the icon of the flag normal). The disc and the arrow that
    // the window's pieces also have were tried (23:59-00:11) and came out as a rectangle of the texture next to the icon in the video of the game: they are not drawn.

    private void DrawEdgeMarkers(ImDrawListPtr drawList, Vector2 center, float half)
    {
        var unit = addonScale;
        foreach (var edge in edgeData)
        {
            var direction = Direction(edge.Angle);
            // On the square of the frame, shrunk by half the icon on every side (not along the ray: that left the corners emptier than the sides), so it runs along the frame
            // all the time, in the middle of a side or in a corner.
            var inset = (edge.Flag ? FlagInset : PartyInset) * unit;
            var spot = direction * EdgeDistance(direction, half);
            var reach = MathF.Max(half - inset, 0f);
            spot = new Vector2(Math.Clamp(spot.X, -reach, reach), Math.Clamp(spot.Y, -reach, reach));
            var size = edge.Flag ? 20f * unit : 20f * 1.6f * unit;
            if (edge.Flag)
            {
                // The game's flag at the edge is the red arrow (piece 22 of its texture, 24 x 24) on the circle, and the icon of the flag 14 units inside it (the node of the window
                // puts the arrow at 68 from the middle and the icon at 54: seen in the dumps of 11:34 and 22:55). Here the arrow goes on the frame and the icon follows it inside.
                var arrowReach = MathF.Max(half - 12f * unit, 0f);
                var arrowSpot = direction * EdgeDistance(direction, half);
                arrowSpot = new Vector2(Math.Clamp(arrowSpot.X, -arrowReach, arrowReach), Math.Clamp(arrowSpot.Y, -arrowReach, arrowReach));
                DrawSprite(drawList, new MapSprite(0, "ui/uld/NaviMap_hr1.tex", new Vector4(424f, 96f, 24f, 24f), center + arrowSpot, new Vector2(24f * unit), edge.Angle, 1f));
                spot = arrowSpot - direction * 14f * unit;
                DrawIcon(drawList, edge.Icon, center + spot, size);
            }
            else
                DrawIcon(drawList, edge.Icon, center + spot, size, 0f, 127f / 255f);

            if (edge.Label.Length > 0)
                hoverItems.Add((center + spot, edge.Label, size / 2f));
        }
    }

    private Dictionary<uint, uint>? nameplateToMapIcon;

    // Debug: for an icon the window draws and the data does not explain, finds the NPC under it and looks for the number of the icon inside the NPC's own memory
    // (as a 32 bit or a 16 bit number), to see whether the game keeps it in a field of the object. It only reads, and only inside the size of a character.
    private unsafe void ScanObjectForIcon(Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter player, Vector2 center, float pixelsPerYalm, MapSprite sprite, SortedSet<string> found)
    {
        const int Size = 0x1800;
        var cos = MathF.Cos(mapImageTurn);
        var sin = MathF.Sin(mapImageTurn);
        foreach (var obj in Plugin.ObjectTable)
        {
            if (obj is null || obj.Address == player.Address)
                continue;

            if (obj.ObjectKind != Dalamud.Game.ClientState.Objects.Enums.ObjectKind.EventNpc && obj.ObjectKind != Dalamud.Game.ClientState.Objects.Enums.ObjectKind.BattleNpc)
                continue;

            var flat = new Vector2(obj.Position.X - player.Position.X, obj.Position.Z - player.Position.Z) * pixelsPerYalm;
            var spot = center + new Vector2(flat.X * cos - flat.Y * sin, flat.X * sin + flat.Y * cos);
            if ((spot - sprite.Center).Length() > 4f)
                continue;

            var bytes = (byte*)obj.Address;
            var plate = ((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)obj.Address)->NamePlateIconId;
            var hits = new List<string>();
            for (var offset = 0; offset + 4 <= Size; offset += 2)
            {
                if (*(ushort*)(bytes + offset) == (ushort)sprite.IconId && sprite.IconId <= ushort.MaxValue)
                    hits.Add($"0x{offset:X} (16 bit)");

                if (offset % 4 == 0 && *(uint*)(bytes + offset) == sprite.IconId)
                    hits.Add($"0x{offset:X} (32 bit)");
            }

            found.Add($"object scan: window icon {sprite.IconId} is on \"{obj.Name}\" ({obj.ObjectKind}, nameplate {plate}): value found at {(hits.Count == 0 ? "no offset" : string.Join(", ", hits))}");
        }
    }

    // The NPCs that give leves are named by what they give in the game's tooltip ("Levemete", "Grand Company Leves"), not by their own name: their data in the sheet of NPCs
    // (ENpcBase) lists the events they hold, and one of them is a row of the sheet of leve assignments, whose Type is that text.
    private static readonly Dictionary<uint, string> npcLabels = new();

    private const uint GuildhestsText = 3165;   // "Guildhests" in the game's table of texts.

    private readonly List<(Vector2 Spot, string Label)> npcSpotList = new();
    private int npcSpotFrame = -1;
    private static readonly Dictionary<uint, string> npcTitles = new();

    private static string NpcTitle(uint baseId)
    {
        if (npcTitles.TryGetValue(baseId, out var known))
            return known;

        var title = string.Empty;
        try
        {
            if (Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.ENpcResident>() is { } residents && residents.TryGetRow(baseId, out var resident))
                title = resident.Title.ToString();
        }
        catch
        {
            title = string.Empty;
        }

        npcTitles[baseId] = title;
        return title;
    }

    // The NPC (a named event NPC) whose place on the map is under an icon that only the window draws, as the text the game shows for it, or null. The window's own place is turned
    // into NahjaUI's zoom first (it placed the icon for its zoom); the NPC's place is worked out like every marker of the data.
    private string? NpcLabelAt(Vector2 windowCenter, Vector2 min, Vector2 max, float iconPx)
    {
        if (Plugin.ObjectTable.LocalPlayer is not { } player)
            return null;

        var middle = (min + max) / 2f;
        var pixelsPerYalm = (mapDataOk ? mapSizeFactor : sizeFactor) * mapImageUnit;
        var frameNumber = ImGui.GetFrameCount();
        if (npcSpotFrame != frameNumber)
        {
            npcSpotFrame = frameNumber;
            npcSpotList.Clear();
            var cos = MathF.Cos(mapImageTurn);
            var sin = MathF.Sin(mapImageTurn);
            foreach (var obj in Plugin.ObjectTable)
            {
                if (obj is null || obj.ObjectKind != Dalamud.Game.ClientState.Objects.Enums.ObjectKind.EventNpc)
                    continue;

                var name = obj.Name.ToString();
                if (name.Length == 0)
                    continue;

                var flat = new Vector2(obj.Position.X - player.Position.X, obj.Position.Z - player.Position.Z) * pixelsPerYalm;
                var spot = middle + new Vector2(flat.X * cos - flat.Y * sin, flat.X * sin + flat.Y * cos);
                var title = NpcTitle(obj.BaseId);
                npcSpotList.Add((spot, NpcLabel(obj.BaseId, title.Length > 0 ? title : name)));
            }
        }

        var ratio = gameImageUnit > 0f ? mapImageUnit / gameImageUnit : 1f;
        var placed = middle + (windowCenter - middle) * ratio;
        string? best = null;
        var bestDistance = iconPx * 0.4f;
        foreach (var (spot, label) in npcSpotList)
        {
            var distance = (spot - placed).Length();
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = label;
            }
        }

        return best;
    }

    private static string NpcLabel(uint baseId, string name)
    {
        if (npcLabels.TryGetValue(baseId, out var known))
            return known.Length > 0 ? known : name;

        var label = string.Empty;
        try
        {
            var npcs = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.ENpcBase>();
            var assignments = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.GuildleveAssignment>();
            var guildhests = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.GuildOrderGuide>();
            var texts = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Addon>();
            if (npcs != null && assignments != null && npcs.TryGetRow(baseId, out var npc))
            {
                foreach (var data in npc.ENpcData)
                {
                    if (data.RowId != 0 && assignments.TryGetRow(data.RowId, out var assignment) && assignment.Type.ToString() is { Length: > 0 } type)
                    {
                        label = type;
                        break;
                    }

                    // The NPCs of the guildhests (Tiroro, a "Battlewarden"): one of their events is a row of the sheet of guildhest guides, and the game's tooltip says "Guildhests"
                    // (the text of that row of the table of texts of the game, Addon 3165).
                    if (data.RowId != 0 && guildhests != null && guildhests.HasRow(data.RowId) && texts != null && texts.TryGetRow(GuildhestsText, out var text) && text.Text.ToString() is { Length: > 0 } guildhest)
                    {
                        label = guildhest;
                        break;
                    }
                }
            }
        }
        catch
        {
            label = string.Empty;
        }

        npcLabels[baseId] = label;
        return label.Length > 0 ? label : name;
    }

    private Dictionary<uint, uint> NameplateToMapIcon()
    {
        if (nameplateToMapIcon != null)
            return nameplateToMapIcon;

        var map = new Dictionary<uint, uint>();
        var sheet = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.EventIconType>();
        if (sheet != null)
        {
            foreach (var row in sheet)
            {
                var range = Convert.ToUInt32(row.IconRange);
                for (uint i = 0; i < range; i++)
                {
                    if (row.NpcIconAvailable != 0 && row.MapIconAvailable != 0)
                        map[row.NpcIconAvailable + i] = row.MapIconAvailable + i;

                    if (row.NpcIconInvalid != 0 && row.MapIconInvalid != 0)
                        map[row.NpcIconInvalid + i] = row.MapIconInvalid + i;
                }
            }
        }

        nameplateToMapIcon = map;
        return map;
    }

    private uint luminaListedMap;

    private string compareSignature = string.Empty;
    private long compareLoggedAt;
    private bool eventIconsListed;

    // Where the icons of the minimap come from, worked out without the game's window: the fixed ones are in the agent of the map (AgentMap.MiniMapMarkers, in 16ths of a yalm
    // in the world's x and z), the quest marks over the NPCs are the icon of their nameplate; the player is the middle. A yalm on the picture is pixelsPerYalm pixels and the
    // picture is turned with the camera (the same as the FATEs below).
    private unsafe void DrawDataCompare(ImDrawListPtr drawList, Vector2 min, Vector2 max)
    {
        if (Plugin.ObjectTable.LocalPlayer is not { } player)
            return;

        var agent = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentMap.Instance();
        if (agent == null)
            return;

        var center = (min + max) / 2f;
        var cos = MathF.Cos(mapImageTurn);
        var sin = MathF.Sin(mapImageTurn);
        var pixelsPerYalm = (mapDataOk ? mapSizeFactor : sizeFactor) * mapImageUnit;
        var iconPx = 32f * addonScale;

        var noMapIcon = new SortedSet<string>();
        var data = CollectData(player, agent, center, pixelsPerYalm, noMapIcon);

        var inside = iconPx * 0.2f;
        var scanned = new SortedSet<string>();
        var lost = new List<string>();
        var matchedSprites = new bool[sprites.Count];
        drawList.PushClipRect(min, max, true);
        foreach (var item in data)
        {
            if (item.Spot.X < min.X || item.Spot.X > max.X || item.Spot.Y < min.Y || item.Spot.Y > max.Y)
                continue;

            var found = false;
            for (var i = 0; i < sprites.Count; i++)
            {
                if (sprites[i].IconId == item.Icon && (sprites[i].Center - item.Spot).Length() < inside)
                {
                    matchedSprites[i] = true;
                    found = true;
                    break;
                }
            }

            // Green: the window drew it there too. Red: the data says there is one and the window has none.
            drawList.AddCircle(item.Spot, iconPx * 0.5f, found ? Pack(0.2f, 1f, 0.3f, 0.9f) : Pack(1f, 0.15f, 0.15f, 1f), 24, 1.5f);
            if (!found)
                lost.Add($"data {item.Icon} {item.Source} at {item.Spot.X - center.X:0.0},{item.Spot.Y - center.Y:0.0} ({(item.Spot - center).Length() / pixelsPerYalm:0} yalms)");
        }

        // Yellow: the window drew it and the data does not know it (the player, the arrows at the edge, the party...).
        for (var i = 0; i < sprites.Count; i++)
        {
            if (matchedSprites[i] || sprites[i].IconId == 0 || sprites[i].IconId == FateFrameIcon
                || sprites[i].Center.X < min.X || sprites[i].Center.X > max.X || sprites[i].Center.Y < min.Y || sprites[i].Center.Y > max.Y)
                continue;

            drawList.AddCircle(sprites[i].Center, iconPx * 0.5f, Pack(1f, 0.85f, 0.1f, 0.9f), 24, 1.5f);
            ScanObjectForIcon(player, center, pixelsPerYalm, sprites[i], scanned);
            lost.Add($"window {sprites[i].IconId} at {sprites[i].Center.X - center.X:0.0},{sprites[i].Center.Y - center.Y:0.0} ({(sprites[i].Center - center).Length() / pixelsPerYalm:0} yalms)");
        }

        drawList.PopClipRect();

        // Only when something changes, and at most once a second.
        var signature = string.Join("|", lost.ConvertAll(l => l.Substring(0, Math.Min(l.Length, l.IndexOf(" at ", StringComparison.Ordinal)))));
        if (signature != compareSignature && Stopwatch.GetElapsedTime(compareLoggedAt).TotalSeconds >= 1)
        {
            compareSignature = signature;
            compareLoggedAt = Stopwatch.GetTimestamp();
            var report = new List<string>
            {
                $"{DateTime.Now:HH:mm:ss}  territory {agent->CurrentTerritoryId} map {agent->CurrentMapId}  player {player.Position.X:0.0},{player.Position.Z:0.0}  data {data.Count}, window {sprites.Count}, unmatched {lost.Count}"
            };
            foreach (var line in lost)
                report.Add("  " + line);

            if (noMapIcon.Count > 0)
                report.Add("  nameplate icons with no minimap icon (not drawn): " + string.Join("; ", noMapIcon));

            foreach (var line in scanned)
                report.Add("  " + line);

            // The quest marks the agent keeps apart (the leves, the guildhests, the quests that are not on a NPC that is near).
            try
            {
                var links = agent->MiniMapQuestLinkContainer;
                report.Add($"  quest links: {links.MarkerCount}");
                var markers = links.Markers;
                for (var i = 0; i < Math.Min((int)links.MarkerCount, markers.Length); i++)
                {
                    var link = markers[i];
                    report.Add($"    link {i}  valid {link.Valid}  quest {link.QuestId}  icon {link.IconId}  level {link.LevelId}  maps {link.SourceMapId}->{link.TargetMapId}  \"{link.TooltipText}\"");
                }
            }
            catch (Exception exception)
            {
                report.Add($"  could not read the quest links: {exception.Message}");
            }

            // The sheet that pairs the icon over a NPC with its minimap icon, whole, once: to see which rows the leves and the guildhests have (if any).
            if (!eventIconsListed)
            {
                eventIconsListed = true;
                try
                {
                    var icons = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.EventIconType>();
                    if (icons != null)
                    {
                        report.Add("  EventIconType rows: row  range  npc available  npc invalid  map available  map invalid");
                        foreach (var row in icons)
                            report.Add($"    {row.RowId}  {Convert.ToUInt32(row.IconRange)}  {row.NpcIconAvailable}  {row.NpcIconInvalid}  {row.MapIconAvailable}  {row.MapIconInvalid}");
                    }
                }
                catch (Exception exception)
                {
                    report.Add($"  could not read EventIconType: {exception.Message}");
                }
            }

            // The fixed markers of the map in the game's data files (the lines of the exits, the edge arrows...), once for each zone.
            if (agent->CurrentMapId != luminaListedMap)
            {
                luminaListedMap = agent->CurrentMapId;
                try
                {
                    var maps = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Map>();
                    var markers = Plugin.DataManager.GetSubrowExcelSheet<Lumina.Excel.Sheets.MapMarker>();
                    if (maps != null && markers != null && maps.TryGetRow(agent->CurrentMapId, out var mapRow) && markers.TryGetRow(mapRow.MapMarkerRange, out var rows))
                    {
                        report.Add($"  data files: map {agent->CurrentMapId}, marker range {mapRow.MapMarkerRange}, size factor {mapRow.SizeFactor}, offset {mapRow.OffsetX},{mapRow.OffsetY}");
                        foreach (var marker in rows)
                            report.Add($"    marker  icon {marker.Icon}  x,y {marker.X},{marker.Y}  type {marker.Type}  dataType {marker.DataType}");
                    }
                }
                catch (Exception exception)
                {
                    report.Add($"  could not read the markers of the data files: {exception.Message}");
                }
            }

            try
            {
                var folder = System.IO.Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "debug-icons");
                System.IO.Directory.CreateDirectory(folder);
                System.IO.File.AppendAllLines(System.IO.Path.Combine(folder, "minimap-compare.txt"), report);
            }
            catch
            {
                // A debug aid only.
            }
        }
    }

    /// <summary>Debug: the icons the data of the game explains are drawn from the data; the window's own sprite for them is left out. What the data does not explain is still the window's.</summary>
    internal static bool DrawFromData;

    private unsafe void DrawSprites(ImDrawListPtr drawList, Vector2 min, Vector2 max)
    {
        var fromData = new List<(uint Icon, Vector2 Spot, string Source, float Turn)>();
        var replaced = new int[sprites.Count];   // The data item that takes the place of each sprite of the window (-1: none), so the order the game draws them in is kept.
        Array.Fill(replaced, -1);
        var iconPx = 32f * addonScale;
        if ((DrawFromData || HideWindowTest) && Plugin.ObjectTable.LocalPlayer is { } player)
        {
            var agent = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentMap.Instance();
            if (agent != null)
            {
                var center = (min + max) / 2f;
                var pixelsPerYalm = (mapDataOk ? mapSizeFactor : sizeFactor) * mapImageUnit;
                fromData = CollectData(player, agent, center, pixelsPerYalm, new SortedSet<string>());
                for (var n = 0; n < fromData.Count; n++)
                {
                    var item = fromData[n];
                    for (var i = 0; i < sprites.Count; i++)
                    {
                        if (replaced[i] < 0 && sprites[i].IconId == item.Icon && (sprites[i].Center - item.Spot).Length() < iconPx * 0.2f)
                        {
                            replaced[i] = n;
                            break;
                        }
                    }
                }
            }
        }

        drawList.PushClipRect(min, max, true);
        var used = new bool[fromData.Count];

        // The big icons of the events of the map (the plots of the housing districts) go underneath everything else: they have no tooltip and would hide a letter box.
        var eventIcons = new HashSet<uint>();
        for (var n = 0; n < fromData.Count; n++)
        {
            if (fromData[n].Source.StartsWith("event ", StringComparison.Ordinal))
            {
                eventIcons.Add(fromData[n].Icon);
                used[n] = true;
                DrawIcon(drawList, fromData[n].Icon, fromData[n].Spot, iconPx, fromData[n].Turn);
            }
        }

        for (var i = 0; i < sprites.Count; i++)
        {
            if (sprites[i].IconId == PlayerIcon)
                continue;

            // The arrow at the edge (the leve or quest that is out of range): the window puts it on the edge of its round map; here it goes on the frame of the square, in the same direction.
            if (!float.IsNaN(sprites[i].EdgeAngle) && plugin.Configuration.Minimap.Square)
            {
                if (EdgeOfSeenFate(sprites[i].EdgeAngle))
                    continue;

                var edgeCenter = (min + max) / 2f;
                var edgeHalf = MathF.Min(max.X - min.X, max.Y - min.Y) / 2f;
                var direction = Direction(sprites[i].EdgeAngle);
                var reach = MathF.Max(edgeHalf - sprites[i].Size.X / 2f - 2f * addonScale, 0f);
                var spot = direction * EdgeDistance(direction, edgeHalf);
                spot = new Vector2(Math.Clamp(spot.X, -reach, reach), Math.Clamp(spot.Y, -reach, reach));
                DrawSprite(drawList, sprites[i] with { Center = edgeCenter + spot });
                continue;
            }

            // The other players of a Frontline (and the like): the game draws them only as nodes of its own window (AgentMap.MiniMapMarkers is empty there), so they are
            // taken from the window as they are, with the icon the game gives them (the game tells friends from enemies by the icon). The few that the data of the
            // events also knows are already drawn underneath, so a copy that sits on one of those is left out.
            if (replaced[i] < 0 && IsPvpMapIcon(sprites[i].IconId))
            {
                // The window placed it for its own zoom; NahjaUI's zoom is its own, so its distance from the middle is scaled by the difference (the size stays).
                var middle = (min + max) / 2f;
                var ratio = gameImageUnit > 0f ? mapImageUnit / gameImageUnit : 1f;
                var placed = sprites[i] with { Center = middle + (sprites[i].Center - middle) * ratio };
                var duplicated = false;
                for (var n = 0; n < fromData.Count && !duplicated; n++)
                    duplicated = fromData[n].Icon == sprites[i].IconId && (fromData[n].Spot - placed.Center).Length() < iconPx * 0.6f;

                if (!duplicated)
                {
                    DrawSprite(drawList, placed);
                    if (EventMarkerName(placed.IconId, (placed.Center - middle).Length() / ((mapDataOk ? mapSizeFactor : sizeFactor) * mapImageUnit)) is { Length: > 0 } name)
                        hoverItems.Add((placed.Center, name, iconPx / 2f));
                }

                continue;
            }

            if (replaced[i] >= 0 && fromData[replaced[i]].Source.StartsWith("event ", StringComparison.Ordinal))
                continue;   // Already drawn underneath.

            if (eventIcons.Contains(sprites[i].IconId))
                continue;   // The window's own copy of an icon of the events (its place may differ a little from the data's): the one drawn underneath is the one that counts.

            if (replaced[i] < 0 && HideWindowTest)
                continue;   // Test: only what the data explains is drawn.

            if (replaced[i] < 0)
            {
                DrawSprite(drawList, sprites[i]);

                // An icon that only the window draws (the data does not list it): when an NPC with a name stands right under it, the game's tooltip is that NPC's title
                // (the Gemstone Trader: Tepli's title in the sheet of NPC names). Only NPCs that are not the player, the party or a pet.
                if (sprites[i].IconId != 0 && float.IsNaN(sprites[i].EdgeAngle) && sprites[i].IconId != PlayerIcon && sprites[i].IconId != PartyIcon && sprites[i].IconId != PetIcon
                    && NpcLabelAt(sprites[i].Center, min, max, iconPx) is { Length: > 0 } npcTitle)
                    hoverItems.Add((sprites[i].Center, npcTitle, iconPx / 2f));
            }
            else
            {
                used[replaced[i]] = true;
                var item = fromData[replaced[i]];
                DrawIcon(drawList, item.Icon, item.Spot, iconPx, item.Turn);
            }
        }

        // What the window does not draw (the data knows markers beyond its range) goes under the player's arrow too.
        for (var n = 0; n < fromData.Count; n++)
        {
            if (!used[n])
                DrawIcon(drawList, fromData[n].Icon, fromData[n].Spot, iconPx, fromData[n].Turn);
        }

        // The members of the party and the flag: where they are on the map, or at the edge of the square when their icon would not fit.
        edgeData.Clear();
        var groupCenter = (min + max) / 2f;
        lastMapCenter = groupCenter;
        lastPixelsPerYalm = (mapDataOk ? mapSizeFactor : sizeFactor) * mapImageUnit;
        var groupHalf = MathF.Min(max.X - min.X, max.Y - min.Y) / 2f;
        var groupAgent = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentMap.Instance();
        if (groupAgent != null && Plugin.ObjectTable.LocalPlayer is { } groupPlayer)
        {
            var inside = new List<(uint Icon, Vector2 Spot, string Label)>();
            CollectGroup(groupPlayer, groupAgent, groupCenter, (mapDataOk ? mapSizeFactor : sizeFactor) * mapImageUnit, groupHalf, inside);
            foreach (var (icon, spot, label) in inside)
            {
                DrawIcon(drawList, icon, spot, iconPx);
                if (label.Length > 0)
                    hoverItems.Add((spot, label, iconPx / 2f));
            }
        }

        DrawEdgeMarkers(drawList, groupCenter, groupHalf);

        if (HideWindowTest)
        {
            foreach (var item in fromData)
            {
                if (LabelOf(item.Source) is { Length: > 0 } label)
                    hoverItems.Add((item.Spot, label, iconPx / 2f));
            }
        }

        // The markers of the FATEs go over the other icons (the pet and the like that stand on the player), under the arrow of the player.
        var fateIconPx = 32f * addonScale;
        foreach (var (spot, kindIcon) in fateMarkers)
        {
            // The frame of the game (the ring around the icon) is not drawn: the game uses it for a blinking glow that is not drawn here, and the ring alone looked like a second dotted line.
            if (kindIcon != 0)
                DrawIcon(drawList, kindIcon, spot, fateIconPx);
        }

        // The player's own arrow is always on top of everything else.
        for (var i = 0; i < sprites.Count; i++)
        {
            if (sprites[i].IconId == PlayerIcon)
                DrawSprite(drawList, sprites[i]);
        }

        drawList.PopClipRect();
    }

    // The name of a marker that only the window draws: the event marker of the agent with the same icon that is at the same distance from the player (the turn of the
    // picture does not matter for a distance). When the marker is a FATE (type 1) its data is the number of the FATE, and the name is the one of the game's table.
    private static unsafe string EventMarkerName(uint icon, float yalms)
    {
        try
        {
            var agent = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentMap.Instance();
            if (agent == null || Plugin.ObjectTable.LocalPlayer is not { } player)
                return string.Empty;

            var best = -1;
            var bestDifference = 2f;
            for (var i = 0; i < agent->EventMarkers.Count && i < 200; i++)
            {
                var marker = agent->EventMarkers[i];
                if (marker.IconId != icon || marker.MarkerType != 1)
                    continue;

                var difference = MathF.Abs(new Vector2(marker.Position.X - player.Position.X, marker.Position.Z - player.Position.Z).Length() - yalms);
                if (difference < bestDifference)
                {
                    best = i;
                    bestDifference = difference;
                }
            }

            if (best >= 0 && Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Fate>() is { } fates && fates.TryGetRow(agent->EventMarkers[best].DataId, out var fate))
                return fate.Name.ToString();
        }
        catch
        {
            // A read of the game's list: a failure gives no tooltip.
        }

        return string.Empty;
    }

    // One picture of the map: an icon of the game or a part of a texture of the game, turned if the game turns it.
    private static void DrawSprite(ImDrawListPtr drawList, MapSprite sprite)
    {
        ImTextureID handle;
        var uv0 = Vector2.Zero;
        var uv1 = Vector2.One;
        if (sprite.IconId != 0)
        {
            handle = Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(sprite.IconId)).GetWrapOrEmpty().Handle;
        }
        else
        {
            if (!Plugin.TextureProvider.GetFromGame(sprite.Path).TryGetWrap(out var wrap, out _) || wrap == null)
                return;

            handle = wrap.Handle;
            // The parts of the window's files are written for the normal size; the file "_hr1" is the double of it, so its parts are at twice their number.
            var hd = sprite.Path.Contains("_hr1", StringComparison.OrdinalIgnoreCase) ? 2f : 1f;
            uv0 = new Vector2(sprite.Part.X * hd / wrap.Width, sprite.Part.Y * hd / wrap.Height);
            uv1 = new Vector2((sprite.Part.X + sprite.Part.Z) * hd / wrap.Width, (sprite.Part.Y + sprite.Part.W) * hd / wrap.Height);
        }

        var half = sprite.Size / 2f;
        var cos = MathF.Cos(sprite.Rotation);
        var sin = MathF.Sin(sprite.Rotation);
        Vector2 Corner(float x, float y) => sprite.Center + new Vector2(x * cos - y * sin, x * sin + y * cos);

        drawList.AddImageQuad(handle,
            Corner(-half.X, -half.Y), Corner(half.X, -half.Y), Corner(half.X, half.Y), Corner(-half.X, half.Y),
            uv0, new Vector2(uv1.X, uv0.Y), uv1, new Vector2(uv0.X, uv1.Y),
            Pack(1f, 1f, 1f, Math.Clamp(sprite.Alpha, 0f, 1f)));
    }

    private const uint PlayerIcon = 60443;   // The arrow of the player on the map.
    private const uint PetIcon = 60961;     // The icon of the pet of the player.
    private const byte PetSubKind = 3;       // The kind of battle NPC the pets are (seen in the dumps).
    // The icons of the bases and points of a Frontline change with who holds them (the neutral point, the point of each side...: 60593, 60620, 60622, 60624, 60625 and more were
    // seen in the dumps of 2026-12-29, territory 888), so in PvP the whole block of the game's PvP map icons seen in the dumps (60572 to 60640) is copied from the window, besides the list below.
    private static bool IsPvpMapIcon(uint icon)
        => PvpPlayerIcons.Contains(icon) || (icon is >= 60572 and <= 60640 && Plugin.ClientState.IsPvP);

    private static readonly HashSet<uint> PvpPlayerIcons = new() { 60458, 60358, 60359, 60360, 60361, 60585, 60586, 60587, 60588, 60589, 60590, 60591, 60592, 60572, 60573, 60574, 60598, 60599, 60620, 60624, 60625, 60626, 60628, 60630 };   // What the window draws and the data does not know (60458: the FATEs that an NPC has to start, e.g. "Svara's Flight" in Coerthas, whose event marker comes with map 0 together with those of other zones; and in a Frontline: the dots of the other players and the bases and flags (triangles, squares, pentagons), seen in the dumps of the zone (2026-12-29, territory 888: 60620 the centre, 60625 a base, 60599 and 60573 far points).
    private const uint PartyIcon = 60421;    // The icon of each of the other members of the party (seen on the window's nodes).
    private const uint FateFrameIcon = 60496;   // The frame under the icon of every FATE on the map.
    private readonly Dictionary<ushort, uint> fateKindIcons = new();
    private readonly List<(Vector2 Spot, uint KindIcon)> fateMarkers = new();   // The markers of the FATEs of this frame (the frame and the icon of the kind), drawn over the other icons of the map.

    private static void DrawIcon(ImDrawListPtr drawList, uint iconId, Vector2 center, float size, float turn = 0f, float alpha = 1f)
    {
        // Some ids that the markers carry are not icons of the game (the area of a FATE, 60493): the game throws for them and that took the whole map down for the frame.
        IDalamudTextureWrap texture;
        try
        {
            texture = Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(iconId)).GetWrapOrEmpty();
        }
        catch (Exception)
        {
            return;
        }

        var half = new Vector2(size / 2f);
        var tint = alpha >= 1f ? 0xFFFFFFFFu : Pack(1f, 1f, 1f, alpha);
        if (turn == 0f)
        {
            drawList.AddImage(texture.Handle, center - half, center + half, Vector2.Zero, Vector2.One, tint);
            return;
        }

        var cos = MathF.Cos(turn);
        var sin = MathF.Sin(turn);
        Vector2 Corner(float x, float y) => center + new Vector2(x * cos - y * sin, x * sin + y * cos);
        drawList.AddImageQuad(texture.Handle, Corner(-half.X, -half.Y), Corner(half.X, -half.Y), Corner(half.X, half.Y), Corner(-half.X, half.Y),
            Vector2.Zero, new Vector2(1f, 0f), Vector2.One, new Vector2(0f, 1f), tint);
    }

    private static readonly uint FateFill = Pack(0.35f, 0.78f, 0.90f, 0.30f);
    private static readonly uint FateDot = Pack(0.35f, 0.78f, 0.90f, 1f);   // The same blue as the disc, without the transparency.

    // The area of a levequest. The icon number is the one the agent gives the event; the colours are NOT read from the game: they were measured on a screenshot of the game's own
    // map (the dots are a plain green, about 0,112,17; the disc is that same green seen through, about 40 % opaque).
    private const uint LeveAreaIcon = 60492;
    private static readonly uint LeveFill = Pack(0.10f, 0.50f, 0.10f, 0.38f);
    private static readonly uint LeveDot = Pack(0.0f, 0.44f, 0.07f, 1f);

    // The area of each FATE that is going on, drawn like the game does it (a clear blue disc with a ring of white dots, and the icon of the FATE in the middle).
    // The game draws it inside its own window, which is invisible now, so it is worked out here from the position and the radius of the FATE. The icon is the
    // game's marker when it has one on the map; if it has not (the FATE is far, near the corner) it is drawn here.
    private unsafe void DrawFates(ImDrawListPtr drawList, Vector2 min, Vector2 max)
    {
        if (Plugin.ObjectTable.LocalPlayer is not { } player)
            return;

        // The map of the zone is the one its territory points to (the scale of the map decides how many units of the picture a yalm is).
        var territory = (uint)Plugin.ClientState.TerritoryType;
        if (territory != sizeFactorMap)
        {
            sizeFactorMap = territory;
            sizeFactor = 1f;
            var territories = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.TerritoryType>();
            var maps = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Map>();
            if (territories != null && maps != null && territories.TryGetRow(territory, out var zone)
                && maps.TryGetRow(zone.Map.RowId, out var row) && row.SizeFactor > 0)
                sizeFactor = row.SizeFactor / 100f;
        }

        if (mapDataOk)
            sizeFactor = mapSizeFactor;

        var center = (min + max) / 2f;
        var half = MathF.Min(max.X - min.X, max.Y - min.Y) / 2f;
        var cos = MathF.Cos(mapImageTurn);
        var sin = MathF.Sin(mapImageTurn);
        var pixelsPerYalm = sizeFactor * mapImageUnit;
        var dotRadius = MathF.Max(1f, half / 80f);

        drawList.PushClipRect(min, max, true);

        // The areas of the levequests (green): the game draws them in its own picture, which is invisible here. The agent of the map lists them as events of the map with the icon 60492
        // and a radius in yalms (seen in the dump of 12:27: radius 50, the place of the leve), so they are drawn from there like the FATEs.
        var areaAgent = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentMap.Instance();
        if (areaAgent != null)
        {
            for (var i = 0; i < areaAgent->EventMarkers.Count && i < 200; i++)
            {
                var marker = areaAgent->EventMarkers[i];
                if (marker.IconId != LeveAreaIcon || marker.Radius <= 1f || marker.MapId != areaAgent->CurrentMapId)
                    continue;

                var areaFlat = new Vector2(marker.Position.X - player.Position.X, marker.Position.Z - player.Position.Z) * pixelsPerYalm;
                var areaSpot = center + new Vector2(areaFlat.X * cos - areaFlat.Y * sin, areaFlat.X * sin + areaFlat.Y * cos);
                var areaRadius = marker.Radius * pixelsPerYalm;
                if (areaSpot.X + areaRadius < min.X || areaSpot.X - areaRadius > max.X || areaSpot.Y + areaRadius < min.Y || areaSpot.Y - areaRadius > max.Y)
                    continue;

                drawList.AddCircleFilled(areaSpot, areaRadius, LeveFill, 64);
                var areaDots = Math.Clamp((int)(MathF.Tau * areaRadius / (dotRadius * 5f)), 16, 160);
                for (var n = 0; n < areaDots; n++)
                {
                    var angle = MathF.Tau * n / areaDots;
                    drawList.AddCircleFilled(areaSpot + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * areaRadius, dotRadius, LeveDot, 8);
                }
            }
        }

        foreach (var fate in Plugin.FateTable)
        {
            if (fate.State.ToString() != "Running" || fate.Radius <= 1f)
                continue;

            // From the player to the FATE on the picture (north is up, so the z of the world goes down), then turned with the camera.
            var flat = new Vector2(fate.Position.X - player.Position.X, fate.Position.Z - player.Position.Z) * pixelsPerYalm;
            var spot = center + new Vector2(flat.X * cos - flat.Y * sin, flat.X * sin + flat.Y * cos);
            var radius = fate.Radius * pixelsPerYalm;

            // Out of the square altogether.
            if (spot.X + radius < min.X || spot.X - radius > max.X || spot.Y + radius < min.Y || spot.Y - radius > max.Y)
                continue;

            drawList.AddCircleFilled(spot, radius, FateFill, 64);
            fateSeenAngles.Add(EdgeAngle(spot - center));

            var dots = Math.Clamp((int)(MathF.Tau * radius / (dotRadius * 5f)), 16, 160);
            for (var i = 0; i < dots; i++)
            {
                var angle = MathF.Tau * i / dots;
                drawList.AddCircleFilled(spot + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius, dotRadius, FateDot, 8);
            }

            // The marker of a FATE is two icons of the game, one over the other at the same place: a frame (icon 60496, a third bigger) and, over it, the icon of the
            // kind of FATE. The game shows and hides them by its own rules, so they are taken out of the list here and drawn from this one place, whether the game
            // has the marker on the map or not: nothing changes when it comes and goes.
            var iconPx = 32f * addonScale;
            var frameIndex = -1;
            var nearest = iconPx * 1.5f;
            for (var i = 0; i < sprites.Count; i++)
            {
                if (sprites[i].IconId != FateFrameIcon)
                    continue;

                var distance = (sprites[i].Center - spot).Length();
                if (distance < nearest)
                {
                    nearest = distance;
                    frameIndex = i;
                }
            }

            uint kindIcon = 0;
            if (frameIndex >= 0)
            {
                var frameCenter = sprites[frameIndex].Center;
                var kindIndex = -1;
                for (var i = 0; i < sprites.Count; i++)
                {
                    if (i != frameIndex && sprites[i].IconId != FateFrameIcon && (sprites[i].Center - frameCenter).Length() < iconPx * 0.25f)
                    {
                        kindIndex = i;
                        break;
                    }
                }

                if (kindIndex >= 0)
                {
                    kindIcon = sprites[kindIndex].IconId;
                    fateKindIcons[fate.FateId] = kindIcon;
                }

                // The higher index first, so the other one keeps its place.
                if (kindIndex > frameIndex)
                {
                    sprites.RemoveAt(kindIndex);
                    sprites.RemoveAt(frameIndex);
                }
                else
                {
                    sprites.RemoveAt(frameIndex);
                    if (kindIndex >= 0)
                        sprites.RemoveAt(kindIndex);
                }
            }

            // Without the game's marker, the kind of FATE it had the last time it showed it (or, the first time, the one the game says).
            if (kindIcon == 0 && !fateKindIcons.TryGetValue(fate.FateId, out kindIcon))
                kindIcon = fate.IconId;

            fateSpots.Add(spot);
            hoverItems.Add((spot, FateTooltip(fate), iconPx / 2f));

            // The marker itself is drawn later (see DrawSprites): the pet, the mount and the other icons that sit on the player would cover it if it went here, which
            // is what happens when the player stands in the middle of the FATE.
            fateMarkers.Add((spot, kindIcon));
        }

        drawList.PopClipRect();
    }

    // Makes (in the background) a copy of the picture of the zone with the game's colour applied: each channel is its value times the multiply (a percentage) plus the add.
    private void StartCorrection(IDalamudTextureWrap source, string key)
    {
        if (correcting || failedKey == key || Plugin.TextureProvider is not ITextureReadbackProvider readback)
            return;

        correcting = true;
        var add = mapAdd;
        var multiply = mapMultiply;

        Task.Run(async () =>
        {
            try
            {
                // Format 28 is R8G8B8A8_UNORM: the pixels come as plain red, green, blue, alpha bytes whatever the file has. The picture belongs to the game's texture cache: it stays open (the "true").
                var (specification, data) = await readback.GetRawImageAsync(source, new TextureModificationArgs { DxgiFormat = 28 }, true).ConfigureAwait(false);
                var width = specification.Width;
                var height = specification.Height;
                var pitch = specification.Pitch;
                var result = new byte[width * height * 4];

                for (var y = 0; y < height; y++)
                {
                    var from = y * pitch;
                    var to = y * width * 4;
                    for (var x = 0; x < width; x++)
                    {
                        var p = from + x * 4;
                        var q = to + x * 4;
                        result[q] = (byte)Math.Clamp(data[p] * multiply.R / 100 + add.R, 0, 255);
                        result[q + 1] = (byte)Math.Clamp(data[p + 1] * multiply.G / 100 + add.G, 0, 255);
                        result[q + 2] = (byte)Math.Clamp(data[p + 2] * multiply.B / 100 + add.B, 0, 255);
                        result[q + 3] = data[p + 3];
                    }
                }

                var created = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(width, height), result);
                lock (correctionLock)
                {
                    pendingMap?.Dispose();
                    pendingMap = created;
                    pendingKey = key;
                }
            }
            catch
            {
                // Without it the approximate colour stays.
                failedKey = key;
            }
            finally
            {
                correcting = false;
            }
        });
    }

    // How far from the centre the edge of the rounded square is, going in that direction.
    private static float OuterDistance(Vector2 direction, float half, float corner)
    {
        var distance = half / MathF.Max(MathF.Abs(direction.X), MathF.Abs(direction.Y));
        var point = direction * distance;
        var limit = half - corner;

        if (MathF.Abs(point.X) <= limit || MathF.Abs(point.Y) <= limit)
            return distance;

        // The ray hits the rounded corner: the circle of the corner has its centre at (±limit, ±limit).
        var cornerCenter = new Vector2(MathF.Sign(direction.X) * limit, MathF.Sign(direction.Y) * limit);
        var projection = Vector2.Dot(direction, cornerCenter);
        var under = projection * projection - cornerCenter.LengthSquared() + corner * corner;
        return under <= 0f ? distance : projection + MathF.Sqrt(under);
    }

    private void DrawPiece(ImDrawListPtr drawList, ImTextureID texture, uint tint, Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        var ua = ToUv(a);
        var ub = ToUv(b);
        var uc = ToUv(c);
        var ud = ToUv(d);

        // The edge of the picture: no piece goes outside it (outside the texture would repeat or stretch the last row).
        if (!Inside(ua) || !Inside(ub) || !Inside(uc) || !Inside(ud))
            return;

        drawList.AddImageQuad(texture, a, b, c, d, ua, ub, uc, ud, tint);
    }

    // Where a point of the screen is on the picture. The game keeps the player at the middle of the round window and turns the picture around the player: the
    // origin of the node IS the point of the picture where the player is. So from the middle of the window, undo the turn and walk the distance on the picture.
    private Vector2 ToUv(Vector2 point)
    {
        var cos = MathF.Cos(mapImageTurn);
        var sin = MathF.Sin(mapImageTurn);
        var offset = point - (mapPos + mapSize / 2f);
        var flat = new Vector2(offset.X * cos + offset.Y * sin, -offset.X * sin + offset.Y * cos);
        return (mapImageOrigin + flat / mapImageUnit) / mapImageWidth;
    }

    private static bool Inside(Vector2 uv) => uv.X >= 0f && uv.X <= 1f && uv.Y >= 0f && uv.Y <= 1f;

    private static void DrawRoundFrame(ImDrawListPtr drawList, Vector2 min, Vector2 max, float scale)
    {
        var center = (min + max) / 2f;
        var radius = MathF.Min(max.X - min.X, max.Y - min.Y) / 2f * (156f / 176f);
        var border = 3f * scale;

        drawList.AddCircle(center, radius + border / 2f, FrameColor, 96, border);
        drawList.AddCircle(center, radius - 0.5f, LineColor, 96, 1f);
    }

    // The game keeps answering to a marker that is not on the map any more (a FATE that went out of the picture when the zoom came closer) at the place it had: the name
    // is only shown when the mouse is over something that is drawn here.
    private readonly List<Vector2> fateSpots = new();

    // The directions (as the game gives them to an arrow at the edge) of the FATEs whose area is already on NahjaUI's map. The window has a smaller, round map, so
    // it may still show its arrow for them: the arrow is not drawn while the FATE itself can be seen here.
    private readonly List<float> fateSeenAngles = new();

    // What is drawn from the data with a name that is known (the test without the window): where it is and the name of the party member, NPC, pet or FATE. The names of the
    // markers of the agent (shops, aetherytes...) are not known from any verified source, so those get no tooltip.
    private readonly List<(Vector2 Spot, string Label, float Reach)> hoverItems = new();

    // The tooltip of a FATE as the game writes it (recorded 23:54-23:55 from the game's own text next to the data of the FATE): "Lv. <level> <name>", "Time Remaining: m:ss",
    // "Progress: <n>%". The level is the lowest of its range (51 for 51-55), the time is what is left of start + duration on the game's clock of the server, the progress is the
    // percentage. The two last lines are read from the text sheet of the game in the language of the client: rows 16817 ("Time Remaining: <minutes>:<seconds>") and 16818
    // ("Progress: <n>%"), found by their English text (the rows 3208, 16817 and 16818 are the candidates; the game's own tooltip was not seen to use these two: if a language shows
    // something else, that is where to look). The "Lv." word is still English: no single row for it is known. If the sheet cannot be read, the English words are used.
    private static string FateTooltip(Dalamud.Game.ClientState.Fates.IFate fate)
    {
        var left = Math.Max(0L, fate.StartTimeEpoch + (long)fate.Duration - FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.GetServerTime());
        var time = $"Time Remaining: {left / 60}:{left % 60:00}";
        var progress = $"Progress: {fate.Progress}%";
        try
        {
            var addons = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Addon>();
            if (addons != null && addons.TryGetRow(16817, out var timeRow) && addons.TryGetRow(16818, out var progressRow))
            {
                var timeText = Plugin.SeStringEvaluator.Evaluate(timeRow.Text, new Dalamud.Game.Text.Evaluator.SeStringParameter[] { new((uint)(left / 60)), new((uint)(left % 60)) }).ExtractText();
                var progressText = Plugin.SeStringEvaluator.Evaluate(progressRow.Text, new Dalamud.Game.Text.Evaluator.SeStringParameter[] { new((uint)fate.Progress) }).ExtractText();
                if (timeText.Length > 0 && progressText.Length > 0)
                {
                    time = timeText;
                    progress = progressText;
                }
            }
        }
        catch
        {
            // The English words stay.
        }

        return $"Lv. {fate.Level} {fate.Name}\n{time}\n{progress}";
    }

    // The name the game shows for a fixed marker of the agent. Verified in the tooltips of one zone (Mist): the markers of type 4 carry the row of the game's sheet of place
    // names as their key (keys 1204 and 1805: "Mist West" and "The Topmast"), and the markers of type 0 take the name of their icon from the sheet of map symbols (60570:
    // "Market Board", 60425: "Summoning Bell"). What neither explains has no name (and no tooltip).
    private static readonly Dictionary<(ushort Type, ushort Key, uint Icon), string> fixedMarkerNames = new();

    private static string FixedMarkerName(ushort dataType, ushort dataKey, uint icon)
    {
        var id = (dataType, dataKey, icon);
        if (fixedMarkerNames.TryGetValue(id, out var known))
            return known;

        var name = string.Empty;
        try
        {
            if (dataType == 4)
            {
                var places = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.PlaceName>();
                if (places != null && places.TryGetRow(dataKey, out var place))
                    name = place.Name.ToString();
            }
            else if (dataType == 0)
            {
                var symbols = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.MapSymbol>();
                if (symbols != null)
                {
                    foreach (var symbol in symbols)
                    {
                        if (symbol.Icon == icon)
                        {
                            name = symbol.PlaceName.ValueNullable?.Name.ToString() ?? string.Empty;
                            break;
                        }
                    }
                }
            }
        }
        catch
        {
            name = string.Empty;
        }

        fixedMarkerNames[id] = name;
        return name;
    }

    private static string FateName(uint fateId)
    {
        try
        {
            return Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Fate>() is { } fates && fates.TryGetRow(fateId, out var fate) ? fate.Name.ToString() : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string? LabelOf(string source)
    {
        if (source.StartsWith("fatestart ", StringComparison.Ordinal))
            return source.Substring(10);

        if (source.StartsWith("agent ", StringComparison.Ordinal))
        {
            var open = source.IndexOf('(');
            return open >= 0 && source.EndsWith(")", StringComparison.Ordinal) ? source.Substring(open + 1, source.Length - open - 2) : null;
        }

        if (source.StartsWith("party ", StringComparison.Ordinal))
            return source.Substring(6);

        if (source.StartsWith("pet ", StringComparison.Ordinal))
            return source.Substring(4);

        if (source.StartsWith("npc ", StringComparison.Ordinal))
        {
            var end = source.LastIndexOf(" (nameplate ", StringComparison.Ordinal);
            return end > 4 ? source.Substring(4, end - 4) : source.Substring(4);
        }

        return null;
    }

    private bool OverSomethingDrawn(Vector2 mouse, float scale)
    {
        var min = mapPos;
        var max = mapPos + mapSize;
        foreach (var sprite in sprites)
        {
            if (sprite.Center.X < min.X || sprite.Center.X > max.X || sprite.Center.Y < min.Y || sprite.Center.Y > max.Y)
                continue;

            if ((mouse - sprite.Center).Length() <= MathF.Max(sprite.Size.X, sprite.Size.Y) / 2f + 3f * scale)
                return true;
        }

        var fateReach = 32f * addonScale * 0.75f;
        foreach (var spot in fateSpots)
        {
            if ((mouse - spot).Length() <= fateReach)
                return true;
        }

        return false;
    }

    private void DrawHover(MinimapSettings settings, Vector2 mouse, float scale)
    {
        var lines = new List<(string Text, int Size, OverlayFont Font, uint Icon)>(4);
        if (!plugin.Configuration.Tooltip.Minimap)
            return;

        if (gameTooltip.Length > 0 && Stopwatch.GetElapsedTime(gameTooltipAt).TotalMilliseconds < 250 && OverSomethingDrawn(mouse, scale))
        {
            foreach (var line in gameTooltip.Split('\n'))
                lines.Add((line, plugin.Configuration.Tooltip.TextSize, TooltipFont, 0u));
        }

        // The game only answers to the mouse over its own round map, so over the corners that NahjaUI adds to make the map square it shows no name: there (and everywhere, in the
        // test with the window hidden) the name of what is drawn comes from here. The FATEs have their name in the data; the party, NPCs and pet only in the test (they are
        // drawn from the data only there).
        var outsideCircle = (mouse - (mapPos + mapSize / 2f)).Length() > MathF.Min(mapSize.X, mapSize.Y) / 2f;
        if (settings.Square && customDraw && (HideWindowTest || outsideCircle))
        {
            // The name shows over the whole of the icon that is drawn (its radius, and a little more as for the game's own icons), the nearest one when two overlap.
            var nearest = float.MaxValue;
            string? name = null;
            foreach (var (spot, label, reach) in hoverItems)
            {
                var distance = (mouse - spot).Length();
                if (distance <= reach + 3f * scale && distance < nearest)
                {
                    nearest = distance;
                    name = label;
                }
            }

            if (name != null)
            {
                foreach (var line in name.Split('\n'))
                    lines.Add((line, plugin.Configuration.Tooltip.TextSize, TooltipFont, 0u));
            }
        }

        if (weatherIconShown && mouse.X >= weatherIconMin.X && mouse.X <= weatherIconMax.X && mouse.Y >= weatherIconMin.Y && mouse.Y <= weatherIconMax.Y)
        {
            var weather = WeatherName();
            if (weather.Length > 0)
                lines.Add((weather, plugin.Configuration.Tooltip.TextSize, TooltipFont, 0u));
        }

        if (lines.Count == 0)
            return;

        // Each line has its own size: measure them first to know the box.
        var width = 0f;
        var height = 0f;
        var gap = 4f * scale;
        foreach (var (text, size, font, icon) in lines)
        {
            using var face = plugin.Fonts.PushCap(font, size * scale / UiScale.Overlay);
            var iconSize = icon != 0 ? face.Height * 1.3f : 0f;
            width = MathF.Max(width, face.Width(text) + (icon != 0 ? iconSize + 3f * scale : 0f));
            height += MathF.Max(face.Height, iconSize) + (height > 0f ? gap : 0f);
        }

        var padding = 6f * scale;
        var boxSize = new Vector2(width + padding * 2f, height + padding * 2f);

        // Well away from the cursor so that it does not hide the text; to the left / above of it when the screen ends.
        var screen = ImGui.GetMainViewport().Size;
        var boxMin = mouse + new Vector2(34f * scale, 44f * scale);
        if (boxMin.X + boxSize.X > screen.X)
            boxMin.X = mouse.X - 34f * scale - boxSize.X;

        if (boxMin.Y + boxSize.Y > screen.Y)
            boxMin.Y = mouse.Y - 44f * scale - boxSize.Y;

        var boxMax = boxMin + boxSize;

        var drawList = ImGui.GetForegroundDrawList();
        drawList.AddRectFilled(boxMin, boxMax, Pack(0.05f, 0.06f, 0.08f, 0.92f), 4f * scale);
        drawList.AddRect(boxMin, boxMax, LineColor, 4f * scale, ImDrawFlags.None, 1f);

        var y = boxMin.Y + padding;
        foreach (var (text, size, font, icon) in lines)
        {
            using var face = plugin.Fonts.PushCap(font, size * scale / UiScale.Overlay);
            var iconSize = icon != 0 ? face.Height * 1.3f : 0f;
            var lineHeight = MathF.Max(face.Height, iconSize);
            var x = boxMin.X + padding;
            if (icon != 0)
            {
                DrawIcon(drawList, icon, new Vector2(x + iconSize / 2f, y + lineHeight / 2f), iconSize);
                x += iconSize + 3f * scale;
            }

            face.Draw(drawList, new Vector2(x, y + (lineHeight - face.Height) / 2f), text, TextColor, TextEdge);
            y += lineHeight + gap;
        }
    }

    // ---------------------------------------------------------------- settings page

    public void DrawPage()
    {
        var settings = plugin.Configuration.Minimap;

        var enabled = settings.Enabled;
        if (ImGui.Checkbox("Enabled", ref enabled))
        {
            settings.Enabled = enabled;
            plugin.RequestSave();
        }

        ImGui.SameLine();
        var square = settings.Square;
        if (ImGui.Checkbox("Square", ref square))
        {
            settings.Square = square;
            plugin.RequestSave();
        }
        Widgets.Tip("Square is the experimental mode. NahjaUI hides the game's map window and draws the whole map itself from the game's data, so it can have the square shape and the options below. "
            + "It is not a copy of the original yet: some icons the game draws have no known source and are not shown (for example the Delivery Moogle of the housing districts, boats, the dotted lines of the exits, highlighted areas and enemies), "
            + "the tooltips and the zoom are NahjaUI's own, and the words of the FATE tooltip may not match the game's in every language.\n\n"
            + "Off is the safe mode: the game's round map, working exactly as in the game, with only NahjaUI's extras around it.");

        if (!ImGui.BeginTabBar("##minimap_tabs"))
            return;

        if (ImGui.BeginTabItem("Zone"))
        {
            using (Widgets.TabBody("##minimap_body_zone"))
                DrawLabelSettings("zone", settings.Zone, settings, false);

            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Coordinates"))
        {
            using (Widgets.TabBody("##minimap_body_coordinates"))
                DrawLabelSettings("coordinates", settings.Coordinates, settings, false);

            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Time"))
        {
            using (Widgets.TabBody("##minimap_body_time"))
                DrawTimeSettings(settings);

            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Weather"))
        {
            using (Widgets.TabBody("##minimap_body_weather"))
                DrawLabelSettings("weather", settings.Weather, settings, true);

            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Compass"))
        {
            using (Widgets.TabBody("##minimap_body_compass"))
                DrawCompassSettings(settings);

            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("NahjaUI icon"))
        {
            using (Widgets.TabBody("##minimap_body_button"))
                DrawButtonSettings(settings);

            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    private static string ShowLabel(MinimapTextMode mode) => mode == MinimapTextMode.Hidden ? "Don't show" : mode == MinimapTextMode.MouseOver ? "Show on mouse over" : "Show always";

    private bool ShowCombo(string id, ref MinimapTextMode current)
    {
        var changed = false;
        if (ImGui.BeginCombo($"Show##{id}_mode", ShowLabel(current), ImGuiComboFlags.None))
        {
            foreach (var mode in new[] { MinimapTextMode.Hidden, MinimapTextMode.MouseOver, MinimapTextMode.Always })
            {
                if (ImGui.Selectable(ShowLabel(mode), mode == current))
                {
                    current = mode;
                    changed = true;
                }
            }

            ImGui.EndCombo();
        }

        return changed;
    }

    // Offset X to the right is plus; Offset Y up is plus (the saved Y counts downwards, so the sign is turned here, as in the other editors).
    private void DrawPosition(string id, ref AnchorPoint anchor, ref int offsetX, ref int offsetY, Action<AnchorPoint, int, int> apply)
    {
        var changedAnchor = anchor;
        var x = offsetX;
        var y = -offsetY;
        var changed = false;

        if (AnchorCombo($"Position##{id}_anchor", ref changedAnchor))
            changed = true;

        if (CommitInput.Int($"Offset X (px)##{id}_x", ref x, 1, 5))
            changed = true;

        if (CommitInput.Int($"Offset Y (px)##{id}_y", ref y, 1, 5))
            changed = true;

        if (changed)
        {
            anchor = changedAnchor;
            offsetX = Math.Clamp(x, -500, 500);
            offsetY = -Math.Clamp(y, -500, 500);
            apply(anchor, offsetX, offsetY);
            plugin.RequestSave();
        }
    }

    private void DrawLabelSettings(string id, MinimapLabel label, MinimapSettings settings, bool isWeather)
    {
        var mode = label.Mode;
        if (ShowCombo(id, ref mode))
        {
            label.Mode = mode;
            plugin.RequestSave();
        }

        if (label.Mode == MinimapTextMode.Hidden)
            return;

        if (ReferenceEquals(label, settings.Zone))
        {
            // From the biggest to the smallest, in the same order as the lines of the text.
            var showWorld = settings.ZoneShowWorld;
            if (ImGui.Checkbox("Show the world##zone_world", ref showWorld))
            {
                settings.ZoneShowWorld = showWorld;
                plugin.RequestSave();
            }

            Widgets.Tip("The name of the world you are on.");

            var showZone = settings.ZoneZone;
            if (ImGui.Checkbox("Show the zone##zone_zone", ref showZone))
            {
                settings.ZoneZone = showZone;
                plugin.RequestSave();
            }

            Widgets.Tip("The name of the map you are on (Coerthas Western Highlands, Western Thanalan...).");

            var showArea = settings.ZoneArea;
            if (ImGui.Checkbox("Show the area##zone_area", ref showArea))
            {
                settings.ZoneArea = showArea;
                plugin.RequestSave();
            }

            Widgets.Tip("The place you are in (the sub-area when there is one), as the game's own location text says it.");

            var grow = settings.ZoneGrow;
            if (ImGui.BeginCombo("Grows##zone_grow", grow == MinimapGrow.Up ? "Up" : "Down", ImGuiComboFlags.None))
            {
                foreach (var (option, text) in new[] { (MinimapGrow.Down, "Down"), (MinimapGrow.Up, "Up") })
                {
                    if (ImGui.Selectable(text, option == grow))
                    {
                        settings.ZoneGrow = option;
                        plugin.RequestSave();
                    }
                }

                ImGui.EndCombo();
            }

            Widgets.Tip("Down: the first line is at the position and the others go under it. Up: the last line is at the position and the others go over it. Lines that are off do not take room.");

            var gap = settings.ZoneLineGap;
            if (CommitInput.Int("Line spacing (px)##zone_gap", ref gap, 1, 2))
            {
                settings.ZoneLineGap = Math.Clamp(gap, 0, 40);
                plugin.RequestSave();
            }
        }

        var parts = MinimapWeatherParts.Text;
        if (isWeather)
        {
            parts = settings.WeatherParts;
            var partsLabel = parts == MinimapWeatherParts.Both ? "Icon and text" : parts == MinimapWeatherParts.Icon ? "Icon" : "Text";
            if (ImGui.BeginCombo("Display##weather_parts", partsLabel, ImGuiComboFlags.None))
            {
                foreach (var (option, text) in new[] { (MinimapWeatherParts.Both, "Icon and text"), (MinimapWeatherParts.Icon, "Icon"), (MinimapWeatherParts.Text, "Text") })
                {
                    if (ImGui.Selectable(text, option == parts))
                    {
                        settings.WeatherParts = option;
                        parts = option;
                        plugin.RequestSave();
                    }
                }

                ImGui.EndCombo();
            }
        }

        if (parts != MinimapWeatherParts.Icon)
        {
            var size = label.Size;
            if (CommitInput.Int($"Size (px)##{id}_size", ref size, 1, 5))
            {
                label.Size = Math.Clamp(size, 6, 80);
                plugin.RequestSave();
            }
        }

        if (isWeather && parts != MinimapWeatherParts.Text)
        {
            var iconSize = settings.WeatherIconSize;
            if (CommitInput.Int("Icon size (px)##weather_icon", ref iconSize, 1, 5))
            {
                settings.WeatherIconSize = Math.Clamp(iconSize, 6, 120);
                plugin.RequestSave();
            }
        }

        var anchor = label.Anchor;
        var offsetX = label.OffsetX;
        var offsetY = label.OffsetY;
        DrawPosition(id, ref anchor, ref offsetX, ref offsetY, (a, x, y) =>
        {
            label.Anchor = a;
            label.OffsetX = x;
            label.OffsetY = y;
        });
    }

    // The two kinds of "when it shows" that these two have: they are switched on with their own checkbox, so there is no "don't show" here.
    private static bool VisibleCombo(string id, ref MinimapTextMode current)
    {
        var changed = false;
        if (ImGui.BeginCombo($"Show##{id}_mode", current == MinimapTextMode.Always ? "Show always" : "Show on mouse over", ImGuiComboFlags.None))
        {
            foreach (var mode in new[] { MinimapTextMode.MouseOver, MinimapTextMode.Always })
            {
                if (ImGui.Selectable(mode == MinimapTextMode.Always ? "Show always" : "Show on mouse over", mode == current))
                {
                    current = mode;
                    changed = true;
                }
            }

            ImGui.EndCombo();
        }

        return changed;
    }

    private void DrawTimeSettings(MinimapSettings settings)
    {
        var on = settings.TimeEnabled;
        if (ImGui.Checkbox("Enabled##time_on", ref on))
        {
            settings.TimeEnabled = on;
            plugin.RequestSave();
        }

        Widgets.Tip("Click the clock to change to the next one (ET, LT, ST, as in the game's server info bar). The other two are also in the menu of the right click on the map.");

        if (!settings.TimeEnabled)
            return;

        var mode = settings.Time.Mode == MinimapTextMode.Always ? MinimapTextMode.Always : MinimapTextMode.MouseOver;
        if (VisibleCombo("time", ref mode))
        {
            settings.Time.Mode = mode;
            plugin.RequestSave();
        }

        var kind = settings.TimeKind;
        var kindLabel = kind == MinimapClock.Eorzea ? "Eorzea time (ET)" : kind == MinimapClock.Local ? "Local time (LT)" : "Server time (ST)";
        if (ImGui.BeginCombo("Clock##time_kind", kindLabel, ImGuiComboFlags.None))
        {
            foreach (var (option, text) in new[] { (MinimapClock.Eorzea, "Eorzea time (ET)"), (MinimapClock.Local, "Local time (LT)"), (MinimapClock.Server, "Server time (ST)") })
            {
                if (ImGui.Selectable(text, option == kind))
                {
                    settings.TimeKind = option;
                    plugin.RequestSave();
                }
            }

            ImGui.EndCombo();
        }

        var size = settings.Time.Size;
        if (CommitInput.Int("Size (px)##time_size", ref size, 1, 5))
        {
            settings.Time.Size = Math.Clamp(size, 6, 80);
            plugin.RequestSave();
        }

        var label = settings.Time;
        var anchor = label.Anchor;
        var offsetX = label.OffsetX;
        var offsetY = label.OffsetY;
        DrawPosition("time", ref anchor, ref offsetX, ref offsetY, (a, x, y) =>
        {
            label.Anchor = a;
            label.OffsetX = x;
            label.OffsetY = y;
        });
    }

    private void DrawButtonSettings(MinimapSettings settings)
    {
        var on = settings.ButtonEnabled;
        if (ImGui.Checkbox("Enabled##button_on", ref on))
        {
            settings.ButtonEnabled = on;
            plugin.RequestSave();
        }

        Widgets.Tip("A small NahjaUI icon on the map. Left click opens or closes the NahjaUI window; right click turns unlock mode on or off. It does the same as the entry of the game's server info bar, so that one can be turned off.");

        if (!settings.ButtonEnabled)
            return;

        var mode = settings.Button.Mode == MinimapTextMode.Always ? MinimapTextMode.Always : MinimapTextMode.MouseOver;
        if (VisibleCombo("button", ref mode))
        {
            settings.Button.Mode = mode;
            plugin.RequestSave();
        }

        var size = settings.Button.Size;
        if (CommitInput.Int("Size (px)##button_size", ref size, 1, 2))
        {
            settings.Button.Size = Math.Clamp(size, 8, 80);
            plugin.RequestSave();
        }

        var label = settings.Button;
        var anchor = label.Anchor;
        var offsetX = label.OffsetX;
        var offsetY = label.OffsetY;
        DrawPosition("button", ref anchor, ref offsetX, ref offsetY, (a, x, y) =>
        {
            label.Anchor = a;
            label.OffsetX = x;
            label.OffsetY = y;
        });
    }

    private void DrawCompassSettings(MinimapSettings settings)
    {
        var modeLabel = settings.Compass == MinimapCompassMode.None ? "Don't show" : settings.Compass == MinimapCompassMode.NorthOnly ? "North only" : "The four points";
        if (ImGui.BeginCombo("Points##compass_mode", modeLabel, ImGuiComboFlags.None))
        {
            foreach (var (mode, text) in new[] { (MinimapCompassMode.None, "Don't show"), (MinimapCompassMode.NorthOnly, "North only"), (MinimapCompassMode.AllFour, "The four points") })
            {
                if (ImGui.Selectable(text, mode == settings.Compass))
                {
                    settings.Compass = mode;
                    plugin.RequestSave();
                }
            }

            ImGui.EndCombo();
        }

        if (settings.Compass == MinimapCompassMode.None)
            return;

        var show = settings.CompassShow;
        if (ShowCombo("compass", ref show))
        {
            settings.CompassShow = show;
            plugin.RequestSave();
        }

        var size = settings.CompassSize;
        if (CommitInput.Int("Size (px)##compass_size", ref size, 1, 5))
        {
            settings.CompassSize = Math.Clamp(size, 6, 80);
            plugin.RequestSave();
        }

        var offset = settings.CompassOffset;
        if (CommitInput.Int("Distance from the edge (px)##compass_offset", ref offset, 1, 5))
        {
            settings.CompassOffset = Math.Clamp(offset, -100, 100);
            plugin.RequestSave();
        }

        var red = settings.CompassNorthRed;
        if (ImGui.Checkbox("North in red##compass_north_red", ref red))
        {
            settings.CompassNorthRed = red;
            plugin.RequestSave();
        }
    }

    private static bool AnchorCombo(string label, ref AnchorPoint value)
    {
        var changed = false;
        if (ImGui.BeginCombo(label, value.Label(), ImGuiComboFlags.None))
        {
            foreach (var point in AnchorPointExtensions.All)
            {
                if (ImGui.Selectable(point.Label(), point == value))
                {
                    value = point;
                    changed = true;
                }
            }

            ImGui.EndCombo();
        }

        return changed;
    }
}
