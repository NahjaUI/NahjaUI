using System;
using System.Collections.Generic;
using System.IO;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game.Fate;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace NahjaUI.Game;

/// <summary>
/// A tool for the author (the "Debug" page): while it records, it writes down what the game does when the user clicks in one of its windows, to learn what the game
/// calls (for example when an objective of the Duty List is clicked). It records (1) the events that the chosen window receives (the mouse moving over it is left out),
/// (2) the opening and closing of the map and the Journal, with the values they were opened with, and (3) the calls of the game to the functions of the map and of the Journal
/// (which quest, which map...). It only watches: every call goes on to the game unchanged. The hooks exist only while it records.
/// </summary>
internal static unsafe class ClickRecorder
{
    private const int MaxLines = 4000;

    private static readonly List<string> Lines = new();
    private static long startedAt;
    private static string watched = string.Empty;
    private static bool recording;

    private static Hook<AgentQuestJournal.Delegates.OpenForQuest>? openForQuest;
    private static Hook<AgentQuestJournal.Delegates.ShowOnMap>? showOnMap;
    private static Hook<AgentMap.Delegates.OpenMap>? openMap;
    private static Hook<AgentMap.Delegates.OpenMapByMapId>? openMapByMapId;
    private static Hook<AgentMap.Delegates.ShowMap>? showMap;
    private static Hook<AgentMap.Delegates.SetFlagMapMarker>? setFlag;
    private static Hook<FateManager.Delegates.LevelSync>? levelSync;

    public static bool Recording => recording;

    public static int LineCount => Lines.Count;

    public static void Start(string addonName)
    {
        Stop(false);
        Lines.Clear();
        watched = addonName;
        startedAt = Environment.TickCount64;
        recording = true;

        Add($"Recording the window \"{watched}\". Click in the game as usual, then press Stop and save.");

        try
        {
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreReceiveEvent, watched, OnEvent);
        }
        catch (Exception exception)
        {
            Add($"(Could not watch the events of the window: {exception.Message})");
        }

        // Every window of the game that is created, shown, hidden or closed while it records (a click can open any of them).
        try
        {
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostSetup, OnSetup);
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, OnFinalize);
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostShow, OnShown);
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostHide, OnHidden);
        }
        catch (Exception exception)
        {
            Add($"(Could not watch the windows of the game: {exception.Message})");
        }

        openForQuest = Make<AgentQuestJournal.Delegates.OpenForQuest>("AgentQuestJournal.OpenForQuest", AgentQuestJournal.Addresses.OpenForQuest.Value, OpenForQuestDetour);
        showOnMap = Make<AgentQuestJournal.Delegates.ShowOnMap>("AgentQuestJournal.ShowOnMap", AgentQuestJournal.Addresses.ShowOnMap.Value, ShowOnMapDetour);
        openMap = Make<AgentMap.Delegates.OpenMap>("AgentMap.OpenMap", AgentMap.Addresses.OpenMap.Value, OpenMapDetour);
        openMapByMapId = Make<AgentMap.Delegates.OpenMapByMapId>("AgentMap.OpenMapByMapId", AgentMap.Addresses.OpenMapByMapId.Value, OpenMapByMapIdDetour);
        showMap = Make<AgentMap.Delegates.ShowMap>("AgentMap.ShowMap", AgentMap.Addresses.ShowMap.Value, ShowMapDetour);
        setFlag = Make<AgentMap.Delegates.SetFlagMapMarker>("AgentMap.SetFlagMapMarker", AgentMap.Addresses.SetFlagMapMarker.Value, SetFlagDetour);
        levelSync = Make<FateManager.Delegates.LevelSync>("FateManager.LevelSync", FateManager.Addresses.LevelSync.Value, LevelSyncDetour);
    }

    private static Hook<T>? Make<T>(string name, nint address, T detour) where T : Delegate
    {
        try
        {
            var hook = Plugin.GameInteropProvider.HookFromAddress(address, detour);
            hook.Enable();
            return hook;
        }
        catch (Exception exception)
        {
            Add($"(Could not watch the function {name}: {exception.Message})");
            return null;
        }
    }

    /// <summary>Stops recording and, when asked, writes the file. Returns its path (or a message).</summary>
    public static string Stop(bool save)
    {
        var wasRecording = recording;
        recording = false;

        try { Plugin.AddonLifecycle.UnregisterListener(OnEvent); } catch { }
        try { Plugin.AddonLifecycle.UnregisterListener(OnSetup); } catch { }
        try { Plugin.AddonLifecycle.UnregisterListener(OnFinalize); } catch { }
        try { Plugin.AddonLifecycle.UnregisterListener(OnShown); } catch { }
        try { Plugin.AddonLifecycle.UnregisterListener(OnHidden); } catch { }

        openForQuest?.Dispose();
        showOnMap?.Dispose();
        openMap?.Dispose();
        openMapByMapId?.Dispose();
        showMap?.Dispose();
        setFlag?.Dispose();
        levelSync?.Dispose();
        openForQuest = null;
        showOnMap = null;
        openMap = null;
        openMapByMapId = null;
        showMap = null;
        setFlag = null;

        if (!save || !wasRecording)
            return string.Empty;

        try
        {
            var folder = Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "debug-icons");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, $"click-record_{DateTime.Now:HHmmss}.txt");
            File.WriteAllLines(path, Lines);
            return $"Saved: {path}";
        }
        catch (Exception exception)
        {
            return $"Could not save: {exception.Message}";
        }
    }

    private static void Add(string text)
    {
        lock (Lines)
        {
            if (Lines.Count < MaxLines)
                Lines.Add($"{Environment.TickCount64 - startedAt,7} ms  {text}");
        }
    }

    // The events of the watched window. The mouse moving over it (5, 6, 7) is left out: it would bury the rest.
    private static void OnEvent(AddonEvent type, AddonArgs args)
    {
        try
        {
            if (args is not AddonReceiveEventArgs receive)
                return;

            var kind = Convert.ToInt32(receive.AtkEventType);
            if (kind is 5 or 6 or 7)
                return;

            var text = $"EVENT {receive.AddonName}: type {kind}, param {receive.EventParam}";
            var manager = FateManager.Instance();
            if (manager != null)
                text += $"  [fate synced to: {manager->SyncedFateId}]";

            var atkEvent = (AtkEvent*)receive.AtkEvent;
            if (atkEvent != null)
            {
                // The bytes of the event as the game made them, to be able to make an identical one.
                text += $"\n            AtkEvent at {(nint)atkEvent:X}: {Bytes((byte*)atkEvent, 0x40)}";
                text += $"\n            event.param {atkEvent->Param}";
                var node = atkEvent->Node;
                if (node == null)
                    text += ", node: none";

                if (node != null)
                {
                    text += $", node id {node->NodeId} (type {(int)node->Type})";
                    if (node->Type == NodeType.Text)
                        text += $", text \"{((AtkTextNode*)node)->NodeText}\"";
                }
            }

            if (receive.AtkEventData != 0)
                text += $"\n            AtkEventData at {receive.AtkEventData:X}: {Bytes((byte*)receive.AtkEventData, 0x20)}";

            Add(text);
        }
        catch (Exception exception)
        {
            Add($"(An event could not be read: {exception.Message})");
        }
    }

    private static string Bytes(byte* start, int count)
    {
        var text = new System.Text.StringBuilder();
        for (var i = 0; i < count; i++)
            text.Append(start[i].ToString("X2")).Append(i % 8 == 7 ? "  " : " ");

        return text.ToString().TrimEnd();
    }

    // A window of the map or the Journal comes up: the values it was opened with say which quest or map it is for.
    private static void OnSetup(AddonEvent type, AddonArgs args)
    {
        try
        {
            var text = $"OPENED {args.AddonName}";
            if (args is AddonSetupArgs setup)
            {
                var count = setup.AtkValueCount;
                text += $" with {count} value(s):";
                var values = (AtkValue*)setup.AtkValues;
                for (var i = 0; values != null && i < Math.Min(count, 12u); i++)
                    text += $" [{i}] {values[i].Type} {Describe(&values[i])};";
            }

            Add(text);
        }
        catch (Exception exception)
        {
            Add($"OPENED {args.AddonName} (the values could not be read: {exception.Message})");
        }
    }

    private static void OnFinalize(AddonEvent type, AddonArgs args) => Add($"CLOSED {args.AddonName}");

    private static void OnShown(AddonEvent type, AddonArgs args) => Add($"SHOWN {args.AddonName}");

    private static void OnHidden(AddonEvent type, AddonArgs args) => Add($"HIDDEN {args.AddonName}");

    private static string Describe(AtkValue* value)
    {
        switch (value->Type)
        {
            case AtkValueType.Int:
                return value->Int.ToString();
            case AtkValueType.UInt:
                return value->UInt.ToString();
            case AtkValueType.Bool:
                return value->Byte != 0 ? "true" : "false";
            default:
                return string.Empty;
        }
    }

    private static void OpenForQuestDetour(AgentQuestJournal* agent, uint questId, uint type, ushort a4, bool keepOpen)
    {
        Add($"CALL AgentQuestJournal.OpenForQuest(questId {questId}, type {type}, a4 {a4}, keepOpen {keepOpen})");
        openForQuest!.Original(agent, questId, type, a4, keepOpen);
    }

    private static void ShowOnMapDetour(AgentQuestJournal* agent, int a2)
    {
        Add($"CALL AgentQuestJournal.ShowOnMap(a2 {a2})  [selected quest {agent->SelectedQuestId}, type {agent->SelectedQuestType}]");
        showOnMap!.Original(agent, a2);
    }

    private static void OpenMapDetour(AgentMap* agent, OpenMapInfo* info)
    {
        try
        {
            Add($"CALL AgentMap.OpenMap(type {info->Type}, addon {info->AddonId}, territory {info->TerritoryId}, map {info->MapId}, place name {info->PlaceNameId}, aetheryte {info->AetheryteId}, fate {info->FateId}, quest {info->QuestId}, title \"{info->TitleString}\")  [quest markers in the map: {agent->MapQuestLinkContainer.MarkerCount}]  [flags 0x88-0xA0: {Bytes((byte*)info + 0x88, 0x18)}]");
        }
        catch (Exception exception)
        {
            Add($"CALL AgentMap.OpenMap (could not be read: {exception.Message})");
        }

        openMap!.Original(agent, info);

        try
        {
            Add($"      after OpenMap: quest markers in the map {agent->MapQuestLinkContainer.MarkerCount}");
        }
        catch
        {
            // Only a note for the recording.
        }
    }

    private static void OpenMapByMapIdDetour(AgentMap* agent, uint mapId, uint territoryId, bool a4)
    {
        Add($"CALL AgentMap.OpenMapByMapId(map {mapId}, territory {territoryId}, a4 {a4})");
        openMapByMapId!.Original(agent, mapId, territoryId, a4);
    }

    private static void ShowMapDetour(AgentMap* agent, bool a1, bool a2)
    {
        Add($"CALL AgentMap.ShowMap({a1}, {a2})");
        showMap!.Original(agent, a1, a2);
    }

    private static FateContext* LevelSyncDetour(FateManager* manager)
    {
        Add($"CALL FateManager.LevelSync()  [synced fate id before: {manager->SyncedFateId}]");
        var result = levelSync!.Original(manager);
        Add($"    returned {(nint)result:X}  [synced fate id after: {manager->SyncedFateId}]");
        return result;
    }

    private static void SetFlagDetour(AgentMap* agent, uint territoryId, uint mapId, float x, float y, uint iconId)
    {
        Add($"CALL AgentMap.SetFlagMapMarker(territory {territoryId}, map {mapId}, x {x:F1}, y {y:F1}, icon {iconId})");
        setFlag!.Original(agent, territoryId, mapId, x, y, iconId);
    }
}
