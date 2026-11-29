using System.Windows;
using System.Windows.Controls;

namespace Mavyex.UI;

/// <summary>Small building blocks of the settings dialogs (rows of fixed-width columns, text boxes bound to dialog
/// state, an editable list of rows). Dialog state is plain objects: every box writes straight into it, so adding /
/// removing a row simply rebuilds the dialog from that state.</summary>
internal static class Forms
{
    public const double DeleteColumn = 28;

    public static GridLength Px(double w) => new(w);
    public static readonly GridLength Star = new(1, GridUnitType.Star);

    /// <summary>One line of cells in columns of the given widths (vertically centred).</summary>
    public static Grid Row(params (UIElement El, GridLength W)[] cells)
    {
        var g = new Grid();
        for (int i = 0; i < cells.Length; i++)
        {
            if (cells[i].El is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Center;
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = cells[i].W });
            Grid.SetColumn(cells[i].El, i);
            g.Children.Add(cells[i].El);
        }
        return g;
    }

    /// <summary>Gives a text box the form look and writes every change through <paramref name="set"/>.</summary>
    public static TextBox Bind(TextBox tb, Action<string> set, string hint)
    {
        tb.Height = 28;
        tb.Margin = new Thickness(0, 2, 6, 4);
        tb.Tag = hint;
        tb.TextChanged += (_, _) => set(tb.Text);
        return tb;
    }

    public static TextBox Box(string text, Action<string> set, string hint) => Bind(new TextBox { Text = text }, set, hint);

    /// <summary>The small "+ Add …" button under a list.</summary>
    public static Button AddButton(string text, Action click)
    {
        var b = new Button { Content = text, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        b.Click += (_, _) => click();
        return b;
    }
}

/// <summary>An editable list of rows: a header, one row per item with a ✕ (remove) button, a scroll area and an
/// "+ Add" button. Adding / removing changes <see cref="Items"/> and calls <see cref="Rebuild"/>; the row that was just
/// added gets the focus (its first cell) through <see cref="FocusIndex"/>.</summary>
internal sealed class EditableList<T>
{
    public required List<T> Items { get; init; }
    /// <summary>Column titles and widths (without the ✕ column, which is appended).</summary>
    public required (string Title, GridLength Width)[] Columns { get; init; }
    /// <summary>The cells of one item, in column order; the first one receives the focus of a new row.</summary>
    public required Func<T, UIElement[]> Cells { get; init; }
    public required Func<T> Create { get; init; }
    public required string AddText { get; init; }
    public required string RemoveTip { get; init; }
    public required Action Rebuild { get; init; }
    public required Func<string, TextBlock> Header { get; init; }
    public double MaxHeight { get; init; } = 260;
    /// <summary>Index of the row to focus after the rebuild (-1 = none); stored in the dialog state by the caller.</summary>
    public required Func<int> GetFocus { get; init; }
    public required Action<int> SetFocus { get; init; }

    /// <summary>Adds the list to <paramref name="stack"/>; returns the control to focus (a row just added), or null.</summary>
    public UIElement? AddTo(StackPanel stack)
    {
        var rows = new StackPanel();
        if (Items.Count > 0)
            rows.Children.Add(Forms.Row([.. Columns.Select(c => ((UIElement)Header(c.Title), c.Width)), (new FrameworkElement(), Forms.Px(Forms.DeleteColumn))]));
        UIElement? focus = null;
        int focusIndex = GetFocus();
        for (int i = 0; i < Items.Count; i++)
        {
            var item = Items[i];
            var cells = Cells(item);
            var del = new IconBtn(Paint.Ico.Close, RemoveTip) { Margin = new Thickness(0, 2, 0, 4) };
            del.Click += () =>
            {
                Items.Remove(item);
                SetFocus(-1);
                Rebuild();
            };
            rows.Children.Add(Forms.Row([.. cells.Select((c, k) => (c, Columns[k].Width)), (del, Forms.Px(Forms.DeleteColumn))]));
            if (i == focusIndex && cells.Length > 0) focus = cells[0];
        }
        SetFocus(-1);
        stack.Children.Add(new ScrollViewer { Content = rows, MaxHeight = MaxHeight, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        stack.Children.Add(Forms.AddButton(AddText, () =>
        {
            Items.Add(Create());
            SetFocus(Items.Count - 1);
            Rebuild();
        }));
        return focus;
    }
}
