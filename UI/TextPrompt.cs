namespace AttcksMergeTool.UI;

/// <summary>Asks for one line of text, such as a playlist's name.</summary>
internal static class TextPrompt
{
    /// <summary>What was entered, or null if cancelled.</summary>
    public static string? Ask(Control owner, string title, string label, string text) {
        using var dialog = new Form {
            Text = title,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(12),
            BackColor = Theme.Window,
            ForeColor = Theme.Text
        };

        var input = new TextBox {
            Text = text,
            Width = owner.LogicalToDeviceUnits(320),
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.Field,
            ForeColor = Theme.Text,
            Margin = new Padding(0, 4, 0, 10)
        };

        var ok = new ThemeButton { Text = "OK", AutoSize = true, DialogResult = DialogResult.OK, BackColor = Theme.PrimaryAction };
        var cancel = new ThemeButton { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };

        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Margin = new Padding(0) };
        buttons.Controls.AddRange([cancel, ok]);

        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
        layout.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(0) });
        layout.Controls.Add(input);
        layout.Controls.Add(buttons);

        dialog.Controls.Add(layout);
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;
        dialog.Shown += (_, _) => {
            input.Focus();
            input.SelectAll();
        };

        return dialog.ShowDialog(owner) == DialogResult.OK ? input.Text : null;
    }

    /// <summary>
    /// Asks for a name that is not blank and not <paramref name="taken"/>, again until it gets one.
    /// Null if cancelled.
    /// </summary>
    public static string? AskName(Control owner, string title, string label, string current, Func<string, bool> taken) {
        string text = current;

        while (true) {
            if (Ask(owner, title, label, text) is not { } entered) return null;

            text = entered.Trim();
            if (text.Length == 0) continue;
            if (!taken(text)) return text;

            MessageBox.Show(owner, $"There is already one called {text}.", title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
}
