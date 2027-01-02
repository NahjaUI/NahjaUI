using System;
using System.IO;
using System.Text;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace NahjaUI.Game;

/// <summary>
/// A debug tool: writes everything the map agent of the game holds in each of its marker lists (event markers with no filter by map, map markers, temporary markers,
/// minimap markers), to find out which one carries a thing the minimap draws (the objectives of a Frontline, say). Reads typed fields of ClientStructs only.
/// </summary>
internal static unsafe class MapMarkerDump
{
    public static string Save()
    {
        try
        {
            var agent = AgentMap.Instance();
            if (agent == null)
                return "The map agent is not there.";

            var text = new StringBuilder();
            var self = Plugin.ObjectTable.LocalPlayer;
            text.AppendLine($"{DateTime.Now:HH:mm:ss}  territory {agent->CurrentTerritoryId}  map {agent->CurrentMapId}  pvp {Plugin.ClientState.IsPvP}  player {self?.Position.X:0.0},{self?.Position.Z:0.0}");

            text.AppendLine();
            text.AppendLine($"EventMarkers: {agent->EventMarkers.Count} (icon | world x,z | map | territory | type | radius | data id | level id)");
            for (var i = 0; i < agent->EventMarkers.Count && i < 400; i++)
            {
                var marker = agent->EventMarkers[i];
                text.AppendLine($"  {i}: icon {marker.IconId} | {marker.Position.X:0.0},{marker.Position.Z:0.0} | map {marker.MapId} | territory {marker.TerritoryTypeId} | type {marker.MarkerType} | radius {marker.Radius:0.0} | data {marker.DataId} | level {marker.LevelId}");
            }

            text.AppendLine();
            text.AppendLine($"MapMarkers: {agent->MapMarkerCount} (icon | x,z = X/16,Y/16 | data type | data key)");
            var mapMarkers = agent->MapMarkers;
            for (var i = 0; i < Math.Min((int)agent->MapMarkerCount, mapMarkers.Length); i++)
            {
                var marker = mapMarkers[i];
                text.AppendLine($"  {i}: icon {marker.MapMarker.IconId} | {marker.MapMarker.X / 16f:0.0},{marker.MapMarker.Y / 16f:0.0} | type {marker.DataType} | key {marker.DataKey}");
            }

            text.AppendLine();
            text.AppendLine($"TempMapMarkers: {agent->TempMapMarkerCount} (icon | x,z | type)");
            var temp = agent->TempMapMarkers;
            for (var i = 0; i < Math.Min((int)agent->TempMapMarkerCount, temp.Length); i++)
            {
                var marker = temp[i];
                text.AppendLine($"  {i}: icon {marker.MapMarker.IconId} | {marker.MapMarker.X / 16f:0.0},{marker.MapMarker.Y / 16f:0.0} | type {marker.Type}");
            }

            text.AppendLine();
            text.AppendLine($"MiniMapMarkers: {agent->MiniMapMarkerCount} (icon | x,z | data type | data key)");
            var mini = agent->MiniMapMarkers;
            for (var i = 0; i < Math.Min((int)agent->MiniMapMarkerCount, mini.Length); i++)
            {
                var marker = mini[i];
                text.AppendLine($"  {i}: icon {marker.MapMarker.IconId} | {marker.MapMarker.X / 16f:0.0},{marker.MapMarker.Y / 16f:0.0} | type {marker.DataType} | key {marker.DataKey}");
            }

            var folder = Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "debug-icons");
            Directory.CreateDirectory(folder);
            var name = $"agent-markers_{DateTime.Now:HHmmss}.txt";
            File.WriteAllText(Path.Combine(folder, name), text.ToString());
            return $"Saved {name} in the debug-icons folder.";
        }
        catch (Exception ex)
        {
            return $"Could not save: {ex.Message}";
        }
    }
}
