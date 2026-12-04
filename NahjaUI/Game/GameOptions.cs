using System;

namespace NahjaUI.Game;

/// <summary>Reads and writes the game's own options (the ones of the Character Configuration and of the controls) by name.</summary>
internal static class GameOptions
{
    public static bool TryRead(string name, out uint value)
    {
        if (Plugin.GameConfig.UiControl.TryGet(name, out value))
            return true;

        return Plugin.GameConfig.UiConfig.TryGet(name, out value);
    }

    public static void Write(string name, uint value)
    {
        if (Plugin.GameConfig.UiControl.TryGet(name, out uint _))
            Plugin.GameConfig.UiControl.Set(name, value);
        else
            Plugin.GameConfig.UiConfig.Set(name, value);
    }

    /// <summary>Turns an option on if it is off (it never touches it when it is already on). Nothing is given back afterwards.</summary>
    public static void TurnOn(string name)
    {
        try
        {
            if (TryRead(name, out var value) && value == 0)
                Write(name, 1u);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "NahjaUI: the game option {0} could not be turned on.", name);
        }
    }
}
