using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Chat;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Interface.ImGuiSeStringRenderer;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Utility;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Component.GUI;
using NahjaUI.Core.Layout;
using NahjaUI.Core.Ui;
using NahjaUI.Game;

namespace NahjaUI.Modules.Chat;

/// <summary>What is drawn behind the chat.</summary>
public enum ChatPanel
{
    /// <summary>A window with the colors of the theme.</summary>
    Window,

    /// <summary>No window: the text goes over the game, with an optional see-through background.</summary>
    Transparent
}

/// <summary>What the user can change about the chat of NahjaUI.</summary>
[Serializable]
public class ChatSettings
{
    /// <summary>Off by default: it is still being polished, so the game's own chat stays until the user switches this one on.</summary>
    public bool Enabled { get; set; }

    public int WidthPx { get; set; } = 420;
    public int HeightPx { get; set; } = 220;
    public int TextSize { get; set; } = 12;
    public bool ShowTime { get; set; } = true;

    public ChatPanel Panel { get; set; } = ChatPanel.Window;

    /// <summary>The tabs (and the line under them) are only seen while the mouse is over the chat; the window is cut to the lines meanwhile.</summary>
    public bool TabsOnMouseOver { get; set; } = true;

    /// <summary>The box to write and the channel list are only seen while the mouse is over the chat or the box is in use.</summary>
    public bool InputOnMouseOver { get; set; } = true;

    /// <summary>With the transparent panel: how much of the background colour is drawn behind the chat, in percent (0 is nothing).</summary>
    public int BackgroundOpacity { get; set; } = 35;

    /// <summary>The kind of message (the game's chat type) that the typed text goes to: 10 is Say.</summary>
    public int SendKind { get; set; } = 10;
}

/// <summary>
/// A chat of NahjaUI, read only (phase 1): the messages that the game shows, in a window with tabs. It does not hide or replace the game's chat (that is where you still
/// write). The tabs are the game's own default ones: which kinds of message go in each one comes from the game's table of chat filters (its "Preset" column is
/// a bit for General, one for Battle and one for Event), so nothing is written by hand. /// The Battle tab also uses the "Caster" and "Target" columns of that table (who does it and to whom), compared with the relation that the game gives to each message.
/// The messages are only the ones that arrive while the plugin is loaded (nothing is read from the game's own history).
/// </summary>
internal sealed unsafe class ChatModule : IDisposable
{
    private const int MaxLines = 500;

    // The bits of the "Preset" column of the table of chat filters: the default tabs of the game's chat.
    private const int PresetGeneral = 1;
    private const int PresetBattle = 2;
    private const int PresetEvent = 4;

    // The kinds of message of the game's announcements (Dalamud's XivChatType.Urgent and XivChatType.Notice).
    private const int UrgentKind = 2;
    private const int NoticeKind = 3;

    // The rows of the game's text table with the names of the tabs ("General", "Battle", "Event").
    private const uint GeneralNameRow = 662;
    private const uint BattleNameRow = 663;
    private const uint EventNameRow = 665;

    // In the table, "any entity" is this value; otherwise the column is a mask with one bit per kind of entity (bit 1 = you, bit 2 = party member, 5 = enemy...).
    private const int AnyEntity = 65535;

    // A message: when, the kind, who does it and to whom, and what it says as the encoded string of the game (sender, ": " and message, links and icons included).
    // The cache keeps what is drawn of it, so it is not built again in every frame.
    private readonly record struct ChatLine(DateTime Time, int Kind, int Source, int Target, byte[] Data, string[] Names, LineCache Cache, uint JobId);

    // The encoded string of a line in each of its variants (with the time or not, with the names changed by streamer mode or not), built the first time it is drawn.
    private sealed class LineCache
    {
        private static int lastId;

        public readonly int Id = Interlocked.Increment(ref lastId);
        public readonly byte[]?[] Variants = new byte[4][];
    }

    // A player that a message links to: the name and the world, to be able to write to them.
    private readonly record struct PlayerRef(string Name, string World);

    private readonly record struct TabRule(int Kind, int Caster, int Target);

    // A channel that can be written to: the kind of message, its name (the game's) and the command that makes the game write to it (the game's, in its language).
    private readonly record struct Channel(int Kind, string Name, string Command);

    // The rows of the game's table of text commands for each channel (kind of message -> row): Say, Shout, Yell, Party, Alliance, Free Company, Linkshells 1 to 8,
    // Cross-world Linkshells 1 to 8, Novice Network and PvP Team. The words of the commands come from that table, so they are the ones of the game's language.
    private static readonly (int Kind, uint Row)[] ChannelRows =
    {
        (10, 102), (11, 103), (30, 117), (14, 105), (15, 119), (24, 115),
        (16, 107), (17, 108), (18, 109), (19, 110), (20, 111), (21, 112), (22, 113), (23, 114),
        (37, 13), (101, 14), (102, 15), (103, 16), (104, 17), (105, 18), (106, 19), (107, 20),
        (27, 101), (36, 91)
    };

    // The rows of the table of text commands for joining the Novice Network ("/novicenetwork on" connects and turns on the auto-join of the game).
    private const uint NoviceNetworkRow = 237;

    // The row of the text command "/tell" and the text of the game's own entry "Send Tell" of the menu of a player name.
    private const uint TellRow = 104;
    private const uint SendTellTextRow = 50;

    // The text of the game's own button "Join Novice Network".
    private const uint JoinNoviceNetworkTextRow = 1098;

    private readonly List<Channel> channels = new();

    // Every word the game takes for a channel (/s, /say, /p, /party, /fc...), from its table of text commands, lower case, with the kind of message it writes to.
    private readonly Dictionary<string, int> channelWords = new(StringComparer.Ordinal);

    // Frames left to send the End key to our box (to leave the cursor after the text, not selecting it) once it has the focus.
    private int cursorToEnd;
    private string noviceNetworkCommand = string.Empty;
    private string joinNoviceNetworkText = "Join Novice Network";
    private string typed = string.Empty;
    private string tellCommand = string.Empty;
    private string sendTellText = "Send Tell";

    // The player a click on a name chose (the menu of the name is about them) and the one the next messages go to as a tell (null: the selected channel).
    private PlayerRef menuPlayer;
    private bool openPlayerMenu;
    private PlayerRef? tellTarget;

    // The game's log is read once, when the player is in the game, to start with the messages that were already there (not only the ones from the plugin loading).
    private bool historyRead;
    private bool focusInput;

    // The box to write is open: from the moment it takes the keyboard until Escape, a message sent or a click away. While it is, the focus that something steals is given back.
    private bool typing;
    private bool inputActive;
    private bool gameInputWasActive;
    private int takeOverWait;

    // The windows of the game's chat: NahjaUI's chat replaces them while it is on.
    private static readonly string[] GameChatNames = { "ChatLog", "ChatLogPanel_0", "ChatLogPanel_1", "ChatLogPanel_2", "ChatLogPanel_3" };

    private readonly Plugin plugin;
    private readonly object gate = new();
    // The lines of each tab, each with its own limit: the flood of a fight (damage, effects) fills the Battle one and never pushes out the messages of the others.
    private readonly List<ChatLine>[] tabLines = { new(), new(), new() };
    // The tabs, in the order of the game: General, Battle, Event.
    private readonly List<TabRule>[] tabRules = { new(), new(), new() };
    private readonly string[] tabNames = { "General", "Battle", "Event" };
    private bool previewThisFrame;

    public ChatModule(Plugin plugin)
    {
        this.plugin = plugin;

        Element = plugin.Layout.Register("chat", "Chat", new ElementLayout
        {
            ScreenAnchor = AnchorPoint.BottomLeft,
            SelfAnchor = AnchorPoint.BottomLeft,
            OffsetX = 20,
            OffsetY = -20,
            Width = 420,
            Height = 220
        });

        LoadTabs();
        Plugin.ChatGui.ChatMessageUnhandled += OnMessage;

        // The game's chat is not drawn while ours is on. Only the drawing is skipped: the window stays where it is and keeps working, so the game still opens its box when
        // the key to write is pressed, and that is what opens ours (WatchGameInput).
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, GameChatNames, HideGameChat);

        // The description of an item in a link is drawn by the chat itself (DrawItemTooltip). The one of the game would come from its own hidden chat, whose links are not where
        // ours are (so it only came up at some spots), and it is drawn under our window: it is not drawn while the mouse is over the chat.
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, "ItemDetail", HideGameItemDetail);
    }

    private bool mouseOverChat;

    // The chat hidden with its menu until the box to write is opened again (it is not saved: it starts shown each time the game starts).
    private bool chatHidden;

    private void HideGameItemDetail(AddonEvent type, AddonArgs args)
    {
        if (plugin.Configuration.Chat.Enabled && mouseOverChat)
            args.PreventOriginal();
    }

    internal LayoutElement Element { get; }

    public void Dispose()
    {
        Plugin.ChatGui.ChatMessageUnhandled -= OnMessage;
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreDraw, GameChatNames, HideGameChat);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreDraw, "ItemDetail", HideGameItemDetail);
        gameChatHider.ShowAll();
    }

    // The windows of the game's chat are hidden for real (not only not drawn): a window that is only not drawn still answers to the mouse, so the names and items of its
    // lines could be clicked, and their descriptions came up, where ours shows nothing. This includes "ChatLog", the one with the box to write: if the game stops opening its
    // box there when the key to write is pressed, that one goes back to being only not drawn (PreventOriginal) and the panels stay hidden.
    private readonly NativeWindowHider gameChatHider = new();

    private void HideGameChat(AddonEvent type, AddonArgs args)
    {
        if (plugin.Configuration.Chat.Enabled)
            gameChatHider.Hide(args);
    }

    // The game opens its box to write when the key for it is pressed (Enter, or the one the player chose, or / ). With the game's chat hidden that box is not seen: when it
    // opens, its focus is taken away and ours gets it. Only the moment it opens counts, so leaving ours with Escape is not undone by a box that stays marked as open.
    private void WatchGameInput()
    {
        try
        {
            var module = RaptureAtkModule.Instance();
            var pointer = Plugin.GameGui.GetAddonByName("ChatLog");
            if (module == null || pointer.IsNull)
                return;

            var chat = (AddonChatLog*)pointer.Address;
            var active = chat->TextInput != null && chat->TextInput->AtkComponentInputBase.IsActive && module->AtkModule.IsTextInputActive();

            // The game's box is given two frames after it opens: the character of the key that opened it ( / ) and the ones typed right away arrive in it a moment later,
            // and they are carried over to ours.
            if (active && !gameInputWasActive)
                takeOverWait = 2;

            if (active && takeOverWait > 0)
            {
                takeOverWait--;
                if (takeOverWait == 0)
                    TakeOver(chat);
            }
            else if (active && typing)
            {
                var stage = AtkStage.Instance();
                if (stage != null)
                    stage->ClearFocus();
            }

            if (!active)
                takeOverWait = 0;

            gameInputWasActive = active;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "NahjaUI: the box to write of the game's chat could not be read.");
        }
    }

    // The kinds of message of each default tab and the names of the tabs, from the game's data.
    private void LoadTabs()
    {
        try
        {
            foreach (var row in Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.LogFilter>())
            {
                var rule = new TabRule(row.LogKind, row.Caster, row.Target);

                if ((row.Preset & PresetGeneral) != 0)
                    tabRules[0].Add(rule);

                if ((row.Preset & PresetBattle) != 0)
                    tabRules[1].Add(rule);

                if ((row.Preset & PresetEvent) != 0)
                    tabRules[2].Add(rule);
            }

            // The game's own announcements (Urgent and Notice, the purple ones about events, maintenance and warnings) are not in the table of filters: the game
            // shows them in every tab whatever the filters say.
            foreach (var rules in tabRules)
            {
                rules.Add(new TabRule(UrgentKind, AnyEntity, AnyEntity));
                rules.Add(new TabRule(NoticeKind, AnyEntity, AnyEntity));
            }

            // An incoming tell is the kind next to the outgoing one (the table only has the outgoing one, "Tell").
            if (tabRules[0].Exists(rule => rule.Kind == 12))
                tabRules[0].Add(new TabRule(13, AnyEntity, AnyEntity));

            var filters = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.LogFilter>();
            var commands = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.TextCommand>();
            foreach (var (kind, commandRow) in ChannelRows)
            {
                if (!commands.TryGetRow(commandRow, out var command))
                    continue;

                var name = string.Empty;
                foreach (var row in filters)
                {
                    if (row.LogKind == kind && row.Category == 1)
                    {
                        name = row.Name.ExtractText();
                        break;
                    }
                }

                var text = command.Command.ExtractText();
                if (name.Length > 0 && text.Length > 0)
                {
                    channels.Add(new Channel(kind, name, text));

                    foreach (var word in new[] { command.Command.ExtractText(), command.ShortCommand.ExtractText(), command.Alias.ExtractText(), command.ShortAlias.ExtractText() })
                    {
                        if (word.Length > 0)
                            channelWords[word.ToLowerInvariant()] = kind;
                    }
                }
            }

            if (commands.TryGetRow(TellRow, out var tell))
                tellCommand = tell.Command.ExtractText();

            if (commands.TryGetRow(NoviceNetworkRow, out var novice))
                noviceNetworkCommand = novice.Command.ExtractText();

            var addons = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Addon>();
            if (addons.TryGetRow(SendTellTextRow, out var sendTell) && sendTell.Text.ExtractText() is { Length: > 0 } sendTellName)
                sendTellText = sendTellName;

            if (addons.TryGetRow(JoinNoviceNetworkTextRow, out var join) && join.Text.ExtractText() is { Length: > 0 } joinText)
                joinNoviceNetworkText = joinText;
            if (addons.TryGetRow(GeneralNameRow, out var general))
                tabNames[0] = general.Text.ExtractText();
            if (addons.TryGetRow(BattleNameRow, out var battle))
                tabNames[1] = battle.Text.ExtractText();
            if (addons.TryGetRow(EventNameRow, out var eventTab))
                tabNames[2] = eventTab.Text.ExtractText();
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "NahjaUI: the tabs of the chat could not be read from the game's data.");
        }
    }

    private void OnMessage(IChatMessage message)
    {
        try
        {
            var time = message.Timestamp > 0 ? DateTimeOffset.FromUnixTimeSeconds(message.Timestamp).LocalDateTime : DateTime.Now;
            Add(MakeLine(time, (int)((ushort)message.LogKind & 0x7F), (int)message.SourceKind, (int)message.TargetKind, message.Sender, message.Message));
        }
        catch
        {
            // A message that cannot be read is skipped; the game's chat never depends on this.
        }
    }

    private int selectedTab;
    private (int selectedTab, int count, int lastId, float height) lastScrollKey;

    // A message as the game gave it: sender, ": " (when there is a sender) and message, all as one encoded string. The renderer of Dalamud draws it later with the
    // icons (jobs, party numbers, world mark), the colours and the links that it carries.
    private static ChatLine MakeLine(DateTime time, int kind, int source, int target, SeString sender, SeString message)
    {
        // An emote (custom or standard) is shown by the game without its sender: the message already begins with the name.
        if (kind is 28 or 29)
        {
            var emote = ResolveAutoTranslate(EmoteLine(sender, message));
            return new ChatLine(time, kind, source, target, new SeString(emote).Encode(), PlayerNames(emote), new LineCache(), 0u);
        }

        var payloads = new List<Payload>();
        // The name of the sender takes the colour of the channel, like in the game's chat: the colours that the sender carries (the names in an alliance or in PvP come dark, made
        // for the game's own windows) are left out. The colour macros are the colour and edge payloads and the raw colour macro (code 0x13).
        // The number of the party (a boxed number) is left out, it says nothing here; the icon of the job is not kept as a payload: it is drawn apart with the icon of the
        // frames (the plain set), so the line only remembers which job it was.
        var jobId = 0u;
        foreach (var payload in sender.Payloads)
        {
            if (payload is UIForegroundPayload or UIGlowPayload || payload is RawPayload { Data: { Length: > 1 } data } && data[1] == 0x13)
                continue;

            if (payload is TextPayload { Text: { } text } && text.Any(IsPartyNumber))
            {
                var kept = new string(text.Where(c => !IsPartyNumber(c)).ToArray());
                if (kept.Length == 0)
                    continue;

                payloads.Add(new TextPayload(kept));
                continue;
            }

            if (jobId == 0 && payload is IconPayload { Icon: var icon } && JobOfIcon(icon) is var job and not 0)
            {
                jobId = job;
                continue;
            }

            payloads.Add(payload);
        }

        if (sender.Payloads.Count > 0)
            payloads.Add(new TextPayload(": "));

        payloads.AddRange(ResolveAutoTranslate(message.Payloads));
        return new ChatLine(time, kind, source, target, new SeString(payloads).Encode(), PlayerNames(payloads), new LineCache(), jobId);
    }

    // An Auto-Translate phrase is drawn here as its text between the game's brackets (the renderer shows nothing for the bare payload).
    private static List<Payload> ResolveAutoTranslate(IEnumerable<Payload> source)
    {
        var result = new List<Payload>();
        foreach (var payload in source)
        {
            if (payload is AutoTranslatePayload auto)
            {
                try
                {
                    result.AddRange(PhrasePayloads(auto.Text));
                    continue;
                }
                catch (Exception ex)
                {
                    Plugin.Log.Warning(ex, "NahjaUI: an Auto-Translate phrase could not be read.");
                }
            }

            result.Add(payload);
        }

        return result;
    }

    // The text of a phrase with the game's brackets (U+E040 and U+E041) painted as the game paints them: the opening one green, the closing one red.
    private static IEnumerable<Payload> PhrasePayloads(string text)
    {
        const char open = '\uE040';
        const char close = '\uE041';
        if (text.Length < 2 || text[0] != open || text[^1] != close)
            return new Payload[] { new TextPayload(text) };

        var inner = text[1..^1].Trim();
        var builder = new Lumina.Text.SeStringBuilder();
        builder.PushColorBgra(0xFF60DF2Eu).Append(open.ToString()).PopColor();
        builder.Append(inner);
        builder.PushColorBgra(0xFFE03737u).Append(close.ToString()).PopColor();
        return SeString.Parse(builder.ToReadOnlySeString().Data.Span).Payloads;
    }

    // The message of an emote, alone. The name that it begins with is plain text in some emotes: it is turned into a link to the player (the one of the sender), so it can be
    // clicked like every other name. When the message already links to a player, or the sender has no link, it is left as it came.
    private static List<Payload> EmoteLine(SeString sender, SeString message)
    {
        var payloads = new List<Payload>(message.Payloads);
        if (payloads.Any(payload => payload is PlayerPayload))
            return payloads;

        var link = sender.Payloads.OfType<PlayerPayload>().FirstOrDefault();
        if (link is null || string.IsNullOrEmpty(link.PlayerName))
            return payloads;

        // Only the first text counts: the name is the beginning of the message.
        var first = payloads.FindIndex(payload => payload is TextPayload);
        if (first < 0 || payloads[first] is not TextPayload { Text: { } text } || !text.StartsWith(link.PlayerName, StringComparison.Ordinal))
            return payloads;

        var rest = text.Substring(link.PlayerName.Length);
        if (rest.Length == 0)
            payloads.RemoveAt(first);
        else
            payloads[first] = new TextPayload(rest);

        payloads.Insert(first, new PlayerPayload(link.PlayerName, link.World.RowId));
        return payloads;
    }

    // The boxed numbers of the game's font (0 to 30) that mark the place in a party or alliance, and the ones that the game puts in front of your own name (\uE0E1 was seen
    // there; the eight of that set are taken, one for each place of a party).
    private static bool IsPartyNumber(char c) => (c >= '\uE08F' && c <= '\uE0AE') || (c >= '\uE0E1' && c <= '\uE0E8');

    // The job that an icon of the game's text stands for (the ids of the jobs of the game), or 0 when the icon is not a job.
    private static uint JobOfIcon(BitmapFontIcon icon)
    {
        var value = (int)icon;
        return value switch
        {
            >= 128 and <= 167 => (uint)(value - 127),    // Gladiator to Sage: jobs 1 to 40 in the same order
            170 => 41,                                   // Viper
            171 => 42,                                   // Pictomancer
            _ => 0u,
        };
    }

    // What is drawn of a line: its string with the time in front (when it is shown) and, in streamer mode, with every name changed.
    private static byte[] Build(ChatLine line, bool showTime, bool hidden)
    {
        var index = (showTime ? 1 : 0) | (hidden ? 2 : 0);
        if (line.Cache.Variants[index] is { } cached)
            return cached;

        var payloads = new List<Payload>();
        // A line with the icon of a job draws its time by itself, before the icon.
        if (showTime && line.JobId == 0)
            payloads.Add(new TextPayload($"[{line.Time:HH:mm}] "));

        foreach (var payload in SeString.Parse(line.Data).Payloads)
        {
            if (hidden && payload is TextPayload { Text: { } value } textPayload)
                textPayload.Text = Hide(value, line.Names);

            payloads.Add(payload);
        }

        var data = new SeString(payloads).Encode();
        line.Cache.Variants[index] = data;
        return data;
    }

    private void Add(ChatLine line)
    {
        lock (gate)
        {
            for (var tab = 0; tab < tabLines.Length; tab++)
            {
                if (!Matches(tabRules[tab], line))
                    continue;

                var list = tabLines[tab];
                list.Add(line);
                if (list.Count > MaxLines)
                    list.RemoveRange(0, list.Count - MaxLines);
            }
        }
    }

    // The names of the players that a message talks about, to be able to replace them in streamer mode: the ones the message links to as players, you
    // and your party (a name that is written without a link). The longest first, so a name is never cut by a shorter one.
    private static string[] PlayerNames(List<Payload> payloads)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);

        try
        {
            foreach (var payload in payloads)
            {
                if (payload is PlayerPayload player)
                    names.Add(player.PlayerName);
            }

            if (Plugin.ObjectTable.LocalPlayer is { } self)
                names.Add(self.Name.ToString());

            foreach (var member in Plugin.PartyList)
                names.Add(member.Name.ToString());
        }
        catch
        {
            // Whatever could not be read is simply not replaced.
        }

        names.RemoveWhere(name => string.IsNullOrWhiteSpace(name));
        var result = new List<string>(names);
        result.Sort((a, b) => b.Length.CompareTo(a.Length));
        return result.ToArray();
    }

    // The messages that the game's log already has (what the chat of the game shows when the plugin starts): they are read once, oldest first.
    // The game's list has no documented order, so it is put in order by the time of each message.
    private void ReadHistory()
    {
        historyRead = true;

        try
        {
            var module = RaptureLogModule.Instance();
            if (module is null)
                return;

            var found = new List<ChatLine>();
            for (var index = 0; index < MaxLines * 4; index++)
            {
                if (!module->GetLogMessageDetail(index, out var sender, out var body, out var kind, out var source, out var target, out var stamp))
                    break;

                if (stamp <= 0)
                    continue;

                found.Add(MakeLine(
                    DateTimeOffset.FromUnixTimeSeconds(stamp).LocalDateTime, kind & 0x7F, (int)source, (int)target,
                    SeString.Parse(sender), SeString.Parse(body)));
            }

            // Oldest first: when the game lists the newest first, the whole list is turned.
            if (found.Count > 1 && found[0].Time > found[^1].Time)
                found.Reverse();

            if (found.Count > 0)
            {
                // What arrived in this frame before the read is already in the game's list, so the tabs start again from it.
                lock (gate)
                {
                    foreach (var list in tabLines)
                        list.Clear();
                }

                foreach (var line in found)
                    Add(line);
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "NahjaUI: the log of the game could not be read.");
        }
    }

    // In streamer mode every name is the invented one (the same one the frames and the rest of NahjaUI use).
    private static string Hide(string text, string[] names)
    {
        if (!StreamerMode.ChatEnabled)
            return text;

        foreach (var name in names)
            text = text.Replace(name, StreamerMode.Name(name, true), StringComparison.Ordinal);

        return text;
    }

    // The line to write: the channel it goes to (a list of the game's channels) and the text. Enter sends it. A text that begins with / is a command and goes as it is.
    private void DrawInput(ChatSettings settings)
    {
        var current = channels.Find(channel => channel.Kind == settings.SendKind);
        if (current.Name is null && channels.Count > 0)
            current = channels[0];

        ImGui.SetNextItemWidth(Math.Min(150f, ImGui.GetContentRegionAvail().X * 0.4f));
        var preview = tellTarget is { } shown ? $"{sendTellText}: {DisplayName(shown.Name)}" : current.Name ?? string.Empty;
        var channelListOpen = ImGui.BeginCombo("##chat_channel", preview);
        var overChannelList = ImGui.IsItemHovered();
        var comboMin = ImGui.GetItemRectMin();
        var comboMax = ImGui.GetItemRectMax();
        if (channelListOpen)
        {
            comboOpen = true;
            foreach (var channel in channels)
            {
                if (ImGui.Selectable($"{channel.Name}##chat_channel_{channel.Kind}", channel.Kind == settings.SendKind))
                {
                    settings.SendKind = channel.Kind;
                    tellTarget = null;
                    plugin.RequestSave();
                    focusInput = true;
                }
            }

            ImGui.EndCombo();
        }

        ImGui.SameLine();
        ImGui.SetNextItemWidth(-1f);
        var comboOpenNow = comboOpen;
        comboOpen = false;

        // The list of channels is a window of its own that can go outside of the chat: the box to write stays drawn while it is open (the next frame reads this).
        comboWasOpen = comboOpenNow;

        // While the box is open, a focus that something took (a change of screen, an event of the game) is asked for again.
        if (typing && !inputActive && !autoMenu)
            focusInput = true;

        if (focusInput)
        {
            ImGui.SetKeyboardFocusHere();
            focusInput = false;
            typing = true;

            // A box that gets the focus selects its text: with text already in it (the / ) the cursor goes to the end instead, so the next letter does not replace it.
            if (typed.Length > 0)
                cursorToEnd = 3;
        }

        // What is written takes the colour of the channel it will go out by: a tell, the channel word at the start (/p, /fc...) or the one chosen in the list.
        var outKind = tellTarget is not null ? 12
            : typed.StartsWith('/') && channelWords.TryGetValue((typed.IndexOf(' ') is var colorWordEnd and > 0 ? typed[..colorWordEnd] : typed).ToLowerInvariant(), out var colorWordKind) ? colorWordKind
            : settings.SendKind;
        ImGui.PushStyleColor(ImGuiCol.Text, ColorOf(outKind));

        if (ImGui.InputText($"##chat_input_{inputGeneration}", ref typed, 500, ImGuiInputTextFlags.EnterReturnsTrue | ImGuiInputTextFlags.AllowTabInput))
        {
            var text = typed.Trim();
            typed = string.Empty;

            // What was sent is kept to bring it back with the arrow keys (the same one twice in a row is kept once).
            if (text.Length > 0 && (sentHistory.Count == 0 || sentHistory[^1] != text))
            {
                sentHistory.Add(text);
                if (sentHistory.Count > 50)
                    sentHistory.RemoveAt(0);
            }

            historyPosition = -1;

            // Like the game's box: sending closes it. The next press of the key to write opens it again.
            typing = false;

            // A channel word alone or at the start (/p, /a, /fc...) sets the channel that stays chosen, and what comes after it goes through that channel. Alone, nothing is sent.
            if (text.StartsWith('/'))
            {
                var wordEnd = text.IndexOf(' ');
                var word = (wordEnd < 0 ? text : text[..wordEnd]).ToLowerInvariant();
                if (channelWords.TryGetValue(word, out var chosenKind) && channels.Find(channel => channel.Kind == chosenKind) is { Name: not null } chosen)
                {
                    settings.SendKind = chosenKind;
                    tellTarget = null;
                    plugin.RequestSave();
                    current = chosen;
                    text = wordEnd < 0 ? string.Empty : text[(wordEnd + 1)..].Trim();
                }
            }

            if (text.Length > 0)
            {
                if (text.StartsWith('/'))
                    Send(text);
                else if (tellTarget is { } target && tellCommand.Length > 0)
                    Send($"{tellCommand} {target.Name}{(target.World.Length > 0 ? "@" + target.World : string.Empty)} {text}");
                else if (current.Command is not null)
                    Send($"{current.Command} {text}");
                else
                    Send(text);

                autoPhrases.Clear();
            }
        }

        ImGui.PopStyleColor();

        // Tab: the list of the game's phrases (Auto-Translate). The tab itself is not written.
        if (typed.Contains('\t'))
        {
            typed = typed.Replace("\t", string.Empty);
            RestartInput();
            OpenAutoMenu();
        }

        inputActive = ImGui.IsItemActive();
        var overInput = ImGui.IsItemHovered();
        var inputMin = ImGui.GetItemRectMin();
        var inputMax = ImGui.GetItemRectMax();

        // The arrow up brings back what was sent before, the arrow down goes forward again (and ends in what was being written).
        if (ImGui.IsItemEdited())
        {
            historyPosition = -1;
        }
        else if (inputActive && sentHistory.Count > 0)
        {
            if (ImGui.IsKeyPressed(ImGuiKey.UpArrow))
            {
                if (historyPosition == -1)
                {
                    historyDraft = typed;
                    historyPosition = sentHistory.Count - 1;
                }
                else if (historyPosition > 0)
                {
                    historyPosition--;
                }

                typed = sentHistory[historyPosition];
                RestartInput();
            }
            else if (ImGui.IsKeyPressed(ImGuiKey.DownArrow) && historyPosition != -1)
            {
                historyPosition++;
                if (historyPosition >= sentHistory.Count)
                {
                    historyPosition = -1;
                    typed = historyDraft;
                }
                else
                {
                    typed = sentHistory[historyPosition];
                }

                RestartInput();
            }
        }

        // The word of a channel at the start (/p , /fc , /s ...) is taken as that channel: the list of channels shows it and the word leaves the text.
        if (ImGui.IsItemEdited() && typed.StartsWith('/') && typed.IndexOf(' ') is var space and > 1
            && channelWords.TryGetValue(typed[..space].ToLowerInvariant(), out var wordKind) && channels.Exists(channel => channel.Kind == wordKind))
        {
            settings.SendKind = wordKind;
            tellTarget = null;
            typed = typed[(space + 1)..];
            plugin.RequestSave();
            cursorToEnd = 3;
        }

        if (cursorToEnd > 0)
        {
            cursorToEnd--;
            if (cursorToEnd == 1)
                ImGui.GetIO().AddKeyEvent(ImGuiKey.End, true);
            else if (cursorToEnd == 0)
                ImGui.GetIO().AddKeyEvent(ImGuiKey.End, false);
        }

        // The list of phrases (drawn before the keys below, so an Escape that closes it does not also leave the box).
        var menuWasOpen = autoMenu;
        DrawAutoMenu(inputMin, inputMax);

        // Escape leaves the box, and a click anywhere else too.
        if (typing && !menuWasOpen && ImGui.IsKeyPressed(ImGuiKey.Escape, false))
        {
            typing = false;
            inputActive = false;
            typed = string.Empty;
            autoPhrases.Clear();
        }
        else if (typing && !comboOpenNow && !comboOpen && ClickedOutside(inputMin, inputMax, comboMin, comboMax))
        {
            // A click anywhere but on the box to write (the world, the lines of the chat, another window) leaves it: the keys go back to the game. The box is made a new one
            // (another id), so it cannot stay as the item that has the keyboard.
            typing = false;
            inputActive = false;
            focusInput = false;
            inputGeneration++;
        }
        else
        {
            ReadButtons();
        }
    }

    // The buttons of the mouse as the system reports them. Clicks on the world of the game (the ones that move the camera or the character) do not always reach ImGui, so a
    // click that ImGui did not see is read from here.
    private static class Native
    {
        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int key);
    }

    private bool buttonsWereDown;

    private static bool AnyButtonDown()
        => (Native.GetAsyncKeyState(0x01) & 0x8000) != 0 || (Native.GetAsyncKeyState(0x02) & 0x8000) != 0 || (Native.GetAsyncKeyState(0x04) & 0x8000) != 0;

    private void ReadButtons() => buttonsWereDown = AnyButtonDown();

    // A button of the mouse went down this frame (for ImGui or for the system) with the cursor outside of the box to write and of the list of channels.
    private bool ClickedOutside(Vector2 inputMin, Vector2 inputMax, Vector2 comboMin, Vector2 comboMax)
    {
        var down = AnyButtonDown();
        var pressed = ImGui.IsMouseClicked(ImGuiMouseButton.Left) || ImGui.IsMouseClicked(ImGuiMouseButton.Right) || ImGui.IsMouseClicked(ImGuiMouseButton.Middle)
            || (down && !buttonsWereDown);
        buttonsWereDown = down;
        if (!pressed)
            return false;

        var mouse = ImGui.GetMousePos();
        bool Inside(Vector2 min, Vector2 max) => mouse.X >= min.X && mouse.Y >= min.Y && mouse.X < max.X && mouse.Y < max.Y;
        return !Inside(inputMin, inputMax) && !Inside(comboMin, comboMax);
    }

    // The menu of the right click on the chat, with what the game's own chat menu has that is not a setting of ours.
    private void DrawMenu()
    {
        if (openPlayerMenu)
        {
            openPlayerMenu = false;
            ImGui.OpenPopup("##nahjaui_chat_player");
        }

        if (ImGui.BeginPopup("##nahjaui_chat_player"))
        {
            if (tellCommand.Length > 0 && ImGui.Selectable($"{sendTellText}##chat_menu_tell"))
            {
                tellTarget = menuPlayer;
                focusInput = true;
            }

            ImGui.EndPopup();
        }

        if (!rightClickedLink && ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows) && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
            ImGui.OpenPopup("##nahjaui_chat_menu");

        if (!ImGui.BeginPopup("##nahjaui_chat_menu"))
            return;

        // Nothing of the chat is drawn until the key to write opens the box, as with the game's own chat.
        if (ImGui.Selectable("Hide chat##chat_menu_hide"))
            chatHidden = true;

        // While you are not in the Novice Network the entry joins it; once you are, it leaves it (the game's own function for it, as the Leave button of its list does).
        if (IsInNoviceNetwork())
        {
            if (ImGui.Selectable("Leave Novice Network##chat_menu_novice_leave"))
                LeaveNoviceNetwork();
        }
        else if (noviceNetworkCommand.Length > 0 && ImGui.Selectable($"{joinNoviceNetworkText}##chat_menu_novice"))
        {
            Send($"{noviceNetworkCommand} on");
        }

        ImGui.EndPopup();
    }

    // Whether you are in the Novice Network (the game's own data of it).
    private static bool IsInNoviceNetwork()
    {
        try
        {
            var proxy = InfoProxyNoviceNetwork.Instance();
            return proxy != null && proxy->IsInNoviceNetwork;
        }
        catch
        {
            return false;
        }
    }

    private static void LeaveNoviceNetwork()
    {
        try
        {
            InfoProxyNoviceNetwork.Leave();
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "NahjaUI: the Novice Network could not be left.");
        }
    }

    // The text goes to the game as if it had been typed in its own chat box (the game decides what a command or a channel does with it).
    private void Send(string text)
    {
        var clean = new string(text.Where(c => c >= ' ').ToArray()).Trim();
        if (clean.Length == 0)
            return;

        // Phrases chosen from the Tab list go as the game's own Auto-Translate phrases (the others read them in their language).
        var encoded = autoPhrases.Count > 0 ? EncodeAutoTranslate(clean, autoPhrases.ToArray()) : null;
        if (encoded is not null)
        {
            if (encoded.Length > 500)
                return;

            Plugin.Framework.RunOnFrameworkThread(() => SendNow(encoded));
            return;
        }

        if (System.Text.Encoding.UTF8.GetByteCount(clean) > 500)
            return;

        Plugin.Framework.RunOnFrameworkThread(() => SendNow(clean));
    }

    // The text with every chosen phrase («phrase») turned into its Auto-Translate payload. Null when none of them is still in the text.
    private static byte[]? EncodeAutoTranslate(string clean, (string Text, uint Group, uint Key)[] phrases)
    {
        var payloads = new List<Payload>();
        var position = 0;
        foreach (var phrase in phrases)
        {
            var token = "\u00AB" + phrase.Text + "\u00BB";
            var at = clean.IndexOf(token, position, StringComparison.Ordinal);
            if (at < 0)
                continue;

            if (at > position)
                payloads.Add(new TextPayload(clean[position..at]));

            payloads.Add(new AutoTranslatePayload(phrase.Group, phrase.Key));
            position = at + token.Length;
        }

        if (position == 0 && payloads.Count == 0)
            return null;

        if (position < clean.Length)
            payloads.Add(new TextPayload(clean[position..]));

        return new SeString(payloads).Encode();
    }

    private static void SendNow(byte[] encoded)
    {
        try
        {
            var module = UIModule.Instance();
            if (module is null)
                return;

            // The game reads the text up to a closing zero.
            var bytes = new byte[encoded.Length + 1];
            encoded.CopyTo(bytes, 0);

            var message = Utf8String.FromSequence(bytes);
            try
            {
                module->ProcessChatBoxEntry(message);
            }
            finally
            {
                message->Dtor(true);
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "NahjaUI: the chat message could not be sent.");
        }
    }

    private static void SendNow(string text)
    {
        try
        {
            var module = UIModule.Instance();
            if (module is null)
                return;

            var message = Utf8String.FromString(text);
            try
            {
                module->ProcessChatBoxEntry(message);
            }
            finally
            {
                message->Dtor(true);
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "NahjaUI: the chat message could not be sent.");
        }
    }


    // The colours of the channels: the ones of the game's own settings (Character Configuration, Log Window Settings, Colour Settings), by kind of message.
    // Each kind of message has an option of the game's settings with its name; a kind without one (or when the game does not give the colour) uses the text colour of the interface.
    private static readonly (int Kind, string Option)[] ColorOptions =
    {
        (10, "ColorSay"), (11, "ColorShout"), (12, "ColorTell"), (13, "ColorTell"), (14, "ColorParty"), (15, "ColorAlliance"),
        (16, "ColorLS1"), (17, "ColorLS2"), (18, "ColorLS3"), (19, "ColorLS4"), (20, "ColorLS5"), (21, "ColorLS6"), (22, "ColorLS7"), (23, "ColorLS8"),
        (24, "ColorFCompany"), (27, "ColorBeginner"), (28, "ColorEmoteUser"), (29, "ColorEmote"), (30, "ColorYell"), (36, "ColorPvPGroup"),
        (37, "ColorCWLS"), (101, "ColorCWLS2"), (102, "ColorCWLS3"), (103, "ColorCWLS4"), (104, "ColorCWLS5"), (105, "ColorCWLS6"), (106, "ColorCWLS7"), (107, "ColorCWLS8"),
        (41, "ColorAttackSuccess"), (42, "ColorAttackFailure"), (43, "ColorAction"), (44, "ColorItem"), (45, "ColorCureGive"), (46, "ColorBuffGive"), (47, "ColorDebuffGive"),
        (56, "ColorEcho"), (57, "ColorSysMsg"), (58, "ColorSysBattle"), (59, "ColorSysGathering"), (60, "ColorSysErr"), (61, "ColorNpcSay"),
        (64, "ColorGrowup"), (65, "ColorLoot"), (66, "ColorCraft"), (67, "ColorGathering"), (69, "ColorFCAnnounce"), (75, "ColorBeginnerAnnounce"), (77, "ColorPvPGroupAnnounce")
    };

    private readonly Dictionary<int, uint> kindColors = new();
    private long colorsReadAt;

    // Read again from the game's settings every couple of seconds (the user can change them while playing).
    private void RefreshColors()
    {
        var now = Environment.TickCount64;
        if (now - colorsReadAt < 2000)
            return;

        colorsReadAt = now;
        kindColors.Clear();

        foreach (var (kind, option) in ColorOptions)
        {
            try
            {
                // The value is the colour as 0xRRGGBB.
                if (Plugin.GameConfig.UiConfig.TryGet(option, out uint value))
                    kindColors[kind] = 0xFF000000u | ((value & 0xFF) << 16) | (value & 0xFF00) | ((value >> 16) & 0xFF);
            }
            catch
            {
                // A setting that cannot be read leaves that channel with the colour of the interface.
            }
        }
    }

    private uint ColorOf(int kind) => kindColors.TryGetValue(kind, out var color) ? color : ImGui.GetColorU32(ImGuiCol.Text);

    private static string DisplayName(string name) => StreamerMode.ChatEnabled ? StreamerMode.Name(name, true) : name;

    // One message, drawn by the renderer of strings of Dalamud (the one that draws the game's own strings): the icons of the game (jobs, numbers of the party, the world
    // mark), the colours and edges the message sets, the wrapping and the links (hover, underline, click) all come from it. Without colours of its own the text has the
    // colour of the channel.
    private void DrawLine(ChatLine line, bool showTime)
    {
        var data = Build(line, showTime, StreamerMode.ChatEnabled);

        // Time, then the icon of the job (the same plain icon as in the frames: 62000 + job), then the rest of the line on the same row.
        if (line.JobId != 0)
        {
            if (showTime)
            {
                ImGui.PushStyleColor(ImGuiCol.Text, ColorOf(line.Kind));
                ImGui.TextUnformatted($"[{line.Time:HH:mm}] ");
                ImGui.PopStyleColor();
                ImGui.SameLine(0f, 0f);
            }

            var side = ImGui.GetTextLineHeight();
            var min = ImGui.GetCursorScreenPos();
            ImGui.Dummy(new Vector2(side, side));
            var texture = Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(62000u + line.JobId)).GetWrapOrEmpty();
            ImGui.GetWindowDrawList().AddImage(texture.Handle, min, min + new Vector2(side, side), new Vector2(0f, 0f), new Vector2(1f, 1f), 0xFFFFFFFFu);
            ImGui.SameLine(0f, 3f);
        }

        var style = new SeStringDrawParams
        {
            WrapWidth = Math.Max(20f, ImGui.GetContentRegionAvail().X),
            Color = ColorOf(line.Kind),

            // The colours the messages ask for by number (names in an alliance, in PvP...) come in four sets, one per theme of the game's interface. The chat is always dark, so
            // it always takes the set of the dark theme: with a light theme chosen in the game those colours are dark ones, made for a light window, and the names vanish.
            ThemeIndex = 0,

            // Without a window behind it the text has a dark edge, so it can be read over any scene.
            Edge = plugin.Configuration.Chat.Panel == ChatPanel.Transparent,
            EdgeColor = 0xD0000000u,
        };

        var result = ImGuiHelpers.SeStringWrapped(data, style, line.Cache.Id);
        var hovered = result.InteractedPayload;
        if (hovered is ItemPayload itemLink)
            DrawItemTooltip(itemLink);

        if (result.Clicked && hovered is { } payload)
            ClickLink(payload);
        else if (hovered is { } overLink && IsLink(overLink) && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
        {
            // A right click on a link does what the link does (its menu, its map, its page), and not the menu of the chat.
            rightClickedLink = true;
            ClickLink(overLink);
        }
    }

    private bool rightClickedLink;

    // The description of an item (its link under the mouse), from the item sheet of the game: icon, name (with the HQ mark), kind, item level, level to use and the text.
    private void DrawItemTooltip(ItemPayload link)
    {
        try
        {
            if (!Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Item>().TryGetRow(link.ItemId, out var item))
                return;

            var name = item.Name.ExtractText();
            if (link.IsHQ)
                name += " (HQ)";

            var category = item.ItemUICategory.ValueNullable?.Name.ExtractText() ?? string.Empty;
            var description = item.Description.ExtractText();

            ImGui.BeginTooltip();
            ImGui.PushTextWrapPos(ImGui.GetFontSize() * 24f);

            var side = ImGui.GetTextLineHeight() * 2.4f;
            var texture = Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(item.Icon)).GetWrapOrEmpty();
            ImGui.Image(texture.Handle, new Vector2(side, side));
            ImGui.SameLine();
            ImGui.BeginGroup();
            ImGui.TextUnformatted(name);
            if (category.Length > 0)
                ImGui.TextUnformatted(category);
            ImGui.EndGroup();

            if (item.LevelItem.RowId > 0)
                ImGui.TextUnformatted($"Item Level {item.LevelItem.RowId}");
            if (item.LevelEquip > 1)
                ImGui.TextUnformatted($"Required level {item.LevelEquip}");
            if (description.Length > 0)
            {
                ImGui.Separator();
                ImGui.TextUnformatted(description);
            }

            ImGui.PopTextWrapPos();
            ImGui.EndTooltip();
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "NahjaUI: the description of an item could not be drawn.");
        }
    }

    // A box that is being edited keeps its own copy of the text and ignores a change made to the string from outside. To replace what it holds (the history), the box is
    // made a new one (another id) and gets the focus again; the text then starts from the string, with the cursor at the end.
    private int inputGeneration;

    // The Auto-Translate list: the phrases of the game (its Completion table, the groups that are plain phrases), opened with Tab. A group is chosen first;
    // typing in the search box looks in all of them. A phrase goes into the text between « » and is sent as the game's own phrase.
    private readonly record struct AutoEntry(string Text, uint Group, uint Key, string Title);

    private bool autoMenu;
    private bool autoFocusFilter;
    private int autoOpenFrame = -1;
    private bool autoOpenPopup;
    private string autoFilter = string.Empty;
    private int autoGroup = -1;
    private List<AutoEntry>? autoEntries;
    private readonly List<(string Text, uint Group, uint Key)> autoPhrases = new();

    private void OpenAutoMenu()
    {
        autoMenu = true;
        autoOpenPopup = true;
        autoOpenFrame = ImGui.GetFrameCount();
        autoFocusFilter = true;
        autoFilter = string.Empty;
        autoGroup = -1;
        focusInput = false;

        if (autoEntries is not null)
            return;

        autoEntries = new List<AutoEntry>();
        try
        {
            // A group is marked by ONE row with "@" in its lookup column (its text is the name of the group, between brackets): the phrases are the other rows of the same group.
            var sheet = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Completion>();
            var headers = new Dictionary<uint, (uint RowId, string Title)>();
            foreach (var row in sheet)
            {
                var group = Convert.ToUInt32(row.Group);
                if (group == 0 || headers.ContainsKey(group) || row.LookupTable.ExtractText().Trim() != "@")
                    continue;

                var title = row.GroupTitle.ExtractText().Trim();
                if (title.Length == 0)
                    title = row.Text.ExtractText().Trim().Trim('\u3010', '\u3011');

                headers[group] = (row.RowId, title);
            }

            foreach (var row in sheet)
            {
                var group = Convert.ToUInt32(row.Group);
                if (!headers.TryGetValue(group, out var header) || row.RowId == header.RowId)
                    continue;

                var text = row.Text.ExtractText().Trim();
                if (text.Length > 0)
                    autoEntries.Add(new AutoEntry(text, group, row.RowId, header.Title));
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "NahjaUI: the phrases of the game could not be read.");
        }
    }

    private void CloseAutoMenu()
    {
        autoMenu = false;
        focusInput = true;
    }

    private void PickAutoPhrase(AutoEntry entry)
    {
        var token = "\u00AB" + entry.Text + "\u00BB";
        if (System.Text.Encoding.UTF8.GetByteCount(typed + token) <= 500)
        {
            typed += token;
            autoPhrases.Add((entry.Text, entry.Group, entry.Key));
        }

        RestartInput();
        autoMenu = false;
    }

    private void DrawAutoMenu(Vector2 inputMin, Vector2 inputMax)
    {
        if (!autoMenu || autoEntries is null)
            return;

        // The box to write stays drawn and a click on this list does not count as a click away.
        comboOpen = true;

        var scale = ImGuiHelpers.GlobalScale;
        ImGui.SetNextWindowPos(new Vector2(inputMin.X, inputMin.Y - 4f * scale), ImGuiCond.Always, new Vector2(0f, 1f));
        ImGui.SetNextWindowSize(new Vector2(Math.Max(inputMax.X - inputMin.X, 300f * scale), 280f * scale));

        // A popup, like the list of channels (it takes the clicks, and a click outside or Escape closes it).
        if (autoOpenPopup)
        {
            ImGui.OpenPopup("##chat_autotranslate");
            autoOpenPopup = false;
        }

        if (!ImGui.BeginPopup("##chat_autotranslate", ImGuiWindowFlags.NoSavedSettings))
        {
            CloseAutoMenu();
            return;
        }

        if (autoFocusFilter)
        {
            ImGui.SetKeyboardFocusHere();
            autoFocusFilter = false;
        }

        ImGui.SetNextItemWidth(-1f);
        if (ImGui.InputTextWithHint("##at_filter", "Search phrases...", ref autoFilter, 60))
            autoGroup = -1;

        AutoEntry? first = null;
        if (ImGui.BeginChild("##at_list", Vector2.Zero, false))
        {
            var search = autoFilter.Trim();
            if (search.Length == 0 && autoGroup < 0)
            {
                foreach (var group in autoEntries.GroupBy(entry => entry.Group).OrderBy(g => g.Key))
                {
                    var title = group.First().Title;
                    if (ImGui.Selectable($"{(title.Length > 0 ? title : "Group " + group.Key)}##at_group_{group.Key}", false, ImGuiSelectableFlags.DontClosePopups))
                        autoGroup = (int)group.Key;
                }
            }
            else
            {
                if (search.Length == 0 && ImGui.Selectable("< Back##at_back", false, ImGuiSelectableFlags.DontClosePopups))
                    autoGroup = -1;

                var shown = 0;
                foreach (var entry in autoEntries)
                {
                    if (search.Length == 0 ? entry.Group != autoGroup : entry.Text.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0)
                        continue;

                    if (++shown > 60)
                        break;

                    first ??= entry;
                    var label = search.Length == 0 || entry.Title.Length == 0 ? entry.Text : $"{entry.Text}   ({entry.Title})";
                    if (ImGui.Selectable($"{label}##at_{entry.Group}_{entry.Key}"))
                        PickAutoPhrase(entry);
                }
            }

            ImGui.EndChild();
        }

        // Enter takes the first phrase of the list, Escape or a click outside closes it.
        // Not in the frame that opened it: the Tab that opened it is still pressed in that frame.
        var fresh = ImGui.GetFrameCount() == autoOpenFrame;
        if (!fresh && autoMenu && first is { } firstEntry && ImGui.IsKeyPressed(ImGuiKey.Enter, false))
            PickAutoPhrase(firstEntry);
        else if (!fresh && autoMenu && ImGui.IsKeyPressed(ImGuiKey.Escape, false))
            CloseAutoMenu();

        if (!autoMenu)
            ImGui.CloseCurrentPopup();

        ImGui.EndPopup();
    }

    private void RestartInput()
    {
        inputGeneration++;
        focusInput = true;
    }

    // The messages that were sent from our box (the arrow keys bring them back), where the user is in them (-1: not browsing) and what was being written.
    private readonly List<string> sentHistory = new();
    private int historyPosition = -1;
    private string historyDraft = string.Empty;

    // The payloads of a message that are links (what the renderer reports when the mouse is over one).
    private static bool IsLink(Payload payload)
        => payload is PlayerPayload or MapLinkPayload or ItemPayload or QuestPayload or StatusPayload or PartyFinderPayload or DalamudLinkPayload or RawPayload;

    // The links that Dalamud has no payload for come as a raw payload of the game's "link" macro (type 0x27) with a kind (Lumina's link type + 1: achievement 6, how to 7) followed
    // by the number of what is linked.
    private static bool TryRawLinkId(RawPayload raw, byte kind, out uint id)
    {
        id = 0;
        try
        {
            var data = raw.Data;
            if (data.Length < 6 || data[0] != 0x02 || data[1] != 0x27 || data[3] != kind)
                return false;

            uint marker = data[4];
            if (marker < 0xD0)
            {
                id = marker - 1;
                return true;
            }

            marker = (marker + 1) & 0b1111;
            var index = 5;
            var bytes = new byte[4];
            for (var i = 3; i >= 0; i--)
            {
                if ((marker & (1 << i)) == 0)
                    continue;

                if (index >= data.Length)
                    return false;

                bytes[i] = data[index++];
            }

            id = BitConverter.ToUInt32(bytes, 0);
            return true;
        }
        catch
        {
            return false;
        }
    }

    // Runs what a link opens in the game, without letting a failure reach the chat.
    private static void Open(Action action, string what)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, $"NahjaUI: the {what} of a link could not be opened.");
        }
    }

    // The page of the achievement in the game's own window of achievements.
    private static void OpenAchievement(uint id)
    {
        try
        {
            var agent = AgentAchievement.Instance();
            if (agent != null)
                agent->OpenById(id);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "NahjaUI: the achievement of a link could not be opened.");
        }
    }

    // What a click on a link does. A player: the menu of the game for that player when they are near (the one of the party frames), otherwise our menu (Send Tell).
    // A flag: the map of the game, with the flag on it (the function of Dalamud for it).
    private void ClickLink(Payload payload)
    {
        switch (payload)
        {
            case PlayerPayload player:
                var world = player.World.ValueNullable?.Name.ToString() ?? string.Empty;
                if (!OpenGameMenu(player.PlayerName, world))
                {
                    menuPlayer = new PlayerRef(player.PlayerName, world);
                    openPlayerMenu = true;
                }

                break;

            case MapLinkPayload map:
                try
                {
                    Plugin.GameGui.OpenMapWithMapLink(map);
                }
                catch (Exception ex)
                {
                    Plugin.Log.Warning(ex, "NahjaUI: the map of a flag could not be opened.");
                }

                break;

            case RawPayload raw when TryRawLinkId(raw, 0x06, out var achievementId):
                OpenAchievement(achievementId);
                break;

            case RawPayload raw when TryRawLinkId(raw, 0x07, out var howToId):
                Open(() =>
                {
                    var agent = AgentHowTo.Instance();
                    if (agent != null)
                        agent->OpenHowTo(howToId);
                }, "tutorial");
                break;

            case PartyFinderPayload finder when finder.LinkType == PartyFinderPayload.PartyFinderLinkType.PartyFinderNotification:
                // The link to the conditions of a search: the Party Finder itself.
                Open(() =>
                {
                    var agent = AgentLookingForGroup.Instance();
                    if (agent != null)
                        agent->Show();
                }, "Party Finder");
                break;

            case PartyFinderPayload finder:
                // The listing of a party: the game's own function for it (the Party Finder opens on that listing).
                Open(() =>
                {
                    var agent = AgentLookingForGroup.Instance();
                    if (agent != null)
                        agent->OpenListing(finder.ListingId);
                }, "party listing");
                break;

            case QuestPayload quest:
                // The journal of the game on that quest (type 1 is a quest; 2 would be a leve).
                Open(() =>
                {
                    var agent = AgentQuestJournal.Instance();
                    if (agent != null)
                        agent->OpenForQuest(quest.Quest.RowId, 1);
                }, "quest");
                break;
        }
    }

    // The right click menu of the game for a player that is near (in the objects of the game), the same function that the frames of NahjaUI use. False when the player is not
    // there: the game has no function for the menu of a name that it only knows from the chat.
    private static bool OpenGameMenu(string name, string world)
    {
        try
        {
            var agent = AgentHUD.Instance();
            if (agent == null)
                return false;

            foreach (var obj in Plugin.ObjectTable)
            {
                if (obj is not IPlayerCharacter player || player.Name.TextValue != name)
                    continue;

                if (world.Length > 0 && player.HomeWorld.ValueNullable?.Name.ToString() != world)
                    continue;

                agent->OpenContextMenuFromTarget((GameObject*)player.Address);
                return true;
            }

            // A member of your party that is not near (another zone, far away) is not among the objects, but the game's party list knows it: its menu is the one of that list.
            var list = Plugin.GameGui.GetAddonByName("_PartyList");
            if (!list.IsNull)
            {
                var members = agent->PartyMembers;
                var count = Math.Min((int)agent->PartyMemberCount, members.Length);
                for (var i = 0; i < count; i++)
                {
                    if (members[i].Name.ToString() != name)
                        continue;

                    agent->OpenContextMenuFromPartyAddon((int)((AtkUnitBase*)list.Address)->Id, members[i].Index);
                    return true;
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "NahjaUI: the menu of a player could not be opened.");
        }

        return false;
    }

    // A line goes in a tab when one of its rules has the same kind and the entity that does it and the one that receives it are among those the rule accepts.
    private static bool Matches(List<TabRule> rules, ChatLine line)
    {
        foreach (var rule in rules)
        {
            if (rule.Kind == line.Kind && Accepts(rule.Caster, line.Source) && Accepts(rule.Target, line.Target))
                return true;
        }

        return false;
    }

    private static bool Accepts(int mask, int entityKind)
        => mask == AnyEntity || (entityKind is >= 0 and < 31 && (mask & (1 << entityKind)) != 0);

    // Our box takes what the game's box has (a "/" or the first letters) and the game's box is emptied and let go.
    private void TakeOver(AddonChatLog* chat)
    {
        var text = chat->TextInput->AtkComponentInputBase.EvaluatedString.ToString();
        if (text.Length > 0)
        {
            typed = text;
            chat->TextInput->SetText(string.Empty);
        }

        var stage = AtkStage.Instance();
        if (stage != null)
            stage->ClearFocus();

        typing = true;
        focusInput = true;
    }

    /// <summary>Runs every frame from Plugin.Draw.</summary>
    public void Draw()
    {
        gameChatHider.ShowAgain(_ => plugin.Configuration.Chat.Enabled);
        DrawCore(true);
    }

    /// <summary>Runs instead of Draw while the game hides its interface (a retainer, a change of screen, cutscenes): the chat stays while it is in use, that is while the box to
    /// write is open or has the focus, the list of channels is open or the mouse is over the chat. Otherwise it is not drawn.</summary>
    public void DrawWhileHidden()
    {
        gameChatHider.ShowAgain(_ => plugin.Configuration.Chat.Enabled);
        if (!plugin.Configuration.Chat.Enabled)
            return;

        WatchGameInput();

        if (chatHidden)
            return;

        var mouse = ImGui.GetMousePos();
        var overChat = Element.DisplayRect is { } shown && mouse.X >= shown.Pos.X && mouse.Y >= shown.Pos.Y && mouse.X < shown.Pos.X + shown.Size.X && mouse.Y < shown.Pos.Y + shown.Size.Y;
        if (typing || inputActive || comboWasOpen || overChat)
            DrawCore(false);
    }

    private void DrawCore(bool watch)
    {
        var settings = plugin.Configuration.Chat;
        Element.IsHidden = !settings.Enabled;

        if (settings.Enabled && !historyRead && Plugin.ClientState.IsLoggedIn)
            ReadHistory();

        var preview = previewThisFrame || plugin.Layout.UnlockMode;
        previewThisFrame = false;

        if (!settings.Enabled)
            return;

        if (watch)
            WatchGameInput();

        // Hidden from the menu: nothing is drawn until the key to write (Enter) opens the box. From then on the chat is shown again and stays (the menu hides it again).
        if (chatHidden && typing)
            chatHidden = false;

        if (chatHidden && !plugin.Layout.UnlockMode && !preview)
        {
            mouseOverChat = false;
            inputActive = false;
            comboOpen = false;
            comboWasOpen = false;
            return;
        }

        var width = Math.Clamp(settings.WidthPx, 120, 1600);
        var height = Math.Clamp(settings.HeightPx, 60, 1200);
        if (Element.Layout.Width != width)
            Element.Layout.Width = width;
        if (Element.Layout.Height != height)
            Element.Layout.Height = height;

        if (!plugin.Layout.IsShown(Element, preview))
            return;

        var (pos, size) = LayoutManager.GetRect(Element.Layout);
        Element.DisplayRect = (pos, size);

        var mouse = ImGui.GetMousePos();
        mouseOverChat = !plugin.Layout.UnlockMode && mouse.X >= pos.X && mouse.Y >= pos.Y && mouse.X < pos.X + size.X && mouse.Y < pos.Y + size.Y;

        using var theme = new ThemeScope(plugin.Configuration);
        using var font = plugin.Fonts.PushClosest(OverlayFont.NahjaText, settings.TextSize);

        // The tabs and the box to write show up with the mouse over the chat (all its area, also the parts that are not drawn). While one is not shown the window is cut to
        // what is shown, so only the lines take room; the lines stay where they were.
        UpdateReveal(pos, size, mouse, settings);
        var topCut = tabsShown ? 0f : TabsReserve();
        var bottomCut = inputShown ? 0f : ImGui.GetFrameHeightWithSpacing() + 2f;
        pos = new Vector2(pos.X, pos.Y + topCut);
        size = new Vector2(size.X, Math.Max(30f, size.Y - topCut - bottomCut));

        // The menu of the game (right click on a name, a link...) is a window of the game, and the chat is drawn over the game's windows. While a menu is over the chat, the chat
        // is drawn in pieces, once for each part of it that the menu does not cover (as the frames do), and does not take the mouse: the menu is seen and used over it.
        var cutRegions = plugin.Layout.UnlockMode ? null : plugin.GameCover.AreaWithoutMenus(pos, pos + size);

        // The unlock mode of the layout moves the element; the window only follows it.
        ImGui.SetNextWindowPos(pos);
        ImGui.SetNextWindowSize(size);

        var flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoSavedSettings
            | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoCollapse;

        // In unlock mode the window lets the mouse through, so the box of the layout (the one that moves it) can be picked.
        if (plugin.Layout.UnlockMode)
            flags |= ImGuiWindowFlags.NoInputs;

        // Cut by a menu: the background is painted by hand in the pieces, and nothing takes the mouse.
        if (cutRegions is not null)
            flags |= ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoBackground;

        // One flat colour, the background of the interface: no borders and no lighter boxes inside (the lines and the box to write on have the same one).
        var background = GlobalColors.Current.Background;
        if (settings.Panel == ChatPanel.Transparent)
            background = new Vector4(background.X, background.Y, background.Z, Math.Clamp(settings.BackgroundOpacity, 0, 100) / 100f);

        ImGui.PushStyleColor(ImGuiCol.WindowBg, background);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.FrameBg, background);
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, background);
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, background);
        ImGui.PushStyleColor(ImGuiCol.Border, Vector4.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 0f);

        RefreshColors();

        if (ImGui.Begin("##nahjaui_chat", flags))
        {
            if (cutRegions is not null)
            {
                DrawCut(cutRegions, pos, size, background, settings);
            }
            else
            {
                var tabsTop = ImGui.GetCursorPosY();

                // The tabs (and the line under them) fade in with the mouse over the chat; while they are not shown they are not drawn and the window starts at the lines.
                ImGui.PushStyleVar(ImGuiStyleVar.Alpha, tabsAlpha);
                if (tabsShown && ImGui.BeginTabBar("##nahjaui_chat_tabs"))
                {
                    for (var i = 0; i < tabNames.Length; i++)
                    {
                        if (ImGui.BeginTabItem($"{tabNames[i]}##chat_tab_{i}"))
                        {
                            selectedTab = i;
                            ImGui.EndTabItem();
                        }
                    }

                    ImGui.EndTabBar();
                }

                ImGui.PopStyleVar();
                if (tabsShown)
                    tabBarHeight = ImGui.GetCursorPosY() - tabsTop;

                // A child window does not take the "no inputs" of its parent: in unlock mode it gets it too, or it would catch the mouse over the boxes of the layout.
                var linesFlags = plugin.Layout.UnlockMode ? ImGuiWindowFlags.NoInputs : ImGuiWindowFlags.None;
                ImGui.BeginChild("##nahjaui_chat_lines", new Vector2(0f, inputShown ? -(ImGui.GetFrameHeightWithSpacing() + 2f) : 0f), false, linesFlags);

                // Whether the user was at the end of the messages before this frame is read now, from the scroll of the last frame, and with a margin: the highlight of a link
                // makes the line a few pixels taller, and that must not count as "the user went up".
                var wasAtBottom = ImGui.GetScrollY() >= ImGui.GetScrollMaxY() - 24f;

                ChatLine[] copy;
                lock (gate)
                    copy = tabLines[Math.Clamp(selectedTab, 0, tabLines.Length - 1)].ToArray();

                // The lines sit close together, like the chat of the game: the gap between two lines is the one of the theme (made for menus), so it is narrowed here.
                ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(ImGui.GetStyle().ItemSpacing.X, MathF.Round(1f * ImGuiHelpers.GlobalScale)));
                rightClickedLink = false;
                ImGui.PushTextWrapPos(0f);
                foreach (var line in copy)
                {
                    DrawLine(line, settings.ShowTime);
                }

                ImGui.PopTextWrapPos();
                ImGui.PopStyleVar();

                // It goes to the last message only when something changed (another tab, a new message, another size of the window) and the user was at the end. Doing it on
                // every frame made the text move up when a name was highlighted, the highlight went away, the text went down, and so on without end.
                var key = (selectedTab, copy.Length, copy.Length > 0 ? copy[^1].Cache.Id : 0, ImGui.GetWindowHeight());
                if (key != lastScrollKey)
                {
                    if (wasAtBottom || key.selectedTab != lastScrollKey.selectedTab)
                        ImGui.SetScrollHereY(1f);

                    lastScrollKey = key;
                }

                ImGui.EndChild();

                // The box to write and the channel list are seen while the mouse is over them or the box is in use.
                if (inputShown)
                {
                    ImGui.PushStyleVar(ImGuiStyleVar.Alpha, inputAlpha);
                    DrawInput(settings);
                    ImGui.PopStyleVar();
                }
                else
                {
                    inputActive = false;
                    comboOpen = false;
                    comboWasOpen = false;
                    ReadButtons();
                }

                DrawMenu();
            }
        }

        ImGui.End();
        ImGui.PopStyleVar(2);
        ImGui.PopStyleColor(6);
    }

    private float tabBarHeight;
    private bool comboOpen;
    private bool comboWasOpen;

    // How visible the tabs and the box to write are (0 to 1). They fade in when the mouse goes to the top or the bottom strip of the chat, and out when it leaves.
    private float tabsAlpha;
    private float inputAlpha;

    private bool tabsShown = true;
    private bool inputShown = true;

    private float TabsReserve() => tabBarHeight > 0f ? tabBarHeight : ImGui.GetFrameHeightWithSpacing();

    private void UpdateReveal(Vector2 pos, Vector2 size, Vector2 mouse, ChatSettings settings)
    {
        var inChat = mouse.X >= pos.X && mouse.X < pos.X + size.X && mouse.Y >= pos.Y && mouse.Y < pos.Y + size.Y;
        var unlock = plugin.Layout.UnlockMode;

        var tabsTarget = unlock || !settings.TabsOnMouseOver || inChat ? 1f : 0f;
        var inputTarget = unlock || !settings.InputOnMouseOver || typing || inputActive || comboWasOpen || inChat ? 1f : 0f;

        var step = Math.Min(0.1f, ImGui.GetIO().DeltaTime) * 10f;
        tabsAlpha = tabsTarget > tabsAlpha ? Math.Min(tabsTarget, tabsAlpha + step) : Math.Max(tabsTarget, tabsAlpha - step);
        inputAlpha = inputTarget > inputAlpha ? Math.Min(inputTarget, inputAlpha + step) : Math.Max(inputTarget, inputAlpha - step);

        tabsShown = tabsAlpha > 0f;
        inputShown = inputAlpha > 0f || typing;
    }

    // The chat while a menu of the game is over it: the background and the lines are drawn once for each part that the menu leaves free (the lines are the same each time, only the
    // clip changes), and the tabs and the box to write are left out. Nothing here takes the mouse.
    private void DrawCut(List<(Vector2 Min, Vector2 Max)> regions, Vector2 pos, Vector2 size, Vector4 background, ChatSettings settings)
    {
        var windowList = ImGui.GetWindowDrawList();
        var fill = ImGui.GetColorU32(background);
        foreach (var (min, max) in regions)
        {
            windowList.PushClipRect(min, max, true);
            windowList.AddRectFilled(pos, pos + size, fill, ImGui.GetStyle().WindowRounding);
            windowList.PopClipRect();
        }

        if (tabsShown)
            ImGui.Dummy(new Vector2(1f, tabBarHeight));

        ImGui.BeginChild("##nahjaui_chat_lines", new Vector2(0f, inputShown ? -(ImGui.GetFrameHeightWithSpacing() + 2f) : 0f), false, ImGuiWindowFlags.NoInputs);

        ChatLine[] copy;
        lock (gate)
            copy = tabLines[Math.Clamp(selectedTab, 0, tabLines.Length - 1)].ToArray();

        var linesList = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorPos();
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(ImGui.GetStyle().ItemSpacing.X, MathF.Round(1f * ImGuiHelpers.GlobalScale)));
        ImGui.PushTextWrapPos(0f);
        foreach (var (min, max) in regions)
        {
            linesList.PushClipRect(min, max, true);
            ImGui.SetCursorPos(start);
            foreach (var line in copy)
                DrawLine(line, settings.ShowTime);

            linesList.PopClipRect();
        }

        ImGui.PopTextWrapPos();
        ImGui.PopStyleVar();
        ImGui.EndChild();
    }

    // ---------------------------------------------------------------- settings page

    public void DrawSettings()
    {
        var settings = plugin.Configuration.Chat;
        previewThisFrame = true;

        Widgets.Card("##card_chat", 12, () =>
        {
            Widgets.SectionLabel("Chat");

            var enabled = settings.Enabled;
            if (ImGui.Checkbox("Enabled (experimental)##chat", ref enabled))
            {
                settings.Enabled = enabled;
                plugin.RequestSave();
            }

            var width = settings.WidthPx;
            if (ImGui.SliderInt("Width (px)##chat_width", ref width, 120, 1200))
            {
                settings.WidthPx = width;
                plugin.RequestSave();
            }

            var height = settings.HeightPx;
            if (ImGui.SliderInt("Height (px)##chat_height", ref height, 60, 800))
            {
                settings.HeightPx = height;
                plugin.RequestSave();
            }

            var size = settings.TextSize;
            if (ImGui.SliderInt("Text size (px)##chat_text", ref size, 8, 24))
            {
                settings.TextSize = size;
                plugin.RequestSave();
            }

            var panel = settings.Panel;
            if (ImGui.BeginCombo("Panel##chat_panel", panel == ChatPanel.Window ? "Window" : "Transparent"))
            {
                if (ImGui.Selectable("Window##chat_panel_window", panel == ChatPanel.Window))
                {
                    settings.Panel = ChatPanel.Window;
                    plugin.RequestSave();
                }

                if (ImGui.Selectable("Transparent##chat_panel_transparent", panel == ChatPanel.Transparent))
                {
                    settings.Panel = ChatPanel.Transparent;
                    plugin.RequestSave();
                }

                ImGui.EndCombo();
            }

            if (settings.Panel == ChatPanel.Transparent)
            {
                var opacity = settings.BackgroundOpacity;
                if (ImGui.SliderInt("Background opacity (%)##chat_opacity", ref opacity, 0, 100))
                {
                    settings.BackgroundOpacity = opacity;
                    plugin.RequestSave();
                }
            }

            var tabsHover = settings.TabsOnMouseOver;
            if (ImGui.Checkbox("Tabs only on mouse over##chat_tabs_hover", ref tabsHover))
            {
                settings.TabsOnMouseOver = tabsHover;
                plugin.RequestSave();
            }

            var inputHover = settings.InputOnMouseOver;
            if (ImGui.Checkbox("Box to write only on mouse over##chat_input_hover", ref inputHover))
            {
                settings.InputOnMouseOver = inputHover;
                plugin.RequestSave();
            }

            var showTime = settings.ShowTime;
            if (ImGui.Checkbox("Show the time##chat_time", ref showTime))
            {
                settings.ShowTime = showTime;
                plugin.RequestSave();
            }
        });
    }
}
