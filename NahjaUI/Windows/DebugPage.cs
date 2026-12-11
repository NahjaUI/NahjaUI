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

    public void Draw()
    {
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

            var texture = Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(iconId)).GetWrapOrEmpty();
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
