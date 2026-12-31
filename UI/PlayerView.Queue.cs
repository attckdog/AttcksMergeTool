using AttcksMergeTool.Models;
using AttcksMergeTool.Services;

namespace AttcksMergeTool.UI;

/// <summary>What plays next: the videos the library was showing when playing started, listed beside the picture.</summary>
public sealed partial class PlayerView
{
    private readonly PlayQueue _queue = new();

    private readonly ListView _lstQueue = new DoubleBufferedListView {
        Dock = DockStyle.Fill,
        View = View.Details,
        HeaderStyle = ColumnHeaderStyle.None,
        FullRowSelect = true,
        MultiSelect = false,
        HideSelection = false,
        BorderStyle = BorderStyle.None,
        OwnerDraw = true,
        ShowItemToolTips = true
    };

    private readonly Label _lblQueue = new() {
        Dock = DockStyle.Top,
        TextAlign = ContentAlignment.MiddleLeft,
        ForeColor = Theme.MutedText,
        AutoEllipsis = true,
        UseMnemonic = false,
        Text = "Pick a video in the library to play it."
    };

    /// <summary>The queued videos the library has, as listed.</summary>
    private List<PlayerItem> _queued = [];

    private PlayerItem? SelectedItem => _lstQueue.SelectedItems.Count > 0 ? _lstQueue.SelectedItems[0].Tag as PlayerItem : null;

    private Panel BuildQueuePanel() {
        _lstQueue.BackColor = Theme.Well;
        _lstQueue.ForeColor = Theme.Text;
        _lstQueue.Columns.Add("Name", 200);
        _lstQueue.Columns.Add("Length", TextRenderer.MeasureText("0:00:00", _lstQueue.Font).Width + LogicalToDeviceUnits(14), HorizontalAlignment.Right);
        _lstQueue.Resize += (_, _) => SizeQueueColumns();
        _lstQueue.DrawItem += (_, e) => Theme.DrawRow(e, inset: 4);
        _lstQueue.ItemActivate += (_, _) => {
            if (SelectedItem is { } item) Play(item);
        };

        _lblQueue.Height = Font.Height + LogicalToDeviceUnits(12);

        var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 4, 8, 8), BackColor = Theme.SidePanel };
        panel.Controls.Add(_lstQueue);
        panel.Controls.Add(_lblQueue);

        return panel;
    }

    private void SizeQueueColumns() =>
        _lstQueue.Columns[0].Width = Math.Max(60, _lstQueue.ClientSize.Width - _lstQueue.Columns[1].Width - 4);

    /// <summary>Queues <paramref name="videos"/> and plays <paramref name="start"/>, or one picked by the shuffle or from the top for null.</summary>
    /// <param name="title">What they were picked from.</param>
    /// <param name="playlist">The playlist they are from, or null.</param>
    public void PlayFrom(string title, IReadOnlyList<PlayerItem> videos, PlayerItem? start, Playlist? playlist) {
        _queue.Fill(title, videos.Select(item => item.VideoPath), playlist);
        LoadSettings();

        if (start is not null) {
            Play(start);
            return;
        }

        // From the top, not from after whatever played before.
        if (Settings.Shuffle) PlayRelative(1);
        else if (videos.FirstOrDefault(item => File.Exists(item.VideoPath)) is { } first) Play(first);
    }

    public void PlayRelative(int step) {
        string? next = _queue.Next(step, Settings.Shuffle, Settings.RepeatPlaylist, path => _library.Find(path) is not null && File.Exists(path));

        if (_library.Find(next) is { } item) {
            Play(item);
        } else if (step > 0) {
            StopPlayback();
        }
    }

    /// <summary>Takes up what changed in the library: another script for the video playing, or a playlist's new order.</summary>
    private void LibraryChanged() {
        if (_current is { } current && _library.Find(current.VideoPath) is { } now && !ReferenceEquals(now, current)) SetCurrent(now);

        _queue.Follow(Settings);
        FillQueue();
    }

    private void FillQueue() {
        List<PlayerItem> queued = [.. _queue.Videos.Select(_library.Find).OfType<PlayerItem>()];

        bool sameRows = queued.Count == _queued.Count && queued.Zip(_queued).All(pair => SamePath(pair.First, pair.Second));
        _queued = queued;

        if (_queue.Title.Length > 0) _lblQueue.Text = $"{_queue.Title} \u00B7 {queued.Count:N0} video{(queued.Count == 1 ? "" : "s")}";

        // Updated in place where it can be, which keeps the selection and the scroll position.
        _lstQueue.BeginUpdate();

        if (!sameRows) {
            _lstQueue.Items.Clear();
            _lstQueue.Items.AddRange([.. queued.Select(_ => new ListViewItem([string.Empty, string.Empty]) { UseItemStyleForSubItems = false })]);
        }

        for (int i = 0; i < queued.Count; i++) {
            PlayerItem item = queued[i];
            ListViewItem row = _lstQueue.Items[i];
            string length = _library.DetailsOf(item)?.DurationMs is { } ms ? Format(ms) : string.Empty;
            Color colour = _current is { } current && SamePath(item, current) ? Theme.Link : _library.IsFlagged(item) ? Theme.MissingValue : Theme.Text;

            row.Tag = item;
            if (row.Text != item.Name) row.Text = item.Name;
            if (row.ToolTipText != item.VideoPath) row.ToolTipText = item.VideoPath;
            if (row.SubItems[1].Text != length) row.SubItems[1].Text = length;
            if (row.SubItems[0].ForeColor != colour) row.SubItems[0].ForeColor = colour;
            if (row.SubItems[1].ForeColor != Theme.MutedText) row.SubItems[1].ForeColor = Theme.MutedText;
        }

        _lstQueue.EndUpdate();

        if (!sameRows) SizeQueueColumns();
    }

    private void ShowCurrentInQueue() {
        int row = _current is { } current ? _queued.FindIndex(item => SamePath(item, current)) : -1;
        if (row < 0) return;

        _lstQueue.SelectedItems.Clear();
        _lstQueue.Items[row].Selected = true;
        _lstQueue.Items[row].EnsureVisible();
    }
}
