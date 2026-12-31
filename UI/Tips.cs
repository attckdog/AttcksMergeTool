using System.Text;

namespace AttcksMergeTool.UI;

/// <summary>
/// The app's tooltips. Windows shows a long one as a single line across the screen, so these are
/// wrapped, and stay up long enough to be read.
/// </summary>
public sealed class Tips : ToolTip
{
    private const int LineLength = 72;

    public Tips() {
        AutoPopDelay = 20000;
        InitialDelay = 500;
        ReshowDelay = 200;
    }

    public new void SetToolTip(Control control, string? text) => Set(control, text is null ? null : Wrap(text));

    private void Set(Control control, string? text) {
        base.SetToolTip(control, text);

        // What a control is made of covers it. Its buttons speak for themselves.
        if (control is not UserControl) return;
        foreach (Control part in control.Controls) {
            if (part is ListBox or TextBoxBase or Label) base.SetToolTip(part, text);
        }
    }

    /// <summary>Gives a tooltip to the parts of a control, such as the rows of a list, by where the pointer is.</summary>
    public void SetToolTip(Control control, Func<Point, string?> textAt) {
        string? shown = null;

        control.MouseMove += (_, e) => {
            string? text = textAt(e.Location);
            if (text == shown) return;

            shown = text;
            SetToolTip(control, text);
        };
    }

    /// <summary>In every grid under <paramref name="root"/>, gives a row's caption the tooltip of the input beside it.</summary>
    public void CoverCaptions(Control root) {
        foreach (Control child in root.Controls) CoverCaptions(child);
        if (root is not TableLayoutPanel grid) return;

        foreach (Label caption in grid.Controls.OfType<Label>()) {
            TableLayoutPanelCellPosition cell = grid.GetCellPosition(caption);
            Control? input = grid.Controls.Cast<Control>().FirstOrDefault(control => grid.GetCellPosition(control) == new TableLayoutPanelCellPosition(cell.Column + 1, cell.Row));

            // An input with a button beside it sits in a row of its own.
            if (input is FlowLayoutPanel { Controls.Count: > 0 } row) input = row.Controls[0];
            if (cell.Column == 0 && input is not null && GetToolTip(caption) is null or "" && GetToolTip(input) is { Length: > 0 } text) base.SetToolTip(caption, text);
        }
    }

    public static string Wrap(string text) {
        var wrapped = new StringBuilder();

        foreach (string line in text.ReplaceLineEndings("\n").Split('\n')) {
            if (wrapped.Length > 0) wrapped.Append(Environment.NewLine);
            int length = 0;

            foreach (string word in line.Split(' ')) {
                if (length > 0 && length + 1 + word.Length > LineLength) {
                    wrapped.Append(Environment.NewLine);
                    length = 0;
                } else if (length > 0) {
                    wrapped.Append(' ');
                    length++;
                }

                wrapped.Append(word);
                length += word.Length;
            }
        }

        return wrapped.ToString();
    }
}
