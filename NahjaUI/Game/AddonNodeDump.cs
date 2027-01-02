using System;
using System.Collections.Generic;
using System.IO;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace NahjaUI.Game;

/// <summary>
/// Writes the tree of nodes of one of the game's windows (by its internal name, for example "_ToDoList") to a text file: type, id, position, size, visibility
/// and, for text nodes, the text and the font. Only a tool for the author (the "Debug" page): it is how the shape of a window is learned before a module
/// replaces it. Reads only; nothing in the game changes.
/// </summary>
internal static class AddonNodeDump
{
    private const int MaxDepth = 8;
    private const int MaxNodes = 900;

    /// <summary>Returns the path of the file written, or a message that starts with "Could not" / "The window".</summary>
    public static unsafe string Save(string addonName)
    {
        try
        {
            var pointer = Plugin.GameGui.GetAddonByName(addonName);
            if (pointer.IsNull)
                return $"The window \"{addonName}\" is not open right now (open it in the game first, then press the button).";

            var addon = (AtkUnitBase*)pointer.Address;
            var lines = new List<string>
            {
                $"Window: {addonName}",
                $"Taken: {DateTime.Now:yyyy-MM-dd HH:mm:ss}",
                $"Visible: {addon->IsVisible}",
                $"Position: {addon->X}, {addon->Y}",
                $"Scale: {addon->Scale}",
                $"Nodes at its top level: {addon->UldManager.NodeListCount}"
            };

            if (addon->RootNode != null)
                lines.Add($"Root node: {addon->RootNode->Width} x {addon->RootNode->Height}");

            lines.Add(string.Empty);
            lines.Add("Format: [depth] type  id  visible  screen X,Y  size W x H  scale  (text: \"...\"  font type / size)");
            lines.Add(string.Empty);

            var count = 0;
            Walk(&addon->UldManager, 0, lines, ref count);
            if (count >= MaxNodes)
                lines.Add($"(stopped at {MaxNodes} nodes)");

            // The minimap's view cone is not in the list of nodes of the window: it is reached by a pointer of the window.
            if (addonName == "_NaviMap")
            {
                var navi = (FFXIVClientStructs.FFXIV.Client.UI.AddonNaviMap*)addon;
                lines.Add(string.Empty);
                lines.Add("Node reached by the pointer PlayerCone of the window (and what hangs from it):");
                if (navi->PlayerCone != null)
                    WalkChildren((AtkResNode*)navi->PlayerCone, 0, lines);
                else
                    lines.Add("  null");

                lines.Add("Node reached by the pointer NaviMap.PlayerCone (and what hangs from it):");
                if (navi->NaviMap.PlayerCone != null)
                    WalkChildren((AtkResNode*)navi->NaviMap.PlayerCone, 0, lines);
                else
                    lines.Add("  null");

                MarkerDump(addon, lines);
                NaviMapListDump(navi, lines);
            }

            // What the game passes to any window (AtkUnitBase.AtkValuesSpan): the values a window is filled from (for a window with no structure of its own, like the ContentGauge).
            ValuesDump(addon, lines);

            if (addonName == "_ToDoList")
                TodoDump(lines);

            var folder = Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "debug-icons");
            Directory.CreateDirectory(folder);
            var clean = addonName.Replace("_", string.Empty);
            var path = Path.Combine(folder, $"window_{clean}_{DateTime.Now:HHmmss}.txt");
            File.WriteAllLines(path, lines);
            return $"Saved: {path}";
        }
        catch (Exception exception)
        {
            return $"Could not save: {exception.Message}";
        }
    }

    // The list of markers that the minimap window keeps (FFXIVClientStructs: Atk2DNaviMap.NaviMapMarkers) and the values of its Atk2DMap, to compare them with the nodes above.
    private static unsafe void NaviMapListDump(FFXIVClientStructs.FFXIV.Client.UI.AddonNaviMap* navi, List<string> lines)
    {
        lines.Add(string.Empty);
        lines.Add("=== Typed list of the minimap (Atk2DNaviMap.NaviMapMarkers) ===");
        try
        {
            lines.Add($"  Atk2DMap: player {navi->NaviMap.PlayerPositionX},{navi->NaviMap.PlayerPositionY}  X,Y {navi->NaviMap.X},{navi->NaviMap.Y}  size {navi->NaviMap.Width} x {navi->NaviMap.Height}  " +
                      $"MarkerRadiusScale {navi->NaviMap.MarkerRadiusScale}  MarkerPositionScaling {navi->NaviMap.MarkerPositionScaling}  pin rotation {navi->NaviMap.PlayerPinRotation}  cone rotation {navi->NaviMap.PlayerConeRotation}  crosshair {navi->NaviMap.CrosshairOriginX},{navi->NaviMap.CrosshairOriginY}");
            lines.Add($"  AddonNaviMap: MarkerPositionScaling {navi->MarkerPositionScaling}  texture {navi->MapTextureWidth} x {navi->MapTextureHeight}");

            var shown = 0;
            for (var i = 0; i < 101; i++)
            {
                var marker = navi->NaviMap.NaviMapMarkers[i];
                if (marker.IconId == 0 && marker.SecondaryIconId == 0 && marker.ComponentNode == null)
                    continue;

                shown++;
                var nodeId = marker.ComponentNode != null ? marker.ComponentNode->NodeId.ToString() : "-";
                lines.Add($"  [{i}] icon {marker.IconId}  second {marker.SecondaryIconId}  scale {marker.Scale}  X,Y {marker.X},{marker.Y}  subtext {marker.SubtextOrientation}  node id {nodeId}  18h {marker.Unknown18}  1Ch {marker.Unknown1C}  28h {marker.Unknown28}  2Ch {marker.Unknown2C}");
            }

            lines.Add($"  {shown} markers with an icon or a node");
        }
        catch (Exception exception)
        {
            lines.Add($"  could not read: {exception.Message}");
        }
    }

    // The values the game gave a window (AtkUnitBase.AtkValues), one line each.
    private static unsafe void ValuesDump(AtkUnitBase* addon, List<string> lines)
    {
        lines.Add(string.Empty);
        lines.Add("=== Values of the window (AtkValues) ===");
        try
        {
            var count = Math.Min((int)addon->AtkValuesCount, 300);
            lines.Add($"  {addon->AtkValuesCount} values");
            if (addon->AtkValues == null)
                return;

            for (var i = 0; i < count; i++)
            {
                try
                {
                    var value = addon->AtkValues[i];
                    lines.Add($"  [{i}] {value.Type}  {value.GetValueAsString()}  (int {value.Int}  float {value.Float})");
                }
                catch (Exception exception)
                {
                    lines.Add($"  [{i}] could not read: {exception.Message}");
                }
            }
        }
        catch (Exception exception)
        {
            lines.Add($"  could not read: {exception.Message}");
        }
    }

    // The text of a string of the game, only when its pointer and its length are sane (an empty pointer with a length made a read throw once).
    private static unsafe string GameText(FFXIVClientStructs.FFXIV.Client.System.String.Utf8String* text)
    {
        if (text == null)
            return "(null)";

        if (text->StringLength == 0 || text->StringLength > 1024 || (byte*)text->StringPtr == null)
            return string.Empty;

        return text->ToString().Replace("\n", " | ");
    }

    // The data the game keeps for the Duty List (the quests it tracks, the objective of the duty, the FATE), next to the nodes of the window: to learn what each text of the window
    // comes from before drawing the list from the data.
    private static unsafe void TodoDump(List<string> lines)
    {
        lines.Add(string.Empty);
        lines.Add("=== Duty List: data of the game ===");
        try
        {
            var ui = FFXIVClientStructs.FFXIV.Client.Game.UI.UIState.Instance();
            if (ui == null)
            {
                lines.Add("  no UIState");
                return;
            }

            var quests = ui->QuestTodoList.Todo.TrackedQuests;
            var count = (int)Math.Min((long)quests.Count, 30L);
            lines.Add($"-- Tracked quests (count {quests.Count}): index  quest id  icon  sequence  current objective  objectives  leve data id/assignment type  name");
            for (var i = 0; i < count; i++)
            {
                var q = quests.First + i;
                lines.Add($"  {i,2}  quest {q->QuestId}  icon {q->IconId}  seq {q->Sequence}  current {q->CurrentObjective}  objectives {q->ObjectivesCount}  leve {q->LeveDataId}/{q->LeveAssignmentType}  class job level {q->ClassJobLevel}  \"{GameText(&q->Name)}\"  id-text \"{GameText(&q->Id)}\"");
                var objectives = q->Objectives;
                for (var j = 0; j < Math.Min(q->ObjectivesCount, objectives.Length); j++)
                {
                    fixed (FFXIVClientStructs.FFXIV.Client.Game.UI.QuestTodoList.TrackedQuest.QuestObjective* o = &objectives[j])
                    {
                        lines.Add($"      objective {j}  checked {o->IsTodoChecked}  seq {o->Sequence}  args {o->TodoArg0},{o->TodoArg1},{o->TodoArg2}  countable {o->ToDoParamCountableNum}  territory {o->TerritoryTypeId}  map {o->MapId}  place {o->PlaceNameZoneId}  \"{GameText(&o->Objective)}\"  progress \"{GameText(&o->ProgressText)}\"");
                        var levels = o->LevelEntries;
                        for (var k = 0; k < levels.Length; k++)
                        {
                            if (levels[k].LevelId == 0 && levels[k].PlaceNameId == 0)
                                continue;

                            lines.Add($"          level entry {k}  place {levels[k].PlaceNameId}  level {levels[k].LevelId}  at {levels[k].X:0.0},{levels[k].Y:0.0},{levels[k].Z:0.0}  radius {levels[k].Radius:0.0}  icon {levels[k].Icon}");
                        }
                    }
                }
            }

            lines.Add($"-- DirectorTodo (duty): shown {ui->DirectorTodo.IsShown}  title \"{GameText(&ui->DirectorTodo.Title)}\"  objective \"{GameText(&ui->DirectorTodo.Objective)}\"  relief \"{GameText(&ui->DirectorTodo.ReliefText)}\"");
            lines.Add($"-- FateDirectorTodo: shown {ui->FateDirectorTodo.IsShown}  title \"{GameText(&ui->FateDirectorTodo.Title)}\"  objective \"{GameText(&ui->FateDirectorTodo.Objective)}\"  relief \"{GameText(&ui->FateDirectorTodo.ReliefText)}\"");
            lines.Add($"-- MassivePcContentTodo: shown {ui->MassivePcContentTodo.Shown}  title \"{GameText(&ui->MassivePcContentTodo.Title)}\"  objective \"{GameText(&ui->MassivePcContentTodo.Objective)}\"  relief \"{GameText(&ui->MassivePcContentTodo.ReliefText)}\"");
        }
        catch (Exception exception)
        {
            lines.Add($"  could not read the data: {exception.Message}");
        }

        ArrayDump(lines);
    }

    // The two tables of the game that the window itself is drawn from (its strings and its numbers): the quest titles and objectives, the title and the clock of the duty,
    // its objectives with their type and value, the FATE... Every index is written so that each one can be matched with what the window shows.
    private static unsafe void ArrayDump(List<string> lines)
    {
        lines.Add(string.Empty);
        lines.Add("=== Duty List: the tables the window is drawn from ===");
        try
        {
            var stage = AtkStage.Instance();
            if (stage == null)
            {
                lines.Add("  no stage");
                return;
            }

            var strings = stage->GetStringArrayData(StringArrayType.ToDoList);
            if (strings == null)
            {
                lines.Add("  no string table");
            }
            else
            {
                lines.Add($"-- Strings (index  text), {strings->Size} entries. Known groups: 0-4 queued duties, 5-8 queue messages, 9-68 quest titles and then details, 119-158 quest status, 159 duty title, 160 leve, 161 left of timer, 162 duty timer, 163-164 duty item, 165-174 duty objectives, 175-184 duty timers, 185 FATE title, 186 FATE detail, 187 FATE level, 188 FATE timer, 189 level sync button, 190-199 FATE objectives, 200-209 FATE timers, 210 duty title text, 211 readying text");
                for (var i = 0; i < strings->Size && i < 300; i++)
                {
                    var text = strings->StringArray[i].ToString();
                    if (text.Length == 0)
                        continue;

                    lines.Add($"  S{i,3}  \"{Printable(text)}\"");
                }
            }

            var numbers = stage->GetNumberArrayData(NumberArrayType.ToDoList);
            if (numbers == null)
            {
                lines.Add("  no number table");
            }
            else
            {
                lines.Add($"-- Numbers (index  value, only the non-zero ones), {numbers->Size} entries. Known: 0 hide, 2 duty timer on, 3 header icon, 4 duty state (0 hidden, 1 queue, 2 duty, 3 one line), 7 quest list on, 8 quest count, 9-18 quest icon, 19-28 objectives per quest, 29-38 progress, 129 duty section, 130 duty icon, 136 duty objective count, 137-146 their type, 147-156 their value, 167 completed bits, 171 FATE shown, 172 bonus, 173 level sync button, 174 FATE icon, 175 FATE objective count, 176-185 type, 186-195 value");
                for (var i = 0; i < numbers->Size && i < 300; i++)
                {
                    var value = numbers->IntArray[i];
                    if (value != 0)
                        lines.Add($"  N{i,3}  {value}");
                }
            }
        }
        catch (Exception exception)
        {
            lines.Add($"  could not read the tables: {exception.Message}");
        }
    }

    // A text with its control codes of the game written as \xNN so that nothing is lost and the file stays plain text.
    private static string Printable(string text)
    {
        var builder = new System.Text.StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c == '\n')
                builder.Append(" | ");
            else if (c < 0x20)
                builder.Append("\\x").Append(((int)c).ToString("X2"));
            else
                builder.Append(c);
        }

        return builder.ToString();
    }

    // The markers of the minimap two ways, to learn how the data of the game (the agent of the map) becomes what the window draws: the lists of the agent, and the marker
    // nodes the window made from them (inside the map component, id 18).
    private static unsafe void MarkerDump(AtkUnitBase* addon, List<string> lines)
    {
        lines.Add(string.Empty);
        lines.Add("=== Markers: data of the agent of the map ===");
        try
        {
            var agent = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentMap.Instance();
            if (agent == null)
            {
                lines.Add("  no agent");
                return;
            }

            var player = Plugin.ObjectTable.LocalPlayer;
            lines.Add($"Player world position: {(player is null ? "none" : $"{player.Position.X:0.00}, {player.Position.Y:0.00}, {player.Position.Z:0.00}")}");
            lines.Add($"Territory {agent->CurrentTerritoryId}  map {agent->CurrentMapId}  size factor {agent->CurrentMapSizeFactor} ({agent->CurrentMapSizeFactorFloat:0.###})  offset {agent->CurrentOffsetX},{agent->CurrentOffsetY}");
            lines.Add($"Counts: MiniMapMarkerCount {agent->MiniMapMarkerCount}  MapMarkerCount {agent->MapMarkerCount}  TempMapMarkerCount {agent->TempMapMarkerCount}  FlagMarkerCount {agent->FlagMarkerCount}");

            lines.Add("-- MiniMapMarkers (index  dataType/key  icon  secondary  scale  flags  X,Y raw  X/16,Y/16)");
            var mini = agent->MiniMapMarkers;
            for (var i = 0; i < Math.Min((int)agent->MiniMapMarkerCount, mini.Length); i++)
            {
                var m = mini[i];
                lines.Add($"  {i,3}  {m.DataType}/{m.DataKey}  icon {m.MapMarker.IconId}  sec {m.MapMarker.SecondaryIconId}  scale {m.MapMarker.Scale}  flags {m.MapMarker.IconFlags}  raw {m.MapMarker.X},{m.MapMarker.Y}  /16 {m.MapMarker.X / 16f:0.0},{m.MapMarker.Y / 16f:0.0}");
            }

            lines.Add($"Player entity id {(player is null ? 0u : player.EntityId)}");
            lines.Add("-- Objects around (kind  sub  name  owner  dx,dz from the player in yalms)");
            if (player is not null)
            {
                foreach (var obj in Plugin.ObjectTable)
                {
                    if (obj is null || obj.Address == player.Address)
                        continue;

                    var dx = obj.Position.X - player.Position.X;
                    var dz = obj.Position.Z - player.Position.Z;
                    if (dx * dx + dz * dz > 90f * 90f)
                        continue;

                    lines.Add($"  {obj.ObjectKind}  sub {obj.SubKind}  \"{obj.Name}\"  {dx:0.0},{dz:0.0}  owner {obj.OwnerId}  base {obj.BaseId}  entity {obj.EntityId:X}  nameplate icon {((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)obj.Address)->NamePlateIconId}");
                }
            }

            // The markers of the events of the game (FATEs, the event framework...): with an icon, a place in the world, a radius and the text of the tooltip.
            try
            {
                lines.Add($"-- EventMarkers (count {agent->EventMarkers.Count}): index  icon  world x,y,z  radius  map  type  dataId  levelId  state  flags  tooltip");
                for (var i = 0; i < agent->EventMarkers.Count && i < 200; i++)
                {
                    var e = agent->EventMarkers[i];
                    // The text is read only when its pointer and its length are sane: some entries have an empty pointer with a length (it made the read throw).
                    var tip = string.Empty;
                    var text = e.TooltipString;
                    if (text != null && text->StringLength > 0 && text->StringLength < 512 && (byte*)text->StringPtr != null)
                        tip = text->ToString().Replace("\n", " ");
                    else if (text != null)
                        tip = $"(no readable text, length {text->StringLength})";

                    lines.Add($"  {i,3}  icon {e.IconId}  pos {e.Position.X:0.0},{e.Position.Y:0.0},{e.Position.Z:0.0}  radius {e.Radius:0.0}  map {e.MapId}  type {e.MarkerType}  data {e.DataId}  level {e.LevelId}  territory {e.TerritoryTypeId}  zone {e.PlaceNameZoneId}  state {e.EventState}  flags {e.Flags}  \"{tip}\"");
                }
            }
            catch (Exception exception)
            {
                lines.Add($"  could not read the event markers: {exception.Message}");
            }

            // The party, as the game keeps it (the minimap draws them from here, as far as is known).
            lines.Add("-- Party (name  world x,z  dx,dz from the player)");
            foreach (var member in Plugin.PartyList)
            {
                var pos = member.Position;
                lines.Add($"  \"{member.Name}\"  {pos.X:0.0},{pos.Z:0.0}" + (player is null ? string.Empty : $"  {pos.X - player.Position.X:0.0},{pos.Z - player.Position.Z:0.0}"));
            }

            lines.Add("-- MiniMapGatheringMarkers (index  render  icon  X,Y raw)");
            var gathering = agent->MiniMapGatheringMarkers;
            for (var i = 0; i < gathering.Length; i++)
            {
                var g = gathering[i];
                if (g.ShouldRender != 0 || g.MapMarker.IconId != 0)
                    lines.Add($"  {i,3}  render {g.ShouldRender}  icon {g.MapMarker.IconId}  raw {g.MapMarker.X},{g.MapMarker.Y}");
            }

            lines.Add($"-- WarpMarkers (count {agent->WarpMarkerCount}, flags {agent->WarpMarkerFlags}): index  icon  secondary  scale  flags  subtext orientation/style  X,Y raw  X/16,Y/16");
            var warp = agent->WarpMarkers;
            for (var i = 0; i < Math.Min((int)agent->WarpMarkerCount, warp.Length); i++)
            {
                var w = warp[i];
                lines.Add($"  {i,3}  icon {w.IconId}  sec {w.SecondaryIconId}  scale {w.Scale}  flags {w.IconFlags}  sub {w.SubtextOrientation}/{w.SubtextStyle}  raw {w.X},{w.Y}  /16 {w.X / 16f:0.0},{w.Y / 16f:0.0}");
            }

            lines.Add($"-- FlagMarkers (count {agent->FlagMarkerCount}): icon  X,Y raw  territory  map  XFloat,YFloat");
            var flags = agent->FlagMapMarkers;
            for (var i = 0; i < Math.Min((int)agent->FlagMarkerCount, flags.Length); i++)
            {
                var f = flags[i];
                lines.Add($"  {i,3}  icon {f.MapMarker.IconId}  raw {f.MapMarker.X},{f.MapMarker.Y}  /16 {f.MapMarker.X / 16f:0.0},{f.MapMarker.Y / 16f:0.0}  territory {f.TerritoryId}  map {f.MapId}  float {f.XFloat:0.0},{f.YFloat:0.0}");
            }

            lines.Add($"-- TempMapMarkers (count {agent->TempMapMarkerCount}): index  icon  type  X,Y raw");
            var temp = agent->TempMapMarkers;
            for (var i = 0; i < Math.Min((int)agent->TempMapMarkerCount, temp.Length); i++)
            {
                var t = temp[i];
                var tooltip = t.TooltipText;
                var tooltipText = GameText(&tooltip);
                lines.Add($"  {i,3}  icon {t.MapMarker.IconId}  type {t.Type}  style {t.StyleFlags}  raw {t.MapMarker.X},{t.MapMarker.Y}  secondary {t.MapMarker.SecondaryIconId}  scale {t.MapMarker.Scale}  iconFlags {t.MapMarker.IconFlags}  subtext style {t.MapMarker.SubtextStyle}/{t.MapMarker.SubtextOrientation}  index {t.MapMarker.Index}  tooltip \"{Escape(tooltipText)}\"");
            }

            lines.Add("-- MapMarkers (index  dataType/key  icon  X,Y raw)");
            var big = agent->MapMarkers;
            for (var i = 0; i < Math.Min((int)agent->MapMarkerCount, big.Length); i++)
            {
                var m = big[i];
                lines.Add($"  {i,3}  {m.DataType}/{m.DataKey}  icon {m.MapMarker.IconId}  raw {m.MapMarker.X},{m.MapMarker.Y}");
            }
        }
        catch (Exception exception)
        {
            lines.Add($"  could not read the agent: {exception.Message}");
        }

        lines.Add(string.Empty);
        lines.Add("=== Markers: nodes of the window (inside the map component, id 18) ===");
        var manager = &addon->UldManager;
        for (var i = 0; i < Math.Min((int)manager->NodeListCount, 200); i++)
        {
            var node = manager->NodeList[i];
            if (node == null || node->NodeId != 18 || (int)node->Type < 1000)
                continue;

            lines.Add($"Map node: pos {node->X:0.#},{node->Y:0.#}  size {node->Width:0.#} x {node->Height:0.#}  origin {node->OriginX:0.#},{node->OriginY:0.#}  rot {node->Rotation:0.###}");
            var component = ((AtkComponentNode*)node)->Component;
            if (component == null)
                continue;

            var inner = &component->UldManager;
            for (var j = 0; j < Math.Min((int)inner->NodeListCount, 200); j++)
            {
                var marker = inner->NodeList[j];
                if (marker == null || ((int)marker->Type != 1004 && (int)marker->Type != 1001) || !marker->IsVisible())
                    continue;

                var icon = 0u;
                var markerComponent = ((AtkComponentNode*)marker)->Component;
                if (markerComponent != null)
                {
                    var parts = &markerComponent->UldManager;
                    for (var k = 0; k < Math.Min((int)parts->NodeListCount, 30); k++)
                    {
                        var child = parts->NodeList[k];
                        if (child == null || (int)child->Type != 2 || child->NodeId != 3)
                            continue;

                        var image = (AtkImageNode*)child;
                        var list = image->PartsList;
                        if (list != null && image->PartId < list->PartCount)
                        {
                            var asset = list->Parts[image->PartId].UldAsset;
                            if (asset != null && asset->AtkTexture.TextureType == TextureType.Resource && asset->AtkTexture.Resource != null)
                                icon = asset->AtkTexture.Resource->IconId;
                        }
                    }
                }

                lines.Add($"  {marker->Type} id {marker->NodeId}  icon {icon}  pos {marker->X:0.##},{marker->Y:0.##}  origin {marker->OriginX:0.#},{marker->OriginY:0.#}  size {marker->Width:0.#} x {marker->Height:0.#}  scale {marker->ScaleX:0.##}  rot {marker->Rotation:0.###}  alpha {marker->Alpha_2}");

                // Every piece of the marker (the icon, the arrow at the edge, the hover frames...) with what it draws.
                if (markerComponent != null)
                {
                    var pieces = &markerComponent->UldManager;
                    for (var k = 0; k < Math.Min((int)pieces->NodeListCount, 30); k++)
                    {
                        var piece = pieces->NodeList[k];
                        if (piece == null)
                            continue;

                        var text = "      " + Describe(piece, 0);
                        if ((int)piece->Type == 2)
                        {
                            var image = (AtkImageNode*)piece;
                            text += Parts(image->PartsList, image->PartId);
                        }

                        lines.Add(text);
                    }
                }
            }
        }
    }

    // The characters that are not plain ASCII are also written as their code (\uXXXX), to know which symbol a text really has.
    private static string Escape(string text)
    {
        var builder = new System.Text.StringBuilder(text.Length);
        foreach (var c in text)
        {
            builder.Append(c);
            if (c > 0x7E || c < 0x20)
                builder.Append($"<\\u{(int)c:X4}>");
        }

        return builder.ToString();
    }

    private static unsafe string Parts(AtkUldPartsList* list, uint partId)
    {
        if (list == null)
            return "  parts none";

        if (partId >= list->PartCount)
            return $"  part {partId} of {list->PartCount} (out of range)";

        var part = &list->Parts[partId];
        var text = $"  part {partId}/{list->PartCount} uv {part->U},{part->V} size {part->Width}x{part->Height}";

        var asset = part->UldAsset;
        if (asset == null)
            return text;

        text += $" texType {(int)asset->AtkTexture.TextureType}";

        // A picture that has no file (the game gives it a texture of its own while it runs): which object is behind it and how big it is.
        if (asset->AtkTexture.TextureType != TextureType.Resource)
        {
            var pointer = (nint)asset->AtkTexture.Resource;
            text += $" ptr 0x{pointer:X}";
            if (pointer != 0 && asset->AtkTexture.TextureType == TextureType.KernelTexture)
                text += $" kernel {asset->AtkTexture.KernelTexture->ActualWidth}x{asset->AtkTexture.KernelTexture->ActualHeight} format {(int)asset->AtkTexture.KernelTexture->TextureFormat}";
        }
        if (asset->AtkTexture.TextureType == TextureType.Resource && asset->AtkTexture.Resource != null)
        {
            var resource = asset->AtkTexture.Resource;
            text += $" icon {resource->IconId}";
            if (resource->TexFileResourceHandle != null)
                text += $" path {resource->TexFileResourceHandle->ResourceHandle.FileName}";
        }

        return text;
    }

    // One line for a node: type, id, visibility, place, size, rotation, and what it draws.
    private static unsafe string Describe(AtkResNode* node, int depth)
    {
        var indent = new string(' ', depth * 2);
        var text = $"{indent}[{depth}] {node->Type} ({(int)node->Type})  id {node->NodeId}  {(node->IsVisible() ? "shown" : "hidden")}  " +
                   $"{node->ScreenX:0.#},{node->ScreenY:0.#}  {node->Width:0.#} x {node->Height:0.#}  scale {node->ScaleX:0.##}" +
                   $"  pos {node->X:0.#},{node->Y:0.#}  rot {node->Rotation:0.###}  origin {node->OriginX:0.#},{node->OriginY:0.#}  alpha {node->Alpha_2}";

        if ((int)node->Type == 3)
        {
            var textNode = node->GetAsAtkTextNode();
            if (textNode != null)
                text += $"  text \"{Escape(textNode->NodeText.ToString().Replace("\n", "\\n"))}\"  font {(int)textNode->FontType} / {textNode->FontSize}  color {textNode->TextColor.R},{textNode->TextColor.G},{textNode->TextColor.B},{textNode->TextColor.A}  edge {textNode->EdgeColor.R},{textNode->EdgeColor.G},{textNode->EdgeColor.B},{textNode->EdgeColor.A}";
        }

        // The events the node answers to (type/param, as the game registered them): what a click on it sends to the window.
        var firstEvent = node->AtkEventManager.Event;
        if (firstEvent != null)
        {
            var chain = new System.Text.StringBuilder("  events");
            var guard = 0;
            for (var e = firstEvent; e != null && guard < 16; e = e->NextEvent, guard++)
                chain.Append($" {e->State.EventType}/{e->Param}");

            text += chain.ToString();
        }

        // Images and nine-grids: which picture (an icon of the game, or a texture file and the part of it) and how it is tinted.
        if ((int)node->Type == 2)
        {
            var image = (AtkImageNode*)node;
            text += Parts(image->PartsList, image->PartId) + $"  tint {node->Color.R},{node->Color.G},{node->Color.B},{node->Color.A}";
        }
        else if ((int)node->Type == 4)
        {
            var grid = (AtkNineGridNode*)node;
            text += Parts(grid->PartsList, grid->PartId) + $"  edges T{grid->TopOffset} B{grid->BottomOffset} L{grid->LeftOffset} R{grid->RightOffset}  tint {node->Color.R},{node->Color.G},{node->Color.B},{node->Color.A}";
        }

        return text;
    }

    // A node that is not in the list of the window (reached by a pointer of the window) and what hangs from it.
    private static unsafe void WalkChildren(AtkResNode* node, int depth, List<string> lines)
    {
        lines.Add(Describe(node, depth));
        if (depth >= 4)
            return;

        for (var child = node->ChildNode; child != null; child = child->PrevSiblingNode)
            WalkChildren(child, depth + 1, lines);
    }

    private static unsafe void Walk(AtkUldManager* manager, int depth, List<string> lines, ref int count)
    {
        var total = Math.Min((int)manager->NodeListCount, 200);

        // Windows with many copies of the same piece (the minimap has 85 map marker slots) would use up the whole limit on the first component:
        // below the top level only the components that are shown are opened (up to 20), the rest are listed without their insides.
        var opened = 0;
        for (var i = 0; i < total && count < MaxNodes; i++)
        {
            var node = manager->NodeList[i];
            if (node == null)
                continue;

            count++;
            var text = Describe(node, depth);

            lines.Add(text);

            if ((int)node->Type >= 1000 && depth < MaxDepth && (depth == 0 || (node->IsVisible() && opened < 20)))
            {
                opened++;
                var component = ((AtkComponentNode*)node)->Component;
                if (component != null)
                    Walk(&component->UldManager, depth + 1, lines, ref count);
            }
        }
    }
}
