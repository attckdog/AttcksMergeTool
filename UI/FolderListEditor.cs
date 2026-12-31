namespace AttcksMergeTool.UI;

/// <summary>A list of folders with Add and Remove buttons beside it. Delete removes the selected one too.</summary>
public sealed class FolderListEditor : UserControl
{
    private readonly ListBox _list = new() {
        Dock = DockStyle.Fill,
        IntegralHeight = false,
        HorizontalScrollbar = true,
        BorderStyle = BorderStyle.FixedSingle,
        BackColor = Theme.Field,
        ForeColor = Theme.Text
    };

    /// <summary>The least height that shows both buttons in full, for where room is short.</summary>
    public static int CompactHeight => 2 * (NewButton("Remove").GetPreferredSize(Size.Empty).Height + 4);

    public FolderListEditor() {
        Height = 120;
        Margin = new Padding(0, 4, 6, 4);

        Button add = NewButton("Add...");
        Button remove = NewButton("Remove");

        var tips = new Tips();
        Disposed += (_, _) => tips.Dispose();
        tips.SetToolTip(add, "Adds a folder to the list.");
        tips.SetToolTip(remove, "Takes the selected folder off the list. The folder itself is not touched. (Delete)");

        add.Click += (_, _) => Add();
        remove.Click += (_, _) => RemoveSelected();
        _list.KeyDown += (_, e) => {
            if (e.KeyCode == Keys.Delete) RemoveSelected();
        };

        var buttons = new FlowLayoutPanel {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(6, 0, 0, 0)
        };
        buttons.Controls.AddRange([add, remove]);

        Controls.Add(_list);
        Controls.Add(buttons);
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public IReadOnlyList<string> Folders {
        get => [.. _list.Items.Cast<string>()];
        set {
            _list.Items.Clear();
            foreach (string folder in value) _list.Items.Add(folder);
        }
    }

    private void Add() {
        using var dialog = new FolderBrowserDialog { UseDescriptionForTitle = true, Description = "Add a folder" };

        if (_list.SelectedItem is string selected && Directory.Exists(selected)) dialog.InitialDirectory = selected;
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;

        bool known = _list.Items.Cast<string>().Any(folder => string.Equals(folder, dialog.SelectedPath, StringComparison.OrdinalIgnoreCase));
        if (!known) _list.Items.Add(dialog.SelectedPath);
    }

    private void RemoveSelected() {
        int index = _list.SelectedIndex;
        if (index < 0) return;

        _list.Items.RemoveAt(index);
        if (_list.Items.Count > 0) _list.SelectedIndex = Math.Min(index, _list.Items.Count - 1);
    }

    private static Button NewButton(string caption) => new ThemeButton {
        Text = caption,
        AutoSize = true,
        Margin = new Padding(0, 0, 0, 4)
    };
}
