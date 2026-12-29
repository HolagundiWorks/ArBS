using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using ArBS.Core;

namespace ArBS;

/// <summary>A dialog of labelled fields. Each Add method returns a reader for the value.</summary>
public class Form : Window
{
    public static ImageSource AppIcon => System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/ArBS;component/Brand/arbs.ico"));

    private readonly StackPanel _fields = new() { Margin = new Thickness(18, 14, 18, 4) };
    private readonly TextBlock _error = new() { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(18, 0, 18, 6) };

    /// <summary>Returns an error message, or null after applying the values.</summary>
    public Func<string?> Apply { get; set; } = () => null;

    public Button Ok { get; }

    public Form(string title, double width = 560)
    {
        Icon = AppIcon;
        Title = title;
        Width = width;
        SizeToContent = SizeToContent.Height;
        MaxHeight = SystemParameters.WorkArea.Height - 40;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        if (Application.Current.MainWindow is { IsLoaded: true } main) Owner = main;

        FontFamily = (FontFamily)Application.Current.FindResource("AppFont");
        FontSize = 13;
        Background = Brushes.White;
        Ok = new Button { Content = "Save", IsDefault = true, MinWidth = 90, Style = (Style)Application.Current.FindResource("Primary") };
        Ok.Click += (_, _) =>
        {
            var error = Apply();
            if (error is null) DialogResult = true;
            else _error.Text = error;
        };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(18, 4, 18, 14) };
        buttons.Children.Add(cancel);
        buttons.Children.Add(Ok);

        var root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        DockPanel.SetDock(_error, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(_error);
        root.Children.Add(new ScrollViewer { Content = _fields, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
    }

    /// <summary>Something above the fields, such as the logo.</summary>
    public void Head(UIElement element) => _fields.Children.Insert(0, element);

    public T Add<T>(string label, T control) where T : UIElement
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 8, 0), TextWrapping = TextWrapping.Wrap };
        Grid.SetColumn(control, 1);
        System.Windows.Automation.AutomationProperties.SetName(control, label);
        row.Children.Add(text);
        row.Children.Add(control);
        _fields.Children.Add(row);
        return control;
    }

    public void Note(string text) =>
        _fields.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 0, 0, 8) });

    public TextBox Text(string label, string value, int lines = 1) => Add(label, new TextBox
    {
        Text = value,
        AcceptsReturn = lines > 1,
        TextWrapping = lines > 1 ? TextWrapping.Wrap : TextWrapping.NoWrap,
        Height = lines > 1 ? lines * 19 + 8 : double.NaN,
        VerticalScrollBarVisibility = lines > 1 ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden,
    });

    public Func<decimal?> Number(string label, decimal value)
    {
        var box = Text(label, value == 0 ? "" : value.ToString("0.##", CultureInfo.InvariantCulture));
        return () => Parse(box.Text);
    }

    /// <summary>Blank is zero; anything that is not a number of zero or more is null.</summary>
    public static decimal? Parse(string s)
    {
        s = s.Replace(",", "").Replace("₹", "").Trim();
        if (s.Length == 0) return 0;
        return decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) && v >= 0 && v <= ArBS.Core.Billing.MaxAmount ? v : null;
    }

    /// <summary>The text boxes already added under these labels.</summary>
    public TextBox[] Boxes(params string[] labels) => labels.Select(label => _fields.Children.OfType<Grid>()
        .SelectMany(g => g.Children.OfType<TextBox>())
        .First(b => System.Windows.Automation.AutomationProperties.GetName(b) == label)).ToArray();

    public DatePicker Date(string label, DateTime value) => Add(label, new DatePicker { SelectedDate = value.Date });

    public CheckBox Check(string label, bool value) => Add(label, new CheckBox { IsChecked = value, Margin = new Thickness(0, 4, 0, 0) });

    public ComboBox Choice<T>(string label, IEnumerable<T> items, T? selected, Func<T, string> show) where T : class
    {
        var box = new ComboBox();
        foreach (var item in items)
        {
            var entry = new ComboBoxItem { Content = show(item), Tag = item };
            box.Items.Add(entry);
            if (Equals(item, selected)) box.SelectedItem = entry;
        }
        return Add(label, box);
    }

    public static T? Picked<T>(ComboBox box) where T : class => (box.SelectedItem as ComboBoxItem)?.Tag as T;

    public ComboBox Pick(string label, IEnumerable<string> items, string selected) => Choice(label, items, selected, s => s);

    public ComboBox State(string label, string code) =>
        Choice(label, States.All.Select(s => s.Code), code, c => $"{c} {States.Name(c)}");
}

/// <summary>A searchable table of records with action buttons above it.</summary>
public class ListView<T> : DockPanel where T : class
{
    private record Row(T Item, string[] Cells);

    private readonly DataGrid _grid = new()
    {
        AutoGenerateColumns = false, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Single,
        HeadersVisibility = DataGridHeadersVisibility.Column, GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
        HorizontalGridLinesBrush = new SolidColorBrush(Color.FromRgb(0xE0, 0xE0, 0xE0)), RowHeight = 28, Background = Brushes.White,
        BorderBrush = new SolidColorBrush(Color.FromRgb(0xC6, 0xC6, 0xC6)),
    };
    private readonly DockPanel _bar = new() { Margin = new Thickness(0, 0, 0, 8), LastChildFill = false };
    private readonly StackPanel _top = new() { Orientation = Orientation.Horizontal };
    private readonly TextBox _search = new() { Width = 220, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly List<(string Text, Action Run)> _actions = [];
    private readonly Func<IEnumerable<T>> _source;
    private readonly Func<T, string[]> _cells;
    private Func<T, bool>? _keep;
    private Action<List<T>>? _shown;

    /// <summary>A second row of the page's own filters above the table.</summary>
    public ListView<T> Filtering(Func<T, bool> keep, Action<List<T>> shown, UIElement row)
    {
        (_keep, _shown) = (keep, shown);
        SetDock(row, Dock.Top);
        Children.Insert(1, row);
        Refresh();
        return this;
    }

    public T? Selected => (_grid.SelectedItem as Row)?.Item;

    /// <summary>A header starting with "&gt;" is right aligned.</summary>
    public ListView(string[] headers, Func<IEnumerable<T>> source, Func<T, string[]> cells)
    {
        _source = source;
        _cells = cells;
        for (var i = 0; i < headers.Length; i++)
        {
            var right = headers[i].StartsWith('>');
            var column = new DataGridTextColumn
            {
                Header = headers[i].TrimStart('>'),
                Binding = new Binding($"Cells[{i}]"),
                Width = new DataGridLength(1, DataGridLengthUnitType.Auto),
                MaxWidth = 340,
            };
            var style = new Style(typeof(TextBlock));
            style.Setters.Add(new Setter(MarginProperty, new Thickness(8, 0, 8, 0)));
            style.Setters.Add(new Setter(VerticalAlignmentProperty, VerticalAlignment.Center));
            style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
            if (right) style.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));
            column.ElementStyle = style;
            _grid.Columns.Add(column);
        }
        System.Windows.Automation.AutomationProperties.SetName(_search, "Search");
        var find = new TextBlock { Text = "Search", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        SetDock(find, Dock.Left);
        SetDock(_search, Dock.Left);
        SetDock(_top, Dock.Right);
        _bar.Children.Add(find);
        _bar.Children.Add(_search);
        _bar.Children.Add(_top);
        // Right-click selects the row and offers its actions.
        _grid.PreviewMouseRightButtonDown += (_, e) =>
        {
            for (var at = e.OriginalSource as DependencyObject; at != null; at = VisualTreeHelper.GetParent(at))
                if (at is DataGridRow row) { row.IsSelected = true; break; }
        };
        _search.TextChanged += (_, _) => Refresh();
        SetDock(_bar, Dock.Top);
        Children.Add(_bar);
        Children.Add(_grid);
        Refresh();
    }

    public ListView<T> Button(string text, Action action)
    {
        _actions.Add((text, () => { action(); Refresh(); }));
        Arrange();
        return this;
    }

    private static bool Destroys(string text) => text.StartsWith("Delete") || text == "Cancel invoice";

    /// <summary>
    /// Page actions sit top right, at most three with the main one last; the rest are under More.
    /// Commands that delete are red and always under More.
    /// </summary>
    private void Arrange()
    {
        _top.Children.Clear();
        var safe = _actions.Where(a => !Destroys(a.Text)).ToList();
        var shown = safe.Skip(1).Take(2).Append(safe.Count > 0 ? safe[0] : default).Where(a => a.Text != null).ToList();
        var more = _actions.Where(a => !shown.Contains(a)).OrderBy(a => Destroys(a.Text)).ToList();

        MenuItem Item((string Text, Action Run) a)
        {
            var item = new MenuItem { Header = a.Text };
            if (Destroys(a.Text)) item.Foreground = new SolidColorBrush(Color.FromRgb(0xDA, 0x1E, 0x28));
            item.Click += (_, _) => a.Run();
            return item;
        }
        if (more.Count > 0)
        {
            var menu = new ContextMenu();
            foreach (var a in more) menu.Items.Add(Item(a));
            var button = new Button { Content = "More actions", Margin = new Thickness(0, 0, 8, 0) };
            button.Click += (_, _) =>
            {
                menu.PlacementTarget = button;
                menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                menu.IsOpen = true;
            };
            _top.Children.Add(button);
        }
        foreach (var a in shown)
        {
            var main = a == safe[0];
            var button = new Button { Content = a.Text, Margin = new Thickness(0, 0, main ? 0 : 8, 0) };
            if (main) button.Style = (Style)Application.Current.FindResource("Primary");
            button.Click += (_, _) => a.Run();
            _top.Children.Add(button);
        }
        var context = new ContextMenu();
        foreach (var a in _actions.OrderBy(a => Destroys(a.Text))) context.Items.Add(Item(a));
        _grid.ContextMenu = context;
    }

    public ListView<T> ButtonOn(string text, Action<T> action) => Button(text, () =>
    {
        if (Selected is { } item) action(item);
        else MessageBox.Show("Select a row first.", "ArBS");
    });

    public ListView<T> OnOpen(Action<T> action)
    {
        _grid.MouseDoubleClick += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left && Selected is { } item) { action(item); Refresh(); }
        };
        return this;
    }

    public void Refresh()
    {
        var selected = Selected;
        var find = _search.Text.Trim();
        var rows = _source().Where(x => _keep?.Invoke(x) != false).Select(x => new Row(x, _cells(x)))
            .Where(r => find.Length == 0 || r.Cells.Any(c => c.Contains(find, StringComparison.CurrentCultureIgnoreCase)))
            .ToList();
        _grid.ItemsSource = rows;
        _grid.SelectedItem = rows.FirstOrDefault(r => ReferenceEquals(r.Item, selected));
        _shown?.Invoke(rows.Select(r => r.Item).ToList());
    }
}

/// <summary>Renders the document markup of <see cref="ArBS.Core.Documents"/> and prints it.</summary>
public static class Printing
{
    /// <summary>Where letterhead pictures are kept.</summary>
    public static string ImageFolder { get; set; } = "";

    public static FlowDocument Render(string markup)
    {
        var imageFolder = ImageFolder;
        var doc = new FlowDocument
        {
            FontFamily = (FontFamily)Application.Current.FindResource("AppFont"), FontSize = 12.5, PageWidth = 794, PageHeight = 1123,
            PagePadding = new Thickness(Left(markup), 36, Right(markup), Footer.Read(markup).Height), ColumnWidth = 794, TextAlignment = TextAlignment.Left,
            Background = Brushes.White, Foreground = (Brush)Application.Current.FindResource("Text"),
        };
        var rule = (Brush)Application.Current.FindResource("Border");
        // The accent colours the name (darkened if too faint to read), the rules and a pale fill behind table headings.
        var stated = markup.Replace("\r", "").Split('\n').FirstOrDefault(l => l.StartsWith("@colour ") && LetterDesign.IsColour(l[8..]))?[8..];
        var accent = stated is null ? (Color?)null : Theme.Parse(stated);
        var shade = accent is { } a ? new SolidColorBrush(Theme.Mix(a, Colors.White, 0.86)) : (Brush)Application.Current.FindResource("Layer");
        // The width of the text, narrower beside a side band.
        var width = 794.0 - Left(markup) - Right(markup);
        var plain = markup.Contains("\n@template ") || markup.StartsWith("@template ");
        TableCell? column = null;
        double[] widths = [1];
        var grid = false;
        Table? table = null;
        var newPage = false;
        var align = TextAlignment.Center;
        var ink = accent is { } name ? new SolidColorBrush(Theme.Readable(name)) : (Brush)Application.Current.FindResource("Text");
        var stroke = accent is { } own ? new SolidColorBrush(own) : rule;
        // The text column beside a logo, while one is open.
        TableCell? beside = null;

        Paragraph Para(string text, TextAlignment align = TextAlignment.Left, double size = 14, bool bold = false, double below = 4)
        {
            var p = new Paragraph(new Run(text)) { TextAlignment = align, FontSize = size == 14 ? 12.5 : size, Margin = new Thickness(0, 0, 0, below) };
            if (bold) p.FontWeight = FontWeights.Bold;
            return p;
        }

        // A picture follows the alignment of the text around it.
        void Placed(Block block)
        {
            if (block is BlockUIContainer { Child: Image picture } && align != TextAlignment.Center)
                picture.HorizontalAlignment = align == TextAlignment.Right ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            Add(block);
        }

        void Add(Block block)
        {
            if (newPage) { block.BreakPageBefore = true; newPage = false; }
            if (beside != null) beside.Blocks.Add(block);
            else doc.Blocks.Add(block);
        }

        foreach (var line in markup.Replace("\r", "").TrimEnd('\n').Split('\n'))
        {
            if (line.StartsWith('|'))
            {
                if (table is null)
                {
                    table = new Table { CellSpacing = 0, Margin = new Thickness(0, 2, 0, 8) };
                    if (grid && !plain) { table.BorderBrush = rule; table.BorderThickness = new Thickness(0.7, 0.7, 0, 0); }
                    if (widths.Length > 4) table.FontSize = 12;
                    foreach (var w in widths) table.Columns.Add(new TableColumn { Width = new GridLength(w, GridUnitType.Star) });
                    table.RowGroups.Add(new TableRowGroup());
                    Add(table);
                }
                var bold = line.StartsWith("|!");
                var cells = line[(bold ? 2 : 1)..].TrimEnd().TrimEnd('|').Split('|');
                var row = new TableRow();
                for (var i = 0; i < cells.Length; i++)
                {
                    var text = cells[i].Trim();
                    // Amounts and tax columns line up on the right.
                    var number = i > 0 && (decimal.TryParse(text, NumberStyles.Number, Money.India, out _)
                        || text.EndsWith("(₹)") || (bold && text.EndsWith('%')));
                    var para = Para(text, number ? TextAlignment.Right : TextAlignment.Left, bold: bold, below: 0);
                    para.ClearValue(TextElement.FontSizeProperty);
                    row.Cells.Add(new TableCell(para)
                    {
                        Padding = plain ? new Thickness(4, 3, 4, 3) : new Thickness(4, 2, 4, 2),
                        Background = bold && !plain ? shade : null,
                        BorderThickness = plain
                            ? new Thickness(0, bold ? 1.2 : 0, 0, bold ? 1.2 : 0.7)
                            : new Thickness(0, 0, grid ? 0.7 : 0, 0.7),
                        // Heading rows are underlined in the accent, like a drawing's title block.
                        BorderBrush = bold ? stroke : rule,
                    });
                }
                table.RowGroups[0].Rows.Add(row);
                continue;
            }
            if (table != null) { table = null; grid = false; }
            if (line == "@grid") grid = true;
            else if (line is "@pagebreak" or "@newcopy") newPage = true;
            else if (line.StartsWith("@foot") || line.StartsWith("@watermark ") || line == "@pagenumbers") { }
            else if (line.StartsWith("@colour ") || line.StartsWith("@template ") || line.StartsWith("@band")) { }
            else if (line == "@split" && beside is null)
            {
                var split = new Table { CellSpacing = 0, Margin = new Thickness(0, 0, 0, 2) };
                split.Columns.Add(new TableColumn { Width = new GridLength(width / 2) });
                split.Columns.Add(new TableColumn { Width = new GridLength(width / 2) });
                var cells = new TableRow();
                beside = new TableCell();
                column = new TableCell();
                cells.Cells.Add(beside);
                cells.Cells.Add(column);
                split.RowGroups.Add(new TableRowGroup());
                split.RowGroups[0].Rows.Add(cells);
                Block whole = split;
                var left = beside;
                beside = null;
                Add(whole);
                beside = left;
            }
            else if (line == "@column" && column != null) beside = column;
            else if (line == "@endsplit") (beside, column) = (null, null);
            else if (line.StartsWith("@align "))
                align = line[7..] switch { "Left" => TextAlignment.Left, "Right" => TextAlignment.Right, _ => TextAlignment.Center };
            else if (line.StartsWith("@side ") && line.Split(' ', 4) is [_, var where, var tall, var file] && beside is null)
                beside = Beside(Add, where == "Right", tall, file, imageFolder, width);
            else if (line == "@endside") beside = null;
            else if (line.StartsWith("@cols "))
            {
                // A typed letter may hold such a line by chance; ignore it unless it is all numbers.
                var parts = line[6..].Split(',').Select(s => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var w) && w is > 0 and < 1000 ? w : 0).ToArray();
                if (parts.All(w => w > 0)) widths = parts;
            }
            else if (line.StartsWith("@space ") && int.TryParse(line[7..], out var mm))
                Add(new BlockUIContainer(new Border { Height = Math.Clamp(mm, 0, 120) * 96 / 25.4 }) { Margin = new Thickness(0) });
            else if (line.StartsWith("@qr ") && line.Split(' ', 3) is [_, var side, var content] && int.TryParse(side, out var qrMm))
            {
                // Beside the payment details where they are the text just above, to spare the height.
                if (doc.Blocks.LastBlock is Paragraph note && beside is null && !newPage) BesideQr(doc, note, content, qrMm, width);
                else AddQr(Add, content, qrMm);
            }
            else if (line.StartsWith("@image "))
                AddImage(Placed, line[7..], imageFolder);
            else if (line.StartsWith("## "))
            {
                var heading = Para(line[3..], size: 13.5, bold: true, below: 4);
                heading.Foreground = ink;
                Add(heading);
            }
            else if (line.StartsWith("# "))
            {
                var title = Para(line[2..], align, plain ? 24 : 22, true, 2);
                title.Foreground = ink;
                Add(title);
            }
            else if (line.StartsWith("^ ")) Add(Para(line[2..], align, 12, below: 0));
            else if (line.StartsWith("> ")) Add(Para(line[2..], TextAlignment.Right));
            else if (line == "---") Add(new BlockUIContainer(new Border { Height = 1.2, Background = stroke }) { Margin = new Thickness(0, 6, 0, 8) });
            else Add(Para(line));
        }
        return doc;
    }

    private static System.Windows.Media.Imaging.BitmapImage? Picture(string path)
    {
        if (!System.IO.File.Exists(path)) return null;
        var bitmap = new System.Windows.Media.Imaging.BitmapImage();
        // A damaged or misnamed picture is left out; the document must still open.
        try
        {
            bitmap.BeginInit();
            bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(System.IO.Path.GetFullPath(path));
            bitmap.EndInit();
        }
        catch (Exception ex) when (ex is NotSupportedException or System.IO.IOException or System.IO.FileFormatException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return null; }
        return bitmap;
    }

    private static void AddImage(Action<Block> add, string spec, string folder)
    {
        var parts = spec.Split(' ', 2);
        if (parts.Length != 2 || !int.TryParse(parts[0], out var mm)) return;
        if (Picture(System.IO.Path.Combine(folder, System.IO.Path.GetFileName(parts[1]))) is not { } bitmap) return;
        add(new BlockUIContainer(new Image { Source = bitmap, Height = Math.Clamp(mm, 10, 120) * 96 / 25.4, Stretch = Stretch.Uniform })
            { Margin = new Thickness(0, 0, 0, 8) });
    }


    private static void AddQr(Action<Block> add, string content, int mm)
    {
        if (QrShape(content, out var size) is not { } shape) return;
        // A white margin of four modules, which readers need.
        var drawing = new DrawingGroup();
        drawing.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(-4, -4, size + 8, size + 8))));
        drawing.Children.Add(new GeometryDrawing(Brushes.Black, null, shape));
        var side = Math.Clamp(mm, 20, 60) * 96 / 25.4;
        add(new BlockUIContainer(new Image { Source = new DrawingImage(drawing), Width = side, Height = side, HorizontalAlignment = HorizontalAlignment.Left })
            { Margin = new Thickness(0, 4, 0, 0) });
    }

    private static bool Banded(string markup) => markup.Contains("\n@band ") || markup.StartsWith("@band ");
    private static double Left(string markup) => Banded(markup) ? 216 : 56;
    private static double Right(string markup) => Banded(markup) ? 44 : 56;

    /// <summary>Puts a payment code to the right of the payment details, to keep a bill on one page.</summary>
    private static void BesideQr(FlowDocument doc, Paragraph last, string content, int mm, double width)
    {
        // The details are every paragraph back to the heading above them.
        var details = new List<Block> { last };
        while (details[0].PreviousBlock is Paragraph above && above.FontWeight != FontWeights.Bold) details.Insert(0, above);
        var text = new TableCell();
        var code = new TableCell();
        foreach (var block in details)
        {
            doc.Blocks.Remove(block);
            text.Blocks.Add(block);
        }
        AddQr(b => code.Blocks.Add(b), content, mm);
        var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 0, 0, 4) };
        // Both widths are stated: a page table gives a "star" column next to a fixed one almost nothing.
        table.Columns.Add(new TableColumn { Width = new GridLength(width - 130) });
        table.Columns.Add(new TableColumn { Width = new GridLength(130) });
        var row = new TableRow();
        row.Cells.Add(text);
        row.Cells.Add(code);
        table.RowGroups.Add(new TableRowGroup());
        table.RowGroups[0].Rows.Add(row);
        doc.Blocks.Add(table);
    }

    /// <summary>A table of two cells: the logo, and the column the header lines go into.</summary>
    private static TableCell Beside(Action<Block> add, bool right, string height, string file, string folder, double width)
    {
        var picture = new TableCell();
        var text = new TableCell();
        var mm = int.TryParse(height, out var h) ? h : 18;
        AddImage(b => picture.Blocks.Add(b), $"{mm} {file}", folder);
        var table = new Table { CellSpacing = 8, Margin = new Thickness(0) };
        var narrow = new GridLength(Math.Clamp(mm, 8, 60) * 96 / 25.4 * 2);
        var wide = new GridLength(width - narrow.Value - 24);
        table.Columns.Add(new TableColumn { Width = right ? wide : narrow });
        table.Columns.Add(new TableColumn { Width = right ? narrow : wide });
        var row = new TableRow();
        row.Cells.Add(right ? text : picture);
        row.Cells.Add(right ? picture : text);
        table.RowGroups.Add(new TableRowGroup());
        table.RowGroups[0].Rows.Add(row);
        add(table);
        return text;
    }

    /// <summary>What a document asks to have on every page.</summary>
    private record Footer(List<string> Lines, TextAlignment Align, bool Rule, Color Colour, bool Numbers, string[] Watermark,
        List<string[]> Columns, List<string> Band, string BandLogo)
    {
        public double LeftEdge => Band.Count > 0 ? 216 : 56;
        public double RightEdge => Band.Count > 0 ? 44 : 56;

        /// <summary>Room to leave at the foot of the page.</summary>
        public double Height => Math.Max(44, 40 + Math.Max(Lines.Count * 13, Columns.Count > 2 ? 70 : Columns.Count > 0 ? 36 : 0)
            + (Numbers ? 13 : 0) + (Rule && Lines.Count + Columns.Count > 0 ? 8 : 0));

        public static Footer Read(string markup)
        {
            var all = markup.Replace("\r", "").Split('\n');
            string Last(string start) => all.LastOrDefault(l => l.StartsWith(start)) is { } l ? l[start.Length..] : "";
            var style = Last("@footstyle ").Split(' ');
            var colour = style.Length > 2 && LetterDesign.IsColour(style[2]) ? (Color)ColorConverter.ConvertFromString(style[2]) : Colors.Gray;
            var align = style[0] switch { "Left" => TextAlignment.Left, "Right" => TextAlignment.Right, _ => TextAlignment.Center };
            return new(all.Where(l => l.StartsWith("@foot ")).Select(l => l[6..]).Distinct().Take(5).ToList(), align,
                style.Length > 1 && style[1] == "rule", colour, all.Contains("@pagenumbers"),
                Last("@watermark ").Split(' ', 3),
                all.Where(l => l.StartsWith("@footcol ")).Select(l => l[9..].Split('|', 2)).Where(x => x.Length == 2).DistinctBy(x => x[0]).ToList(),
                all.Where(l => l.StartsWith("@band ")).Select(l => l[6..]).Distinct().Take(8).ToList(), Last("@bandlogo "));
        }
    }

    private static Geometry? QrShape(string content, out int size)
    {
        size = 0;
        bool[,] modules;
        try { modules = Qr.Encode(content); }
        catch (ArgumentException) { return null; }
        size = modules.GetLength(0);
        var shape = new StreamGeometry();
        using (var g = shape.Open())
            for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                {
                    if (!modules[y, x]) continue;
                    g.BeginFigure(new Point(x, y), true, true);
                    g.PolyLineTo([new Point(x + 1, y), new Point(x + 1, y + 1), new Point(x, y + 1)], false, false);
                }
        return shape;
    }

    private static void Watermark(DrawingContext dc, Footer foot, Rect area, Typeface font)
    {
        if (foot.Watermark is not [var kind, var strength, var what] || !int.TryParse(strength, out var percent)) return;
        dc.PushOpacity(Math.Clamp(percent, 2, 40) / 100.0);
        var centre = new Point(area.Width / 2, area.Height / 2);
        if (kind == "text")
        {
            var text = new FormattedText(what, Money.India, FlowDirection.LeftToRight, font, 96, new SolidColorBrush(foot.Colour), 1);
            // Sized to run across the page from corner to corner.
            var scale = Math.Min(2.5, area.Width * 0.95 / Math.Max(1, text.Width));
            dc.PushTransform(new TransformGroup { Children = { new ScaleTransform(scale, scale, centre.X, centre.Y), new RotateTransform(-45, centre.X, centre.Y) } });
            dc.DrawText(text, new Point(centre.X - text.Width / 2, centre.Y - text.Height / 2));
            dc.Pop();
        }
        else if (Picture(System.IO.Path.Combine(ImageFolder, System.IO.Path.GetFileName(what))) is { } image)
        {
            var scale = Math.Min(area.Width * 0.6 / image.Width, area.Height * 0.5 / image.Height);
            var (w, h) = (image.Width * scale, image.Height * scale);
            dc.DrawImage(image, new Rect(centre.X - w / 2, centre.Y - h / 2, w, h));
        }
        dc.Pop();
    }

    private static void DrawFooter(DrawingContext dc, Footer foot, Rect area, Typeface font, int page, int of)
    {
        var (edge, far) = (foot.LeftEdge, foot.RightEdge);
        var top = area.Height - foot.Height + 6;
        var grey = new SolidColorBrush(Color.FromRgb(0x52, 0x52, 0x52));
        if (foot.Rule && foot.Lines.Count + foot.Columns.Count > 0)
            dc.DrawRectangle(new SolidColorBrush(foot.Colour), null, new Rect(edge, top, area.Width - edge - far, 1));
        top += 8;
        var number = foot.Numbers ? new FormattedText($"Page {page} of {of}", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, font, 10, grey, 1) : null;
        var width = area.Width - edge - far - (number is null ? 0 : number.Width + 12);
        // Two to a row, each under its label, beside a two-tone bar in the accent.
        if (foot.Columns.Count > 0)
        {
            var deep = foot.Columns.Count > 2 ? 66 : 34;
            dc.DrawRectangle(new SolidColorBrush(foot.Colour), null, new Rect(edge, top, 4, deep / 2.0));
            dc.DrawRectangle(grey, null, new Rect(edge, top + deep / 2.0, 4, deep / 2.0));
            for (var i = 0; i < foot.Columns.Count; i++)
            {
                var at = new Point(edge + 14 + i % 2 * 280, top + i / 2 * 34);
                var label = new FormattedText(foot.Columns[i][0], CultureInfo.InvariantCulture, FlowDirection.LeftToRight, font, 9, Brushes.Black, 1);
                label.SetFontWeight(FontWeights.Bold);
                dc.DrawText(label, at);
                dc.DrawText(new FormattedText(foot.Columns[i][1], Money.India, FlowDirection.LeftToRight, font, 10, grey, 1)
                    { MaxTextWidth = 262, MaxLineCount = 2, LineHeight = 11, Trimming = TextTrimming.CharacterEllipsis }, new Point(at.X, at.Y + 12));
            }
        }
        var y = top;
        foreach (var line in foot.Lines)
        {
            var text = new FormattedText(line, Money.India, FlowDirection.LeftToRight, font, 10, grey, 1)
                { MaxTextWidth = Math.Max(10, width), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis, TextAlignment = foot.Align };
            dc.DrawText(text, new Point(edge, y));
            y += 13;
        }
        if (number != null) dc.DrawText(number, new Point(area.Width - far - number.Width, area.Height - 32 - number.Height));
        // "powered by" and the arbs name logo, centred as one.
        var powered = new FormattedText("powered by", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, font, 9, Brushes.Gray, 1);
        var logo = (ImageSource)Application.Current.FindResource("LogoWord");
        const double tall = 13;
        var wide = tall * logo.Width / logo.Height;
        var start = (area.Width - powered.Width - 5 - wide) / 2;
        dc.DrawText(powered, new Point(start, area.Height - 25));
        dc.DrawImage(logo, new Rect(start + powered.Width + 5, area.Height - 26, wide, tall));
    }

    /// <summary>The side band: an accent block with the logo and name, the contacts under it, and a rule to the foot.</summary>
    private static void DrawBand(DrawingContext dc, Footer foot, Rect area, Typeface font)
    {
        if (foot.Band.Count == 0) return;
        const double left = 36, wide = 150, centre = left + wide / 2;
        var accent = new SolidColorBrush(foot.Colour);
        var on = new SolidColorBrush(Theme.On(foot.Colour));
        FormattedText Line(string text, double size, Brush ink) => new(text, Money.India, FlowDirection.LeftToRight, font, size, ink, 1)
            { MaxTextWidth = wide - 12, MaxLineCount = 3, TextAlignment = TextAlignment.Center, Trimming = TextTrimming.CharacterEllipsis };
        dc.DrawRectangle(accent, null, new Rect(left, 0, wide, 270));
        var y = 60.0;
        if (foot.BandLogo.Length > 0 && Picture(System.IO.Path.Combine(ImageFolder, System.IO.Path.GetFileName(foot.BandLogo))) is { } image)
        {
            var scale = Math.Min(90 / image.Width, 90 / image.Height);
            var (w, h) = (image.Width * scale, image.Height * scale);
            // A white plate, so that a logo in the accent colour still shows.
            dc.DrawRoundedRectangle(Brushes.White, null, new Rect(centre - w / 2 - 8, y - 8, w + 16, h + 16), 8, 8);
            dc.DrawImage(image, new Rect(centre - w / 2, y, w, h));
            y += h + 24;
        }
        var name = Line(foot.Band[0], 15, on);
        name.SetFontWeight(FontWeights.Bold);
        dc.DrawText(name, new Point(left + 6, y));
        y = 290;
        var grey = new SolidColorBrush(Color.FromRgb(0x52, 0x52, 0x52));
        foreach (var line in foot.Band.Skip(1))
        {
            var text = Line(line, 10.5, grey);
            dc.DrawText(text, new Point(left + 6, y));
            y += text.Height + 12;
        }
        dc.DrawRectangle(accent, null, new Rect(centre - 1.5, y + 12, 3, Math.Max(0, area.Height - 60 - y)));
    }

    /// <summary>The A4 pages of a document, with watermark and footer. Each copy of a bill is numbered by itself.</summary>
    public static List<DrawingVisual> Pages(string markup)
    {
        var font = new Typeface((FontFamily)Application.Current.FindResource("AppFont"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var pages = new List<DrawingVisual>();
        foreach (var copy in markup.Replace("\r", "").Split("\n@newcopy\n"))
        {
            var foot = Footer.Read(copy);
            var doc = Render(copy);
            // Left clear, so that the watermark drawn first shows through.
            doc.Background = null;
            var paginator = ((IDocumentPaginatorSource)doc).DocumentPaginator;
            paginator.ComputePageCount();
            for (var i = 0; i < paginator.PageCount; i++)
            {
                var page = paginator.GetPage(i);
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                {
                    var area = new Rect(0, 0, 794, 1123);
                    dc.DrawRectangle(Brushes.White, null, area);
                    Watermark(dc, foot, area, font);
                    dc.DrawRectangle(new VisualBrush(page.Visual) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = area }, null, area);
                    DrawBand(dc, foot, area, font);
                    DrawFooter(dc, foot, area, font, i + 1, paginator.PageCount);
                }
                pages.Add(visual);
            }
        }
        return pages;
    }

    /// <summary>Writes a PDF of page pictures at 200 dpi, so that it looks exactly like the preview.</summary>
    public static void SavePdf(string markup, string path)
    {
        const double scale = 200.0 / 96;
        var pictures = Pages(markup).Select(page =>
        {
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Round(794 * scale), (int)Math.Round(1123 * scale), 200, 200, PixelFormats.Pbgra32);
            bitmap.Render(page);
            var rgb = new System.Windows.Media.Imaging.FormatConvertedBitmap(bitmap, PixelFormats.Rgb24, null, 0);
            var pixels = new byte[rgb.PixelWidth * 3 * rgb.PixelHeight];
            rgb.CopyPixels(pixels, rgb.PixelWidth * 3, 0);
            using var packed = new System.IO.MemoryStream();
            using (var z = new System.IO.Compression.ZLibStream(packed, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
                z.Write(pixels);
            return (rgb.PixelWidth, rgb.PixelHeight, Data: packed.ToArray());
        }).ToList();
        System.IO.File.WriteAllBytes(path, Pdf.FromImages(pictures));
    }

    public static void Preview(string title, string markup)
    {
        var sheets = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var page in Pages(markup))
            sheets.Children.Add(new Border
            {
                Width = 794, Height = 1123, Background = new VisualBrush(page), Margin = new Thickness(0, 0, 0, 12),
                BorderBrush = (Brush)Application.Current.FindResource("Border"), BorderThickness = new Thickness(1),
            });
        var viewer = new ScrollViewer { Content = sheets, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(12), Background = (Brush)Application.Current.FindResource("Layer") };
        var save = new Button { Content = "Save as PDF", Margin = new Thickness(0, 8, 8, 8), Style = (Style)Application.Current.FindResource("Primary") };
        var print = new Button { Content = "Print", Margin = new Thickness(8) };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        bar.Children.Add(print);
        bar.Children.Add(save);
        var window = new Window { Title = title, Icon = Form.AppIcon, FontFamily = (FontFamily)Application.Current.FindResource("AppFont"), Background = Brushes.White, Width = 880, Height = Math.Min(960, SystemParameters.WorkArea.Height - 20), WindowStartupLocation = WindowStartupLocation.CenterScreen };
        save.Click += (_, _) =>
        {
            var name = string.Concat(title.Split(System.IO.Path.GetInvalidFileNameChars())).Trim();
            var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "PDF|*.pdf", FileName = name + ".pdf" };
            if (dialog.ShowDialog(window) != true) return;
            try { SavePdf(markup, dialog.FileName); }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(window, "The PDF could not be saved.\n\n" + ex.Message, "ArBS");
            }
        };
        print.Click += (_, _) =>
        {
            var dialog = new PrintDialog();
            if (dialog.ShowDialog() != true) return;
            var printed = new FixedDocument();
            foreach (var page in Pages(markup))
            {
                var width = dialog.PrintableAreaWidth;
                var sheet = new FixedPage { Width = width, Height = dialog.PrintableAreaHeight };
                var scale = Math.Min(width / 794, dialog.PrintableAreaHeight / 1123);
                sheet.Children.Add(new System.Windows.Shapes.Rectangle { Width = 794 * scale, Height = 1123 * scale, Fill = new VisualBrush(page) });
                var content = new PageContent();
                ((System.Windows.Markup.IAddChild)content).AddChild(sheet);
                printed.Pages.Add(content);
            }
            dialog.PrintDocument(printed.DocumentPaginator, title);
        };
        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);
        root.Children.Add(viewer);
        window.Content = root;
        window.Show();
    }
}
