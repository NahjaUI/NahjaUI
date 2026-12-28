using System;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;
using NahjaUI.Game;

namespace NahjaUI.Windows;

/// <summary>
/// The "Debug" page (hidden: "/nui debug" shows it for this session). Type the name or the id of an enhancement, an enfeeblement or an ability and it shows
/// the icon the game uses, big, and the text of its tooltip. Only a tool for the author: nothing here is saved.
/// </summary>
internal sealed class DebugPage
{
    private bool isAction;
    private string query = string.Empty;
    private uint selectedId;
    private bool hasSelection;
    private string savedMessage = string.Empty;
    private string windowName = "_ToDoList";
    private int iconToSave = 60493;

    public void Draw()
    {
        // Any icon of the game by its number, as a PNG in the debug-icons folder (the markers of the map, say), to look at the real picture.
        ImGui.SetNextItemWidth(120f);
        ImGui.InputInt("##icon_to_save", ref iconToSave, 0, 0);
        ImGui.SameLine();
        if (ImGui.Button("Save this icon of the game") && iconToSave > 0)
        {
            var iconFolder = Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "debug-icons");
            Directory.CreateDirectory(iconFolder);
            SaveIcon((uint)iconToSave, Path.Combine(iconFolder, $"icon_{iconToSave}.png"));
        }

        // The minimap: the icons worked out from the data of the game (not from the game's window) are drawn as rings over the real ones, to compare them.
        var compare = NahjaUI.Modules.Minimap.MinimapModule.CompareData;
        if (ImGui.Checkbox("Minimap: compare the icons with the game's data", ref compare))
            NahjaUI.Modules.Minimap.MinimapModule.CompareData = compare;

        var fromData = NahjaUI.Modules.Minimap.MinimapModule.DrawFromData;
        if (ImGui.Checkbox("Minimap: draw the icons that the data explains from the data", ref fromData))
            NahjaUI.Modules.Minimap.MinimapModule.DrawFromData = fromData;

        var keepWindow = NahjaUI.Modules.Minimap.MinimapModule.KeepGameWindow;
        if (ImGui.Checkbox("Minimap: keep the game's window (needed to save dumps of it and to compare; the square map hides it otherwise)", ref keepWindow))
            NahjaUI.Modules.Minimap.MinimapModule.KeepGameWindow = keepWindow;

        var seeThrough = NahjaUI.Modules.Minimap.MinimapModule.SeeThroughTest;
        if (ImGui.Checkbox("Minimap: draw it semi-transparent (to see what the game still paints under it)", ref seeThrough))
            NahjaUI.Modules.Minimap.MinimapModule.SeeThroughTest = seeThrough;

        // Walk away from / towards the flag (or the party) while it records: it says for each frame how far it is and whether the window shows it inside the map or at the edge.
        if (ImGui.Button("Minimap: record 10 seconds of the markers at the edge"))
            NahjaUI.Modules.Minimap.MinimapModule.StartEdgeRecord();

        if (NahjaUI.Modules.Minimap.MinimapModule.EdgeRecordMessage.Length > 0)
        {
            ImGui.SameLine();
            ImGui.TextDisabled(NahjaUI.Modules.Minimap.MinimapModule.EdgeRecordMessage);
        }

        // Every action the game is asked to use (also the calls of other addons) with the state of its action queue before and after: press it, spam the action that does
        // not come out (over the frame of the one to resurrect, say) for some seconds, press it again, and the file says what the game answered each time.
        if (!NahjaUI.Modules.HudBars.MouseoverActions.Recording)
        {
            if (ImGui.Button("Actions: start recording the calls to use an action"))
                NahjaUI.Modules.HudBars.MouseoverActions.StartRecording();
        }
        else if (ImGui.Button($"Actions: stop and save ({NahjaUI.Modules.HudBars.MouseoverActions.RecordedCount} calls)"))
        {
            savedMessage = NahjaUI.Modules.HudBars.MouseoverActions.StopRecording();
        }

        ImGui.Separator();

        // The nodes of any open game window (by its internal name) go to a text file: it is how the shape of a window is learned before replacing it.
        ImGui.SetNextItemWidth(200f);
        ImGui.InputText("##debugwindowname", ref windowName, 48);
        ImGui.SameLine();
        if (ImGui.Button("Save the nodes of this window"))
            savedMessage = AddonNodeDump.Save(windowName.Trim());

        // The name of the file just saved, to paste it in the chat.
        if (savedMessage.StartsWith("Saved: ", StringComparison.Ordinal))
        {
            ImGui.SameLine();
            if (ImGui.Button("Copy the file name"))
                ImGui.SetClipboardText(System.IO.Path.GetFileName(savedMessage.Substring(7)));
        }

        // A ray from the camera to each object near it, against the walls and floors of the game: the file says which ones are blocked and how long the rays took.
        if (ImGui.Button("Save the line of sight to the objects around"))
            savedMessage = LineOfSightProbe.Save();

        ImGui.TextDisabled("Stand somewhere with walls or another floor between you and some NPCs or players, look at the game and press it (it changes nothing on screen).");

        // Which characters each font of the game has (to know which ones the NahjaUI fonts lack).
        if (ImGui.Button("Save the characters of the game's fonts"))
            savedMessage = GameFontDump.Save();

        ImGui.TextDisabled("Writes a text file with the characters of each font of the game (open it as UTF-8).");

        ImGui.TextDisabled("Window name: _ToDoList is the Duty List. Open it in the game (inside a duty too) and press the button.");

        // Records what the game does while the user clicks in that window (see ClickRecorder): the events the window gets and the calls to the map and the Journal.
        if (!ClickRecorder.Recording)
        {
            if (ImGui.Button("Record the clicks on this window"))
                ClickRecorder.Start(windowName.Trim());
        }
        else
        {
            ImGui.TextColored(new Vector4(1f, 0.4f, 0.4f, 1f), $"Recording ({ClickRecorder.LineCount} lines). Click in the game now.");
            ImGui.SameLine();
            if (ImGui.Button("Stop and save"))
                savedMessage = ClickRecorder.Stop(true);
        }

        if (!NahjaUI.Modules.DutyList.DutyListModule.FrameRecording)
        {
            if (ImGui.Button("Record the frames of NahjaUI's Duty List"))
                NahjaUI.Modules.DutyList.DutyListModule.StartFrameRecord();
        }
        else
        {
            ImGui.TextColored(new Vector4(1f, 0.4f, 0.4f, 1f), $"Recording the Duty List ({NahjaUI.Modules.DutyList.DutyListModule.FrameLineCount} lines).");
            ImGui.SameLine();
            if (ImGui.Button("Stop and save##dutyframes"))
                savedMessage = NahjaUI.Modules.DutyList.DutyListModule.StopFrameRecord();
        }

        ImGui.TextDisabled("Inside a duty, record about 10 seconds while the clock flickers, then stop. It writes only the moments in which something changes or a frame is slow.");

        ImGui.TextDisabled("It only watches: it writes down what the window receives and what the game calls (map, Journal) when you click, for example on the objective of a quest of the game's own Duty List. Turn NahjaUI's Duty List off first so the game's one is the one you click.");
        ImGui.Separator();

        if (ImGui.RadioButton("Enhancement / enfeeblement", !isAction))
        {
            isAction = false;
            hasSelection = false;
        }

        ImGui.SameLine();
        if (ImGui.RadioButton("Ability", isAction))
        {
            isAction = true;
            hasSelection = false;
        }

        ImGui.SetNextItemWidth(320f);
        if (ImGui.InputText("Name or id##debugquery", ref query, 64))
            hasSelection = false;

        var text = query.Trim();
        if (text.Length > 0 && uint.TryParse(text, out var typedId))
        {
            selectedId = typedId;
            hasSelection = true;
        }
        else if (text.Length > 0 && !hasSelection)
        {
            DrawResults(text);
        }

        if (hasSelection)
        {
            ImGui.Separator();
            DrawSelected();
        }
        else if (savedMessage.Length > 0)
        {
            ImGui.Spacing();
            ImGui.TextWrapped(savedMessage);
        }
    }

    private void DrawResults(string text)
    {
        if (isAction)
        {
            foreach (var found in GameNames.SearchActions(text, 12))
            {
                if (ImGui.Selectable($"{found.Name}  (id {found.Id})##debugaction{found.Id}"))
                {
                    selectedId = found.Id;
                    hasSelection = true;
                }
            }
        }
        else
        {
            foreach (var found in GameNames.SearchStatuses(text, 12))
            {
                if (ImGui.Selectable($"{found.Name}  (id {found.Id})##debugstatus{found.Id}"))
                {
                    selectedId = found.Id;
                    hasSelection = true;
                }
            }
        }
    }

    private void DrawSelected()
    {
        var name = isAction ? GameNames.ActionName(selectedId) : GameNames.StatusName(selectedId);
        var iconId = isAction ? GameNames.ActionIconId(selectedId) : GameNames.StatusIconId(selectedId);
        var description = isAction ? GameNames.ActionDescription(selectedId) : GameNames.StatusDescription(selectedId);

        if (string.IsNullOrEmpty(name) && iconId == 0)
        {
            ImGui.TextUnformatted($"Nothing with id {selectedId}.");
            return;
        }

        ImGui.TextUnformatted($"{name}   (id {selectedId}, icon {iconId})");

        if (!isAction)
        {
            var category = GameNames.StatusCategory(selectedId);
            ImGui.TextUnformatted($"{(category == 1 ? "Enhancement" : category == 2 ? "Enfeeblement" : "Other")}, up to {GameNames.MaxStacks(selectedId)} stack(s)");
        }

        if (iconId != 0)
        {
            var texture = Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(iconId)).GetWrapOrEmpty();
            var native = new Vector2(texture.Width, texture.Height);
            const float zoom = 5f;

            // The icon big (to look at it and take a screenshot) and at its real size next to it.
            var bigSize = native * zoom;
            var origin = ImGui.GetCursorScreenPos();
            ImGui.Dummy(bigSize);
            var drawList = ImGui.GetWindowDrawList();
            drawList.AddImage(texture.Handle, origin, origin + bigSize, new Vector2(0f, 0f), new Vector2(1f, 1f), 0xFFFFFFFFu);

            ImGui.SameLine();
            var smallOrigin = ImGui.GetCursorScreenPos();
            ImGui.Dummy(native);
            drawList.AddImage(texture.Handle, smallOrigin, smallOrigin + native, new Vector2(0f, 0f), new Vector2(1f, 1f), 0xFFFFFFFFu);
        }

        ImGui.Spacing();
        if (description.Length > 0)
            ImGui.TextWrapped(description);
        else
            ImGui.TextDisabled("The game has no text for this one.");

        // One button: the icon (PNG, real size) and everything the game says about it (a text file) go to the debug-icons folder of the plugin,
        // so they can be handed over at once. It can be used for as many entries as wanted: each one makes its own two files.
        ImGui.Spacing();
        if (ImGui.Button("Save for Claude"))
            SaveEntry(iconId, name, description);

        if (savedMessage.Length > 0)
            ImGui.TextWrapped(savedMessage);
    }

    private void SaveEntry(uint iconId, string name, string description)
    {
        try
        {
            var folder = Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "debug-icons");
            Directory.CreateDirectory(folder);

            var clean = new string(name.Where(c => char.IsLetterOrDigit(c)).ToArray());
            var stem = Path.Combine(folder, $"{(isAction ? "action" : "status")}_{selectedId}_{clean}");

            var lines = new System.Collections.Generic.List<string>
            {
                $"Type: {(isAction ? "ability" : "status")}",
                $"Id: {selectedId}",
                $"Name: {name}",
                $"Icon id: {iconId}"
            };

            if (!isAction)
            {
                var category = GameNames.StatusCategory(selectedId);
                lines.Add($"Kind: {(category == 1 ? "enhancement" : category == 2 ? "enfeeblement" : "other")}");
                lines.Add($"Max stacks: {GameNames.MaxStacks(selectedId)}");
            }
            else
            {
                lines.Add($"Level: {GameNames.ActionLevel(selectedId)}");
            }

            lines.Add(string.Empty);
            lines.Add(description);
            File.WriteAllLines(stem + ".txt", lines);

            if (iconId != 0)
                SaveIcon(iconId, stem + ".png");
            else
                savedMessage = $"Saved: {stem}.txt";
        }
        catch (Exception exception)
        {
            savedMessage = $"Could not save: {exception.Message}";
        }
    }

    private void SaveIcon(uint iconId, string path)
    {
        try
        {
            if (Plugin.TextureProvider is not ITextureReadbackProvider readback)
            {
                savedMessage = "This version of the game's plugin system cannot save images.";
                return;
            }

            // The picture loads in the background: when it is not there yet, an empty one would be saved (a file of 98 bytes), so it waits for the next press.
            if (!Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(iconId)).TryGetWrap(out var texture, out _))
            {
                savedMessage = $"Icon {iconId} is still loading: press the button again.";
                return;
            }

            var png = new Guid("1b7cfaf4-713f-473c-bbcd-6137425faeaf");

            savedMessage = $"Saving {path}";
            readback.SaveToFileAsync(texture, png, path).ContinueWith(task =>
                savedMessage = task.IsFaulted ? $"Could not save: {task.Exception?.GetBaseException().Message}" : $"Saved: {path}");
        }
        catch (Exception exception)
        {
            savedMessage = $"Could not save: {exception.Message}";
        }
    }
}
