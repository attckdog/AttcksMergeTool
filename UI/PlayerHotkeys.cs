namespace AttcksMergeTool.UI;

/// <summary>Everything a player hotkey can do.</summary>
public enum PlayerCommand
{
    PlayPause,
    Stop,
    SeekBack,
    SeekForward,
    SeekBackFine,
    SeekForwardFine,
    SeekBackLarge,
    SeekForwardLarge,
    JumpToStart,
    JumpToEnd,
    JumpToPercent,
    Next,
    Previous,
    NextChapter,
    PreviousChapter,
    ToggleShuffle,
    VolumeUp,
    VolumeDown,
    Mute,
    SpeedDown,
    SpeedUp,
    SpeedReset,
    Fullscreen,
    LeaveFullscreen,
    ToggleScript,
    NextScript,
    OffsetDown,
    OffsetUp,
    ToggleDevice,
    HomeDevice,
    ToggleFavorite,
    ToggleDeleteFlag,
    FocusFilter,
    MoveUpInPlaylist,
    MoveDownInPlaylist,
    ShowKeys
}

/// <summary>
/// The player's hotkeys, in one table: the key handler looks commands up here and the help
/// lists it, so the two cannot disagree.
/// </summary>
public static class PlayerHotkeys
{
    public const int SeekMs = 5000;
    public const int SeekFineMs = 1000;
    public const int SeekLargeMs = 30_000;
    public const int VolumeStep = 5;
    public const float SpeedStep = 0.25F;
    public const int OffsetStepMs = 25;

    public static readonly (Keys[] Keys, PlayerCommand Command, string Description)[] Bindings = [
        ([Keys.Space, Keys.K], PlayerCommand.PlayPause, "Play / pause"),
        ([Keys.S], PlayerCommand.Stop, "Stop"),
        ([Keys.Left], PlayerCommand.SeekBack, "Back 5 seconds"),
        ([Keys.Right], PlayerCommand.SeekForward, "Forward 5 seconds"),
        ([Keys.Shift | Keys.Left], PlayerCommand.SeekBackFine, "Back 1 second"),
        ([Keys.Shift | Keys.Right], PlayerCommand.SeekForwardFine, "Forward 1 second"),
        ([Keys.Control | Keys.Left], PlayerCommand.SeekBackLarge, "Back 30 seconds"),
        ([Keys.Control | Keys.Right], PlayerCommand.SeekForwardLarge, "Forward 30 seconds"),
        ([Keys.Home], PlayerCommand.JumpToStart, "Jump to the start"),
        ([Keys.End], PlayerCommand.JumpToEnd, "Jump to the last 5 seconds"),
        ([Keys.D0, Keys.D1, Keys.D2, Keys.D3, Keys.D4, Keys.D5, Keys.D6, Keys.D7, Keys.D8, Keys.D9], PlayerCommand.JumpToPercent, "Jump to 0% - 90% of the video"),
        ([Keys.N, Keys.PageDown], PlayerCommand.Next, "Next video"),
        ([Keys.P, Keys.PageUp], PlayerCommand.Previous, "Previous video"),
        ([Keys.Shift | Keys.N], PlayerCommand.NextChapter, "Next chapter or bookmark"),
        ([Keys.Shift | Keys.P], PlayerCommand.PreviousChapter, "Previous chapter or bookmark"),
        ([Keys.R], PlayerCommand.ToggleShuffle, "Shuffle on / off"),
        ([Keys.Up], PlayerCommand.VolumeUp, "Volume up"),
        ([Keys.Down], PlayerCommand.VolumeDown, "Volume down"),
        ([Keys.M], PlayerCommand.Mute, "Mute / unmute"),
        ([Keys.OemOpenBrackets], PlayerCommand.SpeedDown, "Slower"),
        ([Keys.OemCloseBrackets], PlayerCommand.SpeedUp, "Faster"),
        ([Keys.Oemplus], PlayerCommand.SpeedReset, "Normal speed"),
        ([Keys.F, Keys.F11], PlayerCommand.Fullscreen, "Fullscreen on / off"),
        ([Keys.Escape], PlayerCommand.LeaveFullscreen, "Leave fullscreen"),
        ([Keys.C], PlayerCommand.ToggleScript, "Show / hide the script"),
        ([Keys.V], PlayerCommand.NextScript, "Next script, for a video with several"),
        ([Keys.Oemcomma], PlayerCommand.OffsetDown, "Script offset -25 ms (later)"),
        ([Keys.OemPeriod], PlayerCommand.OffsetUp, "Script offset +25 ms (earlier)"),
        ([Keys.D | Keys.Control], PlayerCommand.ToggleDevice, "Connect / disconnect the device"),
        ([Keys.H], PlayerCommand.HomeDevice, "Home the device"),
        ([Keys.L], PlayerCommand.ToggleFavorite, "Favorite on / off"),
        ([Keys.Delete], PlayerCommand.ToggleDeleteFlag, "Flag for delete on / off"),
        ([Keys.Control | Keys.F], PlayerCommand.FocusFilter, "Search the library"),
        ([Keys.Alt | Keys.Up], PlayerCommand.MoveUpInPlaylist, "Move the selected video up its playlist, in the library"),
        ([Keys.Alt | Keys.Down], PlayerCommand.MoveDownInPlaylist, "Move the selected video down its playlist, in the library"),
        ([Keys.F1], PlayerCommand.ShowKeys, "Show these keys")
    ];

    private static readonly Dictionary<Keys, PlayerCommand> Map =
        Bindings.SelectMany(binding => binding.Keys.Select(key => (key, binding.Command))).ToDictionary(pair => pair.key, pair => pair.Command);

    /// <summary>Keys the video list keeps for moving through itself while it has focus.</summary>
    private static readonly HashSet<Keys> ListKeys = [Keys.Up, Keys.Down, Keys.PageUp, Keys.PageDown, Keys.Home, Keys.End, Keys.Enter];

    /// <summary>Keys that still work while typing in a field.</summary>
    private static readonly HashSet<PlayerCommand> FieldCommands = [PlayerCommand.ShowKeys, PlayerCommand.FocusFilter];

    /// <summary>What the library hands on to the player, which plays on while the library is on show.</summary>
    private static readonly HashSet<PlayerCommand> LibraryCommands = [
        PlayerCommand.PlayPause, PlayerCommand.Stop, PlayerCommand.Next, PlayerCommand.Previous,
        PlayerCommand.NextChapter, PlayerCommand.PreviousChapter, PlayerCommand.ToggleShuffle,
        PlayerCommand.Mute, PlayerCommand.ToggleDevice, PlayerCommand.HomeDevice
    ];

    /// <summary>Whether <paramref name="command"/> reaches the player from the library.</summary>
    public static bool WorksFromLibrary(PlayerCommand command) => LibraryCommands.Contains(command);

    /// <summary>The command for <paramref name="keyData"/> given what has focus, or null to let the control have the key.</summary>
    public static PlayerCommand? Find(Keys keyData, bool typing, bool inList) {
        if (!Map.TryGetValue(keyData, out PlayerCommand command)) return null;
        if (typing && !FieldCommands.Contains(command)) return null;
        if (inList && ListKeys.Contains(keyData)) return null;

        return command;
    }

    /// <summary>The help text: every binding with its keys.</summary>
    public static string Help() =>
        string.Join("\r\n", Bindings.Select(binding => $"{string.Join(" / ", binding.Keys.Take(2).Select(Describe)) + (binding.Keys.Length > 2 ? " ... 9" : ""),-22}{binding.Description}"))
        + "\r\n\r\nCtrl+1, Ctrl+2 and Ctrl+3 go to the library, the player and the tools. Ctrl+B shrinks the menu on the left to icons, or brings the names back. In the library, play / pause, "
        + "stop, next, previous, the chapter keys, shuffle, mute and the device keys still reach the player."
        + "\r\n\r\nWhile a video list has focus, the arrows, Page Up/Down, Home and End move through it and "
        + "Enter plays. Press Escape to give the keys back to the player.";

    private static string Describe(Keys keys) {
        string key = (keys & Keys.KeyCode) switch {
            Keys.Left => "Left",
            Keys.Right => "Right",
            Keys.Up => "Up",
            Keys.Down => "Down",
            Keys.OemOpenBrackets => "[",
            Keys.OemCloseBrackets => "]",
            Keys.Oemplus => "=",
            Keys.Oemcomma => ",",
            Keys.OemPeriod => ".",
            Keys.PageUp => "Page Up",
            Keys.PageDown => "Page Down",
            Keys.D0 => "0",
            Keys.D1 => "1",
            Keys code => code.ToString()
        };

        return ((keys & Keys.Control) != 0 ? "Ctrl+" : "") + ((keys & Keys.Alt) != 0 ? "Alt+" : "") + ((keys & Keys.Shift) != 0 ? "Shift+" : "") + key;
    }
}
