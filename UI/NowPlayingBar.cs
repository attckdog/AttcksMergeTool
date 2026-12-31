namespace AttcksMergeTool.UI;

/// <summary>What is playing, along the bottom of the other views, with the few controls wanted there.</summary>
internal sealed class NowPlayingBar : TableLayoutPanel
{
    private readonly Button _btnPrevious = NewButton("Prev");
    private readonly Button _btnPlay = NewButton("Pause");
    private readonly Button _btnStop = NewButton("Stop");
    private readonly Button _btnNext = NewButton("Next");
    private readonly Button _btnOpen = NewButton("Show Player");
    private readonly Tips _toolTip = new();
    private readonly Label _lblTime = new() { AutoSize = true, Font = Theme.LogFont, Anchor = AnchorStyles.Left, Margin = new Padding(8, 0, 8, 0) };

    private readonly Label _lblName = new() {
        AutoEllipsis = true,
        UseMnemonic = false,
        TextAlign = ContentAlignment.MiddleLeft,
        Anchor = AnchorStyles.Left | AnchorStyles.Right,
        Cursor = Cursors.Hand
    };

    public NowPlayingBar() {
        Dock = DockStyle.Bottom;
        AutoSize = true;
        ColumnCount = 7;
        BackColor = Theme.Toolbar;
        Padding = new Padding(8, 6, 8, 6);
        Visible = false;

        for (int i = 0; i < ColumnCount; i++) ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        ColumnStyles[5] = new ColumnStyle(SizeType.Percent, 100);

        _btnPlay.BackColor = Theme.PrimaryAction;
        _lblName.Height = Font.Height + 6;
        Controls.AddRange([_btnPrevious, _btnPlay, _btnStop, _btnNext, _lblTime, _lblName, _btnOpen]);

        _toolTip.SetToolTip(_btnPrevious, "Plays the previous video.");
        _toolTip.SetToolTip(_btnPlay, "Play or pause.");
        _toolTip.SetToolTip(_btnStop, "Stops the video.");
        _toolTip.SetToolTip(_btnNext, "Plays the next video.");
        _toolTip.SetToolTip(_btnOpen, "Goes to the player. (Ctrl+2)");
        _toolTip.SetToolTip(_lblName, "Goes to the player. (Ctrl+2)");

        _btnPrevious.Click += (_, _) => Pressed?.Invoke(PlayerCommand.Previous);
        _btnPlay.Click += (_, _) => Pressed?.Invoke(PlayerCommand.PlayPause);
        _btnStop.Click += (_, _) => Pressed?.Invoke(PlayerCommand.Stop);
        _btnNext.Click += (_, _) => Pressed?.Invoke(PlayerCommand.Next);
        _btnOpen.Click += (_, _) => OpenRequested?.Invoke();
        _lblName.Click += (_, _) => OpenRequested?.Invoke();
    }

    public event Action<PlayerCommand>? Pressed;

    public event Action? OpenRequested;

    public void Show(string name, string time, bool playing) {
        if (_lblName.Text != name) _lblName.Text = name;
        if (_lblTime.Text != time) _lblTime.Text = time;
        string play = playing ? "Pause" : "Play";
        if (_btnPlay.Text != play) _btnPlay.Text = play;
    }

    protected override void Dispose(bool disposing) {
        if (disposing) _toolTip.Dispose();
        base.Dispose(disposing);
    }

    private static Button NewButton(string caption) => new ThemeButton {
        Text = caption,
        AutoSize = true,
        TabStop = false,
        Anchor = AnchorStyles.Left,
        Margin = new Padding(3, 0, 3, 0)
    };
}
