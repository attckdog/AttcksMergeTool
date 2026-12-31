using AttcksMergeTool.Services;

namespace AttcksMergeTool.UI;

/// <summary>
/// The chapters and bookmarks of the video playing, from the video file and from its script: marked
/// on the seek bar and the script, listed in a menu, and stepped through with keys.
/// </summary>
public sealed partial class PlayerView
{
    /// <summary>How long after a jump the player may still report the time from before it.</summary>
    private const int JumpSettlesMs = 700;

    private readonly Button _btnChapters = NewButton("Chapters \u25BE");
    private readonly ContextMenuStrip _chapterMenu = new() { ShowItemToolTips = false };

    /// <summary>The chapters in the video file; the script's come with <see cref="_overview"/>.</summary>
    private IReadOnlyList<SceneMark> _videoMarks = [];
    private IReadOnlyList<SceneMark> _marks = [];

    private (int Ms, long Tick)? _jumped;
    private string _seekTip = string.Empty;

    private void WireChapters() {
        Theme.StyleMenu(_chapterMenu);
        _btnChapters.TabStop = false;
        _btnChapters.Visible = false;
        _btnChapters.Click += (_, _) => {
            FillChapterMenu();
            _chapterMenu.Show(_btnChapters, new Point(0, 0), ToolStripDropDownDirection.AboveRight);
        };
        _toolTip.SetToolTip(_btnChapters, "Jump to a chapter or bookmark. (Shift+N and Shift+P go to the next and previous one)");

        _seek.MouseMove += (_, e) => NameChapterUnder(e.X);
        _seek.MouseLeave += (_, _) => HideSeekTip();
    }

    /// <summary>Reads the chapters of the video just started.</summary>
    private async void ReadVideoChapters(PlayerItem item) {
        _videoMarks = [];
        _jumped = null;
        ShowMarks();

        IReadOnlyList<SceneMark> marks = await _library.ReadChaptersAsync(item);
        if (IsDisposed || _current is not { } current || !SamePath(current, item)) return;

        _videoMarks = marks;
        FitScriptToVideo();
    }

    /// <summary>Works out the marks to show, from what has been read so far.</summary>
    private void ShowMarks() {
        long length = Math.Max(0, _player.Length);
        _marks = SceneMarks.Combine(_videoMarks, _overview?.Marks ?? [], length);

        _seek.Ticks = length > 0 ? [.. _marks.Select(mark => (int)((long)mark.StartMs * SeekScale / length))] : [];
        _btnChapters.Visible = _marks.Count > 0;
        HideSeekTip();
        UpdateChapterButton();
    }

    /// <summary>The time to step from: where the last jump went, until the player has caught up with it.</summary>
    private long ChapterTime => _jumped is { } jump && Environment.TickCount64 - jump.Tick < JumpSettlesMs ? jump.Ms : Math.Max(0, _player.Time);

    private void UpdateChapterButton() {
        if (_marks.Count == 0) return;

        int current = SceneMarks.At(_marks, ChapterTime);
        string text = $"Chapters {(current < 0 ? "-" : current + 1)}/{_marks.Count} \u25BE";
        if (_btnChapters.Text != text) _btnChapters.Text = text;
    }

    private void FillChapterMenu() {
        _chapterMenu.Items.Clear();
        int current = SceneMarks.At(_marks, ChapterTime);

        for (int i = 0; i < _marks.Count; i++) {
            SceneMark mark = _marks[i];
            var entry = new ToolStripMenuItem($"{Format(mark.StartMs)}  {ScriptPicker.Escaped(mark.Name)}") { Checked = i == current };
            entry.Click += (_, _) => JumpTo(mark);
            _chapterMenu.Items.Add(entry);
        }
    }

    private void GoToChapter(bool forward) {
        if (_marks.Count == 0) {
            ShowMessage("This video has no chapters");
            return;
        }

        long now = ChapterTime;

        if (forward) {
            if (SceneMarks.Next(_marks, now) is { } next) JumpTo(next);
            else ShowMessage("No more chapters");
        } else if (SceneMarks.Previous(_marks, now) is { } previous) {
            JumpTo(previous);
        } else {
            JumpTo(new SceneMark("Start", 0));
        }
    }

    private void JumpTo(SceneMark mark) {
        if (_player.Media is null || !_player.IsSeekable) return;

        SeekTo(mark.StartMs);
        _jumped = (mark.StartMs, Environment.TickCount64);
        ShowMessage(mark.Name);
    }

    /// <summary>Names the chapter under the pointer on the seek bar.</summary>
    private void NameChapterUnder(int x) {
        if (_marks.Count == 0 || _player.Length <= 0) return;

        // A few pixels early counts, as the marks are thin.
        long ms = Math.Clamp(_seek.ValueAt(x + LogicalToDeviceUnits(3)), 0, SeekScale) * _player.Length / SeekScale;
        int index = SceneMarks.At(_marks, ms);
        string tip = index < 0 ? string.Empty : $"{Format(_marks[index].StartMs)}  {_marks[index].Name}";
        if (tip == _seekTip) return;

        _seekTip = tip;
        if (tip.Length == 0) _toolTip.Hide(_seek);
        else _toolTip.Show(tip, _seek, x, -LogicalToDeviceUnits(26));
    }

    private void HideSeekTip() {
        if (_seekTip.Length == 0) return;

        _seekTip = string.Empty;
        _toolTip.Hide(_seek);
    }
}
