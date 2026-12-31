using AttcksMergeTool.Services;

using LibVLCSharp.Shared;

namespace AttcksMergeTool.UI;

/// <summary>The player's hotkeys, and the messages that confirm what each one did.</summary>
public sealed partial class PlayerView
{
    private const float MinRate = 0.25F;
    private const float MaxRate = 4F;

    /// <summary>Takes a key pressed anywhere in the window while the player is on show. False leaves it to the control.</summary>
    /// <param name="typing">Whether the focus is in a field that takes text.</param>
    public bool HandleKey(Keys keyData, bool typing) {
        bool inList = _lstQueue.Focused;

        // Escape leaves the list, handing the keys back to the player, before it means leaving
        // fullscreen.
        if (keyData == Keys.Escape && (typing || inList)) {
            ReleaseFocus();
            return true;
        }

        if (PlayerHotkeys.Find(keyData, typing, inList) is not { } command) return false;

        Execute(command, keyData);
        return true;
    }

    public void Execute(PlayerCommand command, Keys keyData = Keys.None) {
        switch (command) {
            case PlayerCommand.PlayPause:
                TogglePlay();
                break;
            case PlayerCommand.Stop:
                StopPlayback();
                ShowMessage("Stopped");
                break;
            case PlayerCommand.SeekBack:
                SeekBy(-PlayerHotkeys.SeekMs);
                break;
            case PlayerCommand.SeekForward:
                SeekBy(PlayerHotkeys.SeekMs);
                break;
            case PlayerCommand.SeekBackFine:
                SeekBy(-PlayerHotkeys.SeekFineMs);
                break;
            case PlayerCommand.SeekForwardFine:
                SeekBy(PlayerHotkeys.SeekFineMs);
                break;
            case PlayerCommand.SeekBackLarge:
                SeekBy(-PlayerHotkeys.SeekLargeMs);
                break;
            case PlayerCommand.SeekForwardLarge:
                SeekBy(PlayerHotkeys.SeekLargeMs);
                break;
            case PlayerCommand.JumpToStart:
                SeekTo(0);
                ShowMessage("Start");
                break;
            case PlayerCommand.JumpToEnd:
                SeekTo((int)_player.Length - 5000);
                break;
            case PlayerCommand.JumpToPercent:
                int tenths = (keyData & Keys.KeyCode) - Keys.D0;
                SeekTo((int)(_player.Length * tenths / 10));
                ShowMessage($"{tenths * 10}%");
                break;
            case PlayerCommand.Next:
                PlayRelative(1);
                break;
            case PlayerCommand.Previous:
                PlayRelative(-1);
                break;
            case PlayerCommand.NextChapter:
                GoToChapter(forward: true);
                break;
            case PlayerCommand.PreviousChapter:
                GoToChapter(forward: false);
                break;
            case PlayerCommand.ToggleShuffle:
                _chkShuffle.Checked = !_chkShuffle.Checked;
                ShowMessage(_chkShuffle.Checked ? "Shuffle on" : "Shuffle off");
                break;
            case PlayerCommand.VolumeUp:
            case PlayerCommand.VolumeDown:
                int step = command == PlayerCommand.VolumeUp ? PlayerHotkeys.VolumeStep : -PlayerHotkeys.VolumeStep;
                _volume.Value = Math.Clamp(_volume.Value + step, _volume.Minimum, _volume.Maximum);
                if (_player.Mute) _player.Mute = false;
                ShowMessage($"Volume {_volume.Value}%");
                break;
            case PlayerCommand.Mute:
                _player.Mute = !_player.Mute;
                ShowMessage(_player.Mute ? "Muted" : $"Volume {_volume.Value}%");
                break;
            case PlayerCommand.SpeedDown:
                SetRate(_player.Rate - PlayerHotkeys.SpeedStep);
                break;
            case PlayerCommand.SpeedUp:
                SetRate(_player.Rate + PlayerHotkeys.SpeedStep);
                break;
            case PlayerCommand.SpeedReset:
                SetRate(1F);
                break;
            case PlayerCommand.Fullscreen:
                ToggleFullscreen();
                break;
            case PlayerCommand.LeaveFullscreen:
                if (_fullscreen) ToggleFullscreen();
                break;
            case PlayerCommand.ToggleScript:
                _chkShowScript.Checked = !_chkShowScript.Checked;
                break;
            case PlayerCommand.NextScript:
                if (Target is { } item) _scripts.Next(item);
                break;
            case PlayerCommand.OffsetDown:
                ChangeOffset(-PlayerHotkeys.OffsetStepMs);
                break;
            case PlayerCommand.OffsetUp:
                ChangeOffset(PlayerHotkeys.OffsetStepMs);
                break;
            case PlayerCommand.ToggleDevice:
                ToggleDevice();
                ShowMessage(_runner is null ? "Device disconnected" : "Device connected");
                break;
            case PlayerCommand.HomeDevice:
                HomeDevice();
                ShowMessage(_runner is null ? "No device connected" : "Device homed");
                break;
            case PlayerCommand.ToggleFavorite:
                ToggleFlag(favorite: true);
                break;
            case PlayerCommand.ToggleDeleteFlag:
                ToggleFlag(favorite: false);
                break;
            case PlayerCommand.FocusFilter:
                if (_fullscreen) ToggleFullscreen();
                SearchRequested?.Invoke();
                break;
            case PlayerCommand.MoveUpInPlaylist:
            case PlayerCommand.MoveDownInPlaylist:
                ShowMessage("Open the playlist in the library to put its videos in order");
                break;
            case PlayerCommand.ShowKeys:
                ShowKeys(this);
                break;
        }
    }

    /// <summary>The video a key acts on: the one playing, or else the one selected up next.</summary>
    private PlayerItem? Target => _current ?? SelectedItem;

    private void ToggleFlag(bool favorite) {
        if (Target is not { } item) return;

        bool on = favorite ? !_library.IsFavorite(item) : !_library.IsFlagged(item);

        if (favorite) _library.SetFavorite([item], on);
        else _library.SetFlagged([item], on);

        ShowMessage(favorite
            ? on ? $"\u2605 Favorite: {item.Name}" : $"Not a favorite: {item.Name}"
            : on ? $"\u2715 Flagged for delete: {item.Name}" : $"Delete flag removed: {item.Name}");
    }

    private void SetRate(float rate) {
        rate = Math.Clamp(MathF.Round(rate / PlayerHotkeys.SpeedStep) * PlayerHotkeys.SpeedStep, MinRate, MaxRate);
        _player.SetRate(rate);
        ShowMessage($"Speed {rate:0.##}x");
    }

    /// <summary>Nudges the script against the video, for a device that runs early or late.</summary>
    private void ChangeOffset(int deltaMs) {
        Settings.OffsetMs = Math.Clamp(Settings.OffsetMs + deltaMs, -1000, 1000);
        if (_runner is { } runner) runner.Sync.OffsetMs = Settings.OffsetMs;

        _saveSettings();
        ShowMessage($"Script offset {Settings.OffsetMs:+0;-0;0} ms");
    }

    /// <summary>Shows every key and what it does, over <paramref name="owner"/>.</summary>
    public static void ShowKeys(IWin32Window owner) {
        using var dialog = new Form {
            Text = "Player Keys",
            Size = new Size(640, 820),
            Icon = AppIcon.Window,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            BackColor = Theme.Window,
            ForeColor = Theme.Text
        };

        dialog.Controls.Add(new TextBox {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.None,
            BackColor = Theme.Window,
            ForeColor = Theme.Text,
            Font = Theme.LogFont,
            Text = PlayerHotkeys.Help(),
            TabStop = false
        });

        dialog.KeyPreview = true;
        dialog.KeyDown += (_, e) => {
            if (e.KeyCode is Keys.Escape or Keys.F1) dialog.Close();
        };

        dialog.ShowDialog(owner);
    }

    /// <summary>
    /// Confirms a hotkey: over the picture, when there is one, and in the toolbar either way,
    /// so it is seen whether or not a video is playing.
    /// </summary>
    private void ShowMessage(string text) {
        _lblMessage.Text = text;
        _lblMessage.ForeColor = Theme.Link;

        if (_player.Media is null) return;

        _player.SetMarqueeInt(VideoMarqueeOption.Enable, 1);
        _player.SetMarqueeInt(VideoMarqueeOption.Size, Math.Max(24, _video.Height / 22));
        _player.SetMarqueeInt(VideoMarqueeOption.Position, 5);
        _player.SetMarqueeInt(VideoMarqueeOption.X, 20);
        _player.SetMarqueeInt(VideoMarqueeOption.Y, 20);
        _player.SetMarqueeInt(VideoMarqueeOption.Timeout, 1500);
        _player.SetMarqueeString(VideoMarqueeOption.Text, MarqueeText(text));
    }

    /// <summary>
    /// <paramref name="text"/> as VLC's marquee needs it. VLC reads the text as a time format, and
    /// a bare % at the end ("Volume 75%") hangs its video thread, then the window waiting on it.
    /// </summary>
    public static string MarqueeText(string text) => text.Replace("%", "%%");
}
