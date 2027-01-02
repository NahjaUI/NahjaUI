using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Component.GUI;
using NahjaUI.Core.Layout;
using NahjaUI.Core.Ui;
using NahjaUI.Game;
using NahjaUI.Modules.Trackers;
using NahjaUI.Modules.HudBars;

using ActionSheet = Lumina.Excel.Sheets.Action;

namespace NahjaUI.Modules.PartyListBar;

/// <summary>
/// Draws the party list: one HP bar per member, one under the other, with the name and the HP text, a shield, a
/// stripe for the role, a MP bar for the members you choose, and a ring and an arrow on the member you have targeted.
/// It also hides the game's own party list. It only reads the game snapshot.
/// Enhancements and enfeeblements next to the bars come in a later step.
/// </summary>
internal sealed class PartyListModule : IDisposable
{
    // The game's own party list.
    private const string NativePartyList = "_PartyList";

    private static readonly string[] NativeLists = { NativePartyList };

    // The sections of the game data this list needs: if one fails, the game's list stays.
    private static readonly string[] HealthSections = { "party", "context" };

    // Class job ids of the roles and of the jobs that can raise a dead member.
    private static readonly uint[] TankJobs = { 1, 19, 3, 21, 32, 37 };
    private static readonly uint[] HealerJobs = { 6, 24, 26, 28, 33, 40 };
    private static readonly uint[] RaiserJobs = { 27, 35 };


    // What is shown in the preview when there is no real party: a full party of eight, with a shield, MP and a dead member.
    private static readonly UnitSnapshot[] SampleParty =
    {
        Sample("Nahja Stark", 24, 100000, 10000, 10000, 0) with { IsLeader = true },
        Sample("Aldric", 19, 82000, 10000, 10000, 12),
        Sample("Brogan", 21, 64000, 10000, 10000, 0),
        Sample("Selene", 28, 100000, 3800, 10000, 18),
        Sample("Kaito", 20, 41000, 10000, 10000, 0) with { Presence = Presence.ViewingCutscene },
        Sample("Rhea", 35, 100000, 7100, 10000, 0),
        Sample("Tobias", 23, 77000, 10000, 10000, 0),
        Sample("Vera", 25, 0, 10000, 10000, 0)
    };

    // The raises: action id -> icon id, looked up once by their English names (PvE player actions only). Whoever casts one on a dead member is "raising" him.
    private static readonly string[] RaiseNames = { "Raise", "Resurrection", "Ascend", "Egeiro", "Verraise" };
    private static Dictionary<uint, uint>? raiseActions;
    private static uint previewRaiseActionId;

    private static Dictionary<uint, uint> RaiseActions()
    {
        if (raiseActions is not null)
            return raiseActions;

        var found = new Dictionary<uint, uint>();
        foreach (var row in Plugin.DataManager.GetExcelSheet<ActionSheet>(Dalamud.Game.ClientLanguage.English))
        {
            if (row.IsPvP || !row.IsPlayerAction)
                continue;

            if (Array.IndexOf(RaiseNames, row.Name.ToString()) >= 0)
                found[row.RowId] = row.Icon;
        }

        raiseActions = found;
        return found;
    }

    // Who is being raised right now: the dead member (entity id) -> the raise being cast on him, from the casts of the members of the party.
    private static Dictionary<uint, uint>? RaisesOn(IReadOnlyList<UnitSnapshot> party)
    {
        Dictionary<uint, uint>? result = null;
        var actions = RaiseActions();

        foreach (var caster in party)
        {
            if (caster.Cast is not { ActionType: 1, TargetEntityId: not 0 } cast || !actions.ContainsKey(cast.ActionId))
                continue;

            result ??= new Dictionary<uint, uint>();
            result.TryAdd(cast.TargetEntityId, cast.ActionId);
        }

        return result;
    }

    // In the preview the third member is shown as the one you have targeted, so the ring and the arrow can be seen.
    private const int PreviewSelectedIndex = 2;

    // The box that unlock mode shows: a full party of 8 and the chocobo.
    private const int BoxSlots = 9;

    private readonly Plugin plugin;
    private readonly NativeWindowHider hider = new();

    public PartyListModule(Plugin plugin)
    {
        this.plugin = plugin;

        // The box of the list: its size is one row; the rows are placed one after another inside a box of 9 rows, from the top or (option) from the bottom.
        PartyElement = plugin.Layout.Register("hudbar.party", "Party list", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.TopLeft,
            SelfAnchor = AnchorPoint.TopLeft,
            OffsetX = 60,
            OffsetY = 300,
            Width = 216,
            Height = 34
        });

        // Shown in the panel of unlock mode, under X and Y.
        PartyElement.DrawOptions = () =>
        {
            var settings = plugin.Configuration.HudBars.Party;
            var fromBottom = settings.StartFromBottom;
            if (ImGui.Checkbox("Start drawing from the bottom", ref fromBottom))
            {
                settings.StartFromBottom = fromBottom;
                plugin.RequestSave();
            }
        };

        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, NativeLists, OnNativePreDraw);
    }

    public LayoutElement PartyElement { get; }

    /// <summary>Set by the settings page every frame the Party tab is open: sample members are shown when there is no party.</summary>
    public bool PreviewRequested { get; set; }

    public void Dispose()
    {
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreDraw, NativeLists, OnNativePreDraw);
        hider.ShowAll();
    }

    // The chocobo companion in the preview.
    private static readonly UnitSnapshot[] SamplePartyWithChocobo = WithSampleChocobo(SampleParty);

    private static UnitSnapshot[] WithSampleChocobo(UnitSnapshot[] party)
    {
        var all = new UnitSnapshot[party.Length + 1];
        Array.Copy(party, all, party.Length);
        all[^1] = Sample("Chocobo", 0, 60000, 0, 0, 0) with { IsCompanion = true };
        return all;
    }

    // The bars to draw. With "Show yourself" off (and not previewing) your own bar is left out; the others keep the game's order and your
    // chocobo stays (it was added because there were members, so it does not depend on you being drawn).
    private static List<UnitSnapshot> BuildMembers(GameSnapshot snapshot, PartyListSettings settings, bool preview)
    {
        var members = BuildAllMembers(snapshot, settings);

        if (!settings.ShowYourself && !preview && snapshot.Player is { } me)
            members.RemoveAll(unit => unit.EntityId == me.EntityId && !unit.IsCompanion);

        return members;
    }

    // The party in the chosen order, then your chocobo if wanted.
    private static List<UnitSnapshot> BuildAllMembers(GameSnapshot snapshot, PartyListSettings settings)
    {
        var party = snapshot.Party;
        var result = new List<UnitSnapshot>(party.Count + 1);

        // Alone, and the game is set to show its list alone: you are the only member.
        if (party.Count == 0 && snapshot.Context.PartyListWhenSolo && snapshot.Player is not null)
        {
            result.Add(snapshot.Player);

            if (snapshot.Chocobo is not null)
                result.Add(snapshot.Chocobo);

            return result;
        }

        // Alone with the game set to hide its list alone: the game's HUD agent still lists you as the only member, so it is hidden here
        // (the Party page preview and the Unlock Mode still show the sample, because an empty list makes them draw it).
        if (!snapshot.Context.PartyListWhenSolo && snapshot.Context.SoloOptionRaw >= 0 && snapshot.Player is not null &&
            party.Count == 1 && party[0].EntityId == snapshot.Player.EntityId)
        {
            return result;
        }

        // The order is the game's own party list (so the macros <2>, <3>... keep pointing at the same members).
        result.AddRange(party);

        // Like the game, the chocobo only shows while you are in a party.
        if (result.Count > 0 && snapshot.Chocobo is not null)
            result.Add(snapshot.Chocobo);

        return result;
    }

    private static UnitSnapshot Sample(string name, uint job, uint hp, uint mp, uint maxMp, byte shield) =>
        new(0, name, job, 100, hp, 100000, mp, maxMp, hp == 0, null, Array.Empty<StatusSnapshot>(), true, shield);

    // ---------------------------------------------------------------- hiding the game's list

    private unsafe void OnNativePreDraw(AddonEvent type, AddonArgs args)
    {
        var look = plugin.Configuration.HudBars.Party.Look;
        if (!look.Enabled || !plugin.CanHideNative("party list", HealthSections))
            return;

        hider.Hide(args);
    }

    /// <summary>Gives the game's list back when ours is off or not working. Runs every frame from Plugin.Draw, even while our Draw is resting after a failure.</summary>
    public void RestoreNative()
    {
        var look = plugin.Configuration.HudBars.Party.Look;
        hider.ShowAgain(_ => look.Enabled && plugin.CanHideNative("party list", HealthSections));
    }

    // ---------------------------------------------------------------- drawing

    public void Draw()
    {
        var snapshot = plugin.GameData.Current;
        // The page of the menu asks for the preview every frame it is open; never during combat, so a made-up member can't stay in a real fight.
        var menuPreview = PreviewRequested && !snapshot.Context.InCombat;
        var preview = menuPreview || plugin.Layout.UnlockMode || plugin.Layout.IsPreviewing(PartyElement.Id);
        PreviewRequested = false;

        var settings = plugin.Configuration.HudBars.Party;
        if (!settings.Look.Enabled)
            return;

        MoveAllianceLetter(settings);

        if (!plugin.Layout.IsShown(PartyElement, preview))
        {
            PartyElement.DisplayRect = null;
            return;
        }

        IReadOnlyList<UnitSnapshot> members = BuildMembers(snapshot, settings, preview);
        var isSample = false;

        if (members.Count == 0)
        {
            if (!preview)
            {
                PartyElement.DisplayRect = null;
                return;
            }

            members = SamplePartyWithChocobo;
            isSample = true;
        }
        else if (menuPreview)
        {
            members = WithPreviewLeader(WithPreviewCutscene(members));
        }

        // The raise: real casts on dead members; the preview shows one dead member being raised so the icon can be placed.
        var raises = isSample || !settings.ShowRaiseIcon ? null : RaisesOn(snapshot.Party);
        var previewRaise = -1;
        if (settings.ShowRaiseIcon)
        {
            if (isSample)
                previewRaise = members.Count - 2;
            else if (menuPreview)
                (members, previewRaise) = WithPreviewRaise(members, snapshot.Player?.EntityId ?? 0u);
        }

        var scale = UiScale.Overlay;
        var (_, size) = LayoutManager.GetRect(PartyElement.Layout);

        // The MP bar is a bar of its own that can sit anywhere around the member's bar. A member that shows it takes the area of the bar and
        // the MP bar together, one that does not takes the bar alone: so the visible space between two members is always the same.
        var gap = MathF.Round(settings.RowSpacingPx * scale);
        var mpTop = 0f;
        var mpBottom = size.Y;
        if (settings.MpMode != PartyMpMode.Off)
        {
            var (mpPos, mpSize) = MpRect(settings, Vector2.Zero, size, scale);
            mpTop = MathF.Min(0f, mpPos.Y);
            mpBottom = MathF.Max(size.Y, mpPos.Y + mpSize.Y);
        }

        // The box of the list holds the 9 slots with the biggest extent, so it never changes size.
        var biggest = mpBottom - mpTop;
        var boxHeight = (BoxSlots - 1) * (biggest + gap) + biggest;

        // The anchors apply to the whole box of the list, not to its first bar.
        var pos = LayoutManager.GetBoxPos(PartyElement.Layout, new Vector2(size.X, boxHeight));

        // Top and height of the slot of each member.
        var tops = new float[members.Count];
        var heights = new float[members.Count];
        var total = 0f;
        for (var i = 0; i < members.Count; i++)
        {
            var withMp = settings.MpMode != PartyMpMode.Off && ShowsMp(settings.MpMode, members[i]);
            tops[i] = withMp ? mpTop : 0f;
            heights[i] = withMp ? mpBottom - mpTop : size.Y;
            total += heights[i] + (i > 0 ? gap : 0f);
        }

        var targetId = snapshot.Target?.EntityId;
        var drawList = ImGui.GetBackgroundDrawList();

        // The rows go one under the other from the top of the box; with "Start from the bottom" the whole stack sits at the bottom of it
        // (the empty space is on top). The order of the members does not change (macros <2>, <3>).
        var cursor = settings.StartFromBottom ? pos.Y + MathF.Max(0f, boxHeight - total) : pos.Y;
        var firstRow = new Vector2(pos.X, cursor);

        for (var i = 0; i < members.Count; i++)
        {
            var member = members[i];
            var rowPos = new Vector2(pos.X, cursor - tops[i]);
            cursor += heights[i] + gap;

            var selected = isSample ? i == PreviewSelectedIndex : targetId is not null && member.EntityId == targetId;

            var index = i;

            // The raise being cast on this member (0 = none).
            var raiseActionId = index == previewRaise ? PreviewRaiseActionId()
                : raises is not null && raises.TryGetValue(member.EntityId, out var castRaise) ? castRaise : 0u;

            // Drawn around the game's own right click menu, never over it.
            plugin.GameCover.Draw(rowPos, size, 400f * scale, () =>
            {
                DrawMember(drawList, settings, member, rowPos, size, selected, raiseActionId);

                // The rows of enhancements and enfeeblements next to the bar.
                var playerId = snapshot.Player?.EntityId ?? 0u;

                IReadOnlyList<StatusSnapshot> enhancements = isSample
                    ? new ArraySegment<StatusSnapshot>(StatusRowRenderer.PreviewEnhancements, 0, Math.Min(StatusRowRenderer.PreviewEnhancements.Length, 2 + index % 4))
                    : member.Statuses;

                IReadOnlyList<StatusSnapshot> enfeeblements = isSample
                    ? new ArraySegment<StatusSnapshot>(StatusRowRenderer.PreviewEnfeeblements, 0, index % 3 + 1)
                    : member.Statuses;

                plugin.StatusRows.DrawRows(drawList, settings.Enhancements, settings.Enfeeblements, enhancements, enfeeblements, isSample, playerId, rowPos, size, "party");

                // The cast of the member, for those who use it (the menu shows a sample on every bar).
                if (settings.ProgressBar.Enabled)
                {
                    var (castPos, castSize) = ProgressBarRect(settings, rowPos, size, scale);
                    plugin.ProgressBarSystem.DrawMemberBar(settings.ProgressBar, member.Cast, castPos, castSize, isSample || menuPreview);
                }
            });

            // Clicks only for real members, and not while the boxes are being moved.
            if (!isSample && !plugin.Layout.UnlockMode)
            {
                plugin.HudBarSystem.HandleClicks($"party.{member.EntityId}", rowPos, size, member);

                // A member whose name is replaced by Dead, Offline, Other area... shows it in a small box while the mouse is over his bar.
                if (AwayTag(member) is not null && IsHovered(rowPos, size))
                    plugin.StatusRows.ShowTextTooltip(member.Name);

                // Your chocobo shows the time it has left out while the mouse is over its bar.
                else if (member.IsCompanion && plugin.GameData.ChocoboSecondsLeft > 0f && IsHovered(rowPos, size))
                    plugin.StatusRows.ShowTextTooltip($"Time left: {FormatTimeLeft(plugin.GameData.ChocoboSecondsLeft)}");
            }
        }

        // The letter of your own party, placed over the rows that are drawn (not over the whole box, which is empty at the top or bottom when the party is small).
        if (settings.ShowAllianceLetter)
        {
            var letter = snapshot.OwnAllianceLetter;
            if (letter == '\0' && (isSample || menuPreview))
                letter = 'A';

            if (letter != '\0')
            {
                settings.AllianceLetter.Enabled = true;
                plugin.HudBarSystem.DrawText(drawList, letter.ToString(), settings.AllianceLetter, firstRow, new Vector2(size.X, total));
            }
        }

        // Made-up data is always marked, so it is never taken for real.
        if (menuPreview && !plugin.Layout.UnlockMode)
            PreviewBadge.Draw(drawList, firstRow);

        // In unlock mode the box is the whole stack of bars.
        PartyElement.DisplayRect = (pos, new Vector2(size.X, boxHeight));
    }

    // Once: the letter of your own party used to be set in the Alliance List page. What was saved there moves here.
    private void MoveAllianceLetter(PartyListSettings settings)
    {
        if (settings.AllianceLetterMoved)
            return;

        settings.AllianceLetterMoved = true;
        var old = plugin.Configuration.HudBars.Alliance;
        if (old.ShowOwnLetter)
        {
            settings.ShowAllianceLetter = true;
            settings.AllianceLetter = old.OwnLetter;
            old.ShowOwnLetter = false;
        }

        plugin.RequestSave();
    }

    // The page of the menu shows the crown on the first member when nobody leads (alone, or a party the game does not say the leader of), so the icon can
    // be placed. The list is a copy: the real data is not touched.
    private static IReadOnlyList<UnitSnapshot> WithPreviewLeader(IReadOnlyList<UnitSnapshot> members)
    {
        if (members.Any(m => m.IsLeader))
            return members;

        var index = -1;
        for (var i = 0; i < members.Count; i++)
        {
            if (!members[i].IsCompanion)
            {
                index = i;
                break;
            }
        }

        if (index < 0)
            return members;

        var copy = new List<UnitSnapshot>(members);
        copy[index] = copy[index] with { IsLeader = true };
        return copy;
    }

    // With a real party, the page of the menu shows one member (not you) watching a cutscene when nobody really is, so the icon can be placed.
    // The rest of the party stays real. The list is a copy: the real data is not touched.
    private static IReadOnlyList<UnitSnapshot> WithPreviewCutscene(IReadOnlyList<UnitSnapshot> members)
    {
        if (members.Any(m => m.Presence == Presence.ViewingCutscene))
            return members;

        var index = -1;
        for (var i = 0; i < members.Count; i++)
        {
            if (!members[i].IsPlayer && !members[i].IsCompanion)
            {
                index = i;
                break;
            }
        }

        var copy = new List<UnitSnapshot>(members);

        if (index < 0)
        {
            // Nobody but you (alone with the game's option "show the list when alone", or the only member): a made-up member is added before
            // the chocobo, so the icon has a bar to be placed on.
            var at = copy.FindIndex(m => m.IsCompanion);
            copy.Insert(at < 0 ? copy.Count : at, SampleParty[1] with { Presence = Presence.ViewingCutscene });
            return copy;
        }

        copy[index] = copy[index] with { Presence = Presence.ViewingCutscene };
        return copy;
    }

    // The page of the menu shows one dead member being raised (a copy: the real data is not touched). The last member who is not you is the one;
    // when there is nobody else, a made-up dead member is added before the chocobo.
    private static (IReadOnlyList<UnitSnapshot> Members, int Index) WithPreviewRaise(IReadOnlyList<UnitSnapshot> members, uint playerId)
    {
        var index = -1;
        for (var i = members.Count - 1; i >= 0; i--)
        {
            if (!members[i].IsCompanion && members[i].EntityId != playerId && members[i].Presence == Presence.Here)
            {
                index = i;
                break;
            }
        }

        var copy = new List<UnitSnapshot>(members);

        if (index < 0)
        {
            var at = copy.FindIndex(m => m.IsCompanion);
            index = at < 0 ? copy.Count : at;
            copy.Insert(index, SampleParty[^1]);
            return (copy, index);
        }

        copy[index] = copy[index] with { IsDead = true, Hp = 0 };
        return (copy, index);
    }

    private static uint PreviewRaiseActionId()
    {
        if (previewRaiseActionId == 0)
            previewRaiseActionId = TrackerPresets.FindAction("Raise", 24);

        return previewRaiseActionId;
    }

    // The time left of the chocobo as minutes and seconds (with hours when there are some): 45:12, 1:05:00.
    private static string FormatTimeLeft(float seconds)
    {
        var span = TimeSpan.FromSeconds(Math.Ceiling(seconds));
        return span.TotalHours >= 1d ? $"{(int)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}" : $"{span.Minutes}:{span.Seconds:00}";
    }

    private bool IsHovered(Vector2 pos, Vector2 size)
    {
        if (plugin.GameCover.Contains(ImGui.GetIO().MousePos))
            return false;

        return ImGui.IsMouseHoveringRect(pos, pos + size, false) && !ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow);
    }

    // The game's own job icons: 62000 + job id (plain) or 62100 + job id (light). Crafters and gatherers (jobs 8-18) have them too.
    private static uint JobIconId(uint jobId, PartyJobIconStyle style) =>
        (style == PartyJobIconStyle.Light ? 62100u : 62000u) + jobId;

    private void DrawMember(ImDrawListPtr drawList, PartyListSettings settings, UnitSnapshot member, Vector2 pos, Vector2 size, bool selected, uint raiseActionId = 0)
    {
        var fadeMark = DrawListFade.Mark(drawList);
        var look = settings.Look;
        var scale = UiScale.Overlay;
        var max = pos + size;

        var rounding = MathF.Round(GlobalColors.Current.Rounding * scale);
        var thickness = MathF.Max(1f, MathF.Round(scale));

        var fraction = member.MaxHp == 0 ? 0f : Math.Clamp(member.Hp / (float)member.MaxHp, 0f, 1f);
        var fillColor = plugin.HudBarSystem.HpColor(look, member, true);

        // Background, then the HP. The right end of the fill is straight, except when the HP is full.
        drawList.AddRectFilled(pos, max, ImGui.GetColorU32(look.BackgroundColor), rounding);

        var fillRight = MathF.Round(pos.X + size.X * fraction);
        if (fillRight > pos.X)
            FillRounded(drawList, pos, max, fillRight, ImGui.GetColorU32(fillColor), rounding, ImDrawFlags.RoundCornersAll);

        // What was just lost or healed (the ghost of the bar).
        if (member.Presence == Presence.Here)
            HpGhost.Draw(drawList, member.EntityId, 1, fraction, member.MaxHp, pos, max, fillColor, rounding);

        if (member.ShieldPercent > 0)
            HudBarModule.DrawShield(drawList, look, pos, size, fraction, rounding, member.ShieldPercent);

        // The ring of the member you have targeted is the border itself painted in the ring color (Appearance > Target ring color).
        BorderStyle.BarRect(drawList, pos, max, ImGui.GetColorU32(selected ? plugin.Configuration.TargetRingColor : look.BorderColor), rounding, ImDrawFlags.None, thickness, selected);

        if (!member.IsCompanion && ShowsMp(settings.MpMode, member) && member.MaxMp > 0)
            DrawMpBar(drawList, settings, member, pos, size);

        // The texts last, over everything (the ring too: a name at the very top of the bar must not be cut by it).
        // A member who is away (offline, in another area, too far) or dead is faded, and his name is replaced by what is happening.
        var raising = raiseActionId != 0 && settings.ShowRaiseIcon && member.Presence == Presence.Here && (member.IsDead || member.Hp == 0);
        var away = AwayTag(member, raising);

        // Out of reach (the game's own range and sight check): faded like the rest, and his name stays.
        var dimmed = away is null && plugin.Configuration.HudBars.FadeOf(settings.Look.FadeOutOfReach, false) && member.Presence == Presence.Here && !member.IsCompanion &&
            ReachCheck.IsOutOfReach(member.EntityId, false);
        var name = away is not null
            ? away
            : UnitTextFormatter.FormatName(member.Name, look.NameFormat, true, look.NameFormatOnlyPlayers);

        // The icon of the raise goes behind the text, placed like the cutscene icon (an anchor on the bar, an anchor on the icon and offsets), and it is
        // not faded like the dead bar: the bar is faded first, then the icon, then the texts start a new fade of their own.
        if (raising)
        {
            DrawListFade.FadeSince(drawList, fadeMark, Fade.Alpha);

            if (RaiseActions().TryGetValue(raiseActionId, out var raiseIconId) && raiseIconId != 0)
            {
                var side = MathF.Max(MathF.Round(settings.RaiseIconSizePx * scale), 4f);
                var attach = pos + size * settings.RaiseIconBarAnchor.Fraction() + new Vector2(settings.RaiseIconOffsetX, settings.RaiseIconOffsetY) * scale;
                var raiseMin = attach - new Vector2(side, side) * settings.RaiseIconBarAnchor.Fraction();
                raiseMin = new Vector2(MathF.Round(raiseMin.X), MathF.Round(raiseMin.Y));
                var raiseTexture = Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(raiseIconId)).GetWrapOrEmpty();

                // Like the icons of the trackers: the empty margins of the game's icon are cut so the art fills the box, and the corners are rounded
                // with the same rounding as the rest of the interface (never more than half of the side).
                var raiseMargins = IconMargins.Get(raiseIconId);
                var (raiseUv0, raiseUv1) = TrackerEngine.IconUv(new Vector2(side, side), 1f, raiseMargins.Left, raiseMargins.Top, raiseMargins.Right, raiseMargins.Bottom);
                var raiseRounding = MathF.Min(MathF.Round(GlobalColors.Current.Rounding * scale), side / 2f);

                drawList.AddImageRounded(raiseTexture.Handle, raiseMin, raiseMin + new Vector2(side, side), raiseUv0, raiseUv1, 0xFFFFFFFFu, raiseRounding, ImDrawFlags.RoundCornersAll);
            }

            fadeMark = DrawListFade.Mark(drawList);
        }
        // The name is shortened with "..." when it would go out of the bar or run into the HP text.
        var hpText = UnitTextFormatter.FormatValue(look, member.Hp, member.MaxHp);
        var hpArea = plugin.HudBarSystem.MeasureText(hpText, look.Hp, pos, size);
        plugin.HudBarSystem.NameReserve(look, member, !member.IsCompanion, name, out var reserveBefore, out var reserveAfter);
        var nameRect = plugin.HudBarSystem.DrawText(drawList, name, look.Name, pos, size, fitInBox: true, avoid: hpArea, reserveBefore: reserveBefore, reserveAfter: reserveAfter);

        plugin.HudBarSystem.DrawText(drawList, hpText, look.Hp, pos, size);

        // The job icon and the level: the same ones as every other frame (next to the name or free over the bar).
        plugin.HudBarSystem.DrawNameParts(drawList, look, member, !member.IsCompanion, pos, size, nameRect);

        if (away is not null || dimmed)
            DrawListFade.FadeSince(drawList, fadeMark, Fade.Alpha);

        // The icon of someone watching a cutscene is drawn after the fade, so it stays clear on a faded bar.
        if (settings.ShowCutsceneIcon && member.Presence == Presence.ViewingCutscene && GameDataProvider.CutsceneIconId != 0)
        {
            var side = MathF.Max(MathF.Round(settings.CutsceneIconSizePx * scale), 4f);
            var attach = pos + size * settings.CutsceneIconBarAnchor.Fraction() + new Vector2(settings.CutsceneIconOffsetX, settings.CutsceneIconOffsetY) * scale;
            var iconMin = attach - new Vector2(side, side) * settings.CutsceneIconBarAnchor.Fraction();
            iconMin = new Vector2(MathF.Round(iconMin.X), MathF.Round(iconMin.Y));
            var cutsceneTexture = Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(GameDataProvider.CutsceneIconId)).GetWrapOrEmpty();

            drawList.AddImage(cutsceneTexture.Handle, iconMin, iconMin + new Vector2(side, side), new Vector2(0f, 0f), new Vector2(1f, 1f), 0xFFFFFFFFu);
        }

        // The crown of the party leader, also after the fade.
        if (settings.ShowLeaderIcon && member.IsLeader && GameDataProvider.PartyLeaderIconId != 0)
        {
            var side = MathF.Max(MathF.Round(settings.LeaderIconSizePx * scale), 4f);
            var attach = pos + size * settings.LeaderIconBarAnchor.Fraction() + new Vector2(settings.LeaderIconOffsetX, settings.LeaderIconOffsetY) * scale;
            var iconMin = attach - new Vector2(side, side) * settings.LeaderIconBarAnchor.Fraction();
            iconMin = new Vector2(MathF.Round(iconMin.X), MathF.Round(iconMin.Y));
            var leaderTexture = Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(GameDataProvider.PartyLeaderIconId)).GetWrapOrEmpty();

            drawList.AddImage(leaderTexture.Handle, iconMin, iconMin + new Vector2(side, side), new Vector2(0f, 0f), new Vector2(1f, 1f), 0xFFFFFFFFu);
        }
    }

    // ---------------------------------------------------------------- helpers

    // What keeps a member from being "here": offline, another area, too far, or dead. Null when he is fine.
    private static string? AwayTag(UnitSnapshot member, bool raising = false) => member.Presence switch
    {
        Presence.Offline => "Offline",
        Presence.OtherArea => "Other area",
        Presence.OutOfRange => "Out of range",
        Presence.ViewingCutscene => "Viewing cutscene",
        _ => member.IsDead || member.Hp == 0 ? (raising ? "Raising" : "Dead") : null
    };

    // Fills a rounded box only up to <clipRight>. The box keeps its full rounded shape and is cut by a clip rectangle, so a
    // narrow fill (the stripe, a low HP) still follows the corners of the bar instead of sticking out of them.
    private static void FillRounded(ImDrawListPtr drawList, Vector2 min, Vector2 max, float clipRight, uint color, float rounding, ImDrawFlags flags)
    {
        drawList.PushClipRect(min, new Vector2(MathF.Min(clipRight, max.X), max.Y), true);
        BarGradient.Fill(drawList, min, max, color, rounding, flags, min.X, MathF.Min(clipRight, max.X));
        drawList.PopClipRect();
    }

    private static bool ShowsMp(PartyMpMode mode, UnitSnapshot member) => mode switch
    {
        PartyMpMode.Off => false,
        PartyMpMode.Healers => Array.IndexOf(HealerJobs, member.JobId) >= 0,
        PartyMpMode.HealersAndRaisers => Array.IndexOf(HealerJobs, member.JobId) >= 0 || Array.IndexOf(RaiserJobs, member.JobId) >= 0,
        _ => true
    };

    // Where the MP bar goes: a point of the MP bar on a point of the member's bar, moved by the offsets (plus Y is up in the page, saved downwards).
    private static (Vector2 Pos, Vector2 Size) MpRect(PartyListSettings settings, Vector2 pos, Vector2 size, float scale)
    {
        var width = settings.MpWidthPx > 0 ? MathF.Round(settings.MpWidthPx * scale) : size.X;
        var height = MathF.Max(2f, MathF.Round(settings.Look.MpHeightPx * scale));
        var mpSize = new Vector2(width, height);

        var attach = pos + size * settings.MpBarAnchor.Fraction() + new Vector2(settings.MpOffsetX, settings.MpOffsetY) * scale;
        var mpPos = attach - mpSize * settings.MpBarAnchor.Fraction();
        return (new Vector2(MathF.Round(mpPos.X), MathF.Round(mpPos.Y)), mpSize);
    }

    // Where the progress bar goes: a point of the bar on the same point of the member's bar, moved by the offsets (plus Y is up in the page, saved downwards).
    private static (Vector2 Pos, Vector2 Size) ProgressBarRect(PartyListSettings settings, Vector2 pos, Vector2 size, float scale)
    {
        var width = settings.ProgressBarWidthPx > 0 ? MathF.Round(settings.ProgressBarWidthPx * scale) : size.X;
        var height = MathF.Max(2f, MathF.Round(settings.ProgressBarHeightPx * scale));
        var barSize = new Vector2(width, height);

        var attach = pos + size * settings.ProgressBarAnchor.Fraction() + new Vector2(settings.ProgressBarOffsetX, settings.ProgressBarOffsetY) * scale;
        var barPos = attach - barSize * settings.ProgressBarAnchor.Fraction();
        return (new Vector2(MathF.Round(barPos.X), MathF.Round(barPos.Y)), barSize);
    }

    private static void DrawMpBar(ImDrawListPtr drawList, PartyListSettings settings, UnitSnapshot member, Vector2 pos, Vector2 size)
    {
        var look = settings.Look;
        var scale = UiScale.Overlay;
        var (mpPos, mpSize) = MpRect(settings, pos, size, scale);
        var mpMax = mpPos + mpSize;

        var rounding = MathF.Min(MathF.Round(GlobalColors.Current.Rounding * scale), MathF.Min(mpSize.X, mpSize.Y) / 2f);
        var fraction = Math.Clamp(member.Mp / (float)member.MaxMp, 0f, 1f);

        drawList.AddRectFilled(mpPos, mpMax, ImGui.GetColorU32(look.MpBackgroundColor), rounding);

        var fillRight = MathF.Round(mpPos.X + mpSize.X * fraction);
        if (fillRight > mpPos.X)
            FillRounded(drawList, mpPos, mpMax, fillRight, ImGui.GetColorU32(look.MpColor), rounding, ImDrawFlags.RoundCornersAll);

        BorderStyle.BarRect(drawList, mpPos, mpMax, ImGui.GetColorU32(look.BorderColor), rounding, ImDrawFlags.None, MathF.Max(1f, MathF.Round(scale)));
    }
}
