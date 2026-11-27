using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SecureNote.Core.Markdown;

namespace SecureNote.App.Views;

/// <summary>
/// Read-only formatted view of a rich note: headings, styled text, lists, quotes, code blocks, tables and the images
/// of the note. Built from the same parser as the editor and the PDF export, so the three always agree.
/// </summary>
public sealed partial class MarkdownPreview : UserControl
{
    private static readonly IBrush Dim = new SolidColorBrush(Color.FromRgb(0x8A, 0x8F, 0x98));
    private static readonly IBrush Shade = new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80));
    private static readonly FontFamily Mono = new("Consolas, Cascadia Mono, Courier New");
    private static readonly double[] HeadingScale = [1.8, 1.5, 1.3, 1.15, 1.08, 1.0];

    private readonly StackPanel _panel = new() { Spacing = 3, Margin = new Thickness(14, 10) };
    private readonly List<Bitmap> _bitmaps = [];

    public MarkdownPreview()
    {
        Content = new ScrollViewer
        {
            Content = _panel,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };
    }

    /// <summary>Supplies the image of an <c>[[image:name]]</c> marker, or null when the note has none by that name.</summary>
    public Func<string, Bitmap?>? ImageProvider { get; set; }

    [GeneratedRegex(@"\[\[image:(?<name>[^\]\r\n]+)\]\]")]
    private static partial Regex ImageMarker();

    public void Render(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        _panel.Children.Clear();
        foreach (var b in _bitmaps) b.Dispose();
        _bitmaps.Clear();

        var doc = MarkdownParser.Parse(text);
        foreach (var block in doc.Blocks)
        {
            switch (block)
            {
                case MdLineBlock line:
                    _panel.Children.Add(RenderLine(line));
                    break;
                case MdCodeBlock code:
                    _panel.Children.Add(new Border
                    {
                        Background = Shade,
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(10, 6),
                        Margin = new Thickness(0, 2),
                        Child = new TextBlock { Text = string.Join("\n", code.Lines), FontFamily = Mono, FontSize = FontSize * 0.95, TextWrapping = TextWrapping.Wrap },
                    });
                    break;
                case MdTableBlock table:
                    _panel.Children.Add(RenderTable(table.Table));
                    break;
            }
        }
    }

    private Control RenderLine(MdLineBlock block)
    {
        var info = block.Info;
        string content = block.Text[info.ContentStart..];
        switch (info.Kind)
        {
            case LineKind.Blank:
                return new Border { Height = FontSize * 0.55 };
            case LineKind.Heading:
            {
                var tb = Paragraph(content, bold: true);
                tb.FontSize = FontSize * HeadingScale[Math.Clamp(info.Level, 1, 6) - 1];
                tb.Margin = new Thickness(0, info.Level <= 2 ? 8 : 4, 0, 2);
                return tb;
            }
            case LineKind.Rule:
                return new Border { Height = 1, Background = Dim, Margin = new Thickness(0, 8) };
            case LineKind.Quote:
                return new Border
                {
                    BorderThickness = new Thickness(3, 0, 0, 0),
                    BorderBrush = Dim,
                    Padding = new Thickness(10, 2, 2, 2),
                    Child = Paragraph(content, italic: true, foreground: Dim),
                };
            case LineKind.Bullet:
            case LineKind.Numbered:
            case LineKind.Task:
            {
                string marker = info.Kind switch
                {
                    LineKind.Bullet => info.Level % 2 == 0 ? "•" : "◦",
                    LineKind.Numbered => info.Number.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".",
                    _ => info.Checked ? "☑" : "☐",
                };
                var row = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("26,*"), Margin = new Thickness(info.Level * 20, 0, 0, 0) };
                row.Children.Add(new TextBlock { Text = marker, Foreground = new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xC4)), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 8, 0) });
                var body = Paragraph(content, foreground: info.Kind == LineKind.Task && info.Checked ? Dim : null,
                    strike: info.Kind == LineKind.Task && info.Checked);
                Grid.SetColumn(body, 1);
                row.Children.Add(body);
                return row;
            }
            default:
                return ImageMarker().IsMatch(block.Text) ? TextWithImages(block.Text) : Paragraph(block.Text);
        }
    }

    /// <summary>A line that contains image markers: text segments and the images themselves, in order.</summary>
    private StackPanel TextWithImages(string line)
    {
        var stack = new StackPanel { Spacing = 4 };
        int last = 0;
        foreach (Match m in ImageMarker().Matches(line))
        {
            if (m.Index > last && line[last..m.Index].Trim().Length > 0) stack.Children.Add(Paragraph(line[last..m.Index]));
            var name = m.Groups["name"].Value.Trim();
            var bitmap = ImageProvider?.Invoke(name);
            if (bitmap is null)
            {
                stack.Children.Add(new TextBlock { Text = $"[image non disponible : {name}]", FontStyle = FontStyle.Italic, Foreground = Dim });
            }
            else
            {
                _bitmaps.Add(bitmap);
                stack.Children.Add(new Image { Source = bitmap, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, MaxHeight = 420 });
            }
            last = m.Index + m.Length;
        }
        if (last < line.Length && line[last..].Trim().Length > 0) stack.Children.Add(Paragraph(line[last..]));
        return stack;
    }

    private Control RenderTable(MdTableModel table)
    {
        var grid = new Grid { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4) };
        for (int c = 0; c < table.Columns; c++) grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        for (int r = 0; r <= table.Rows.Count; r++) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

        void Cell(int row, int col, string text, bool header)
        {
            var align = col < table.Align.Count ? table.Align[col] : ColumnAlign.None;
            var tb = Paragraph(text, bold: header);
            tb.TextAlignment = align switch { ColumnAlign.Center => TextAlignment.Center, ColumnAlign.Right => TextAlignment.Right, _ => TextAlignment.Left };
            var border = new Border
            {
                BorderBrush = Dim,
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, -1, -1),   // neighbouring borders overlap: single lines
                Padding = new Thickness(9, 4),
                Background = header ? Shade : null,
                MinWidth = 60,
                Child = tb,
            };
            Grid.SetRow(border, row);
            Grid.SetColumn(border, col);
            grid.Children.Add(border);
        }
        for (int c = 0; c < table.Columns; c++) Cell(0, c, table.Header[c], header: true);
        for (int r = 0; r < table.Rows.Count; r++)
            for (int c = 0; c < table.Columns; c++) Cell(r + 1, c, table.Rows[r][c], header: false);

        return new ScrollViewer
        {
            Content = grid,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        };
    }

    private TextBlock Paragraph(string markdown, bool bold = false, bool italic = false, IBrush? foreground = null, bool strike = false)
    {
        var tb = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = FontSize };
        if (foreground is not null) tb.Foreground = foreground;
        foreach (var run in InlineMarkdown.Parse(markdown))
        {
            if (run.IsMarker) continue;
            var r = new Run(markdown.Substring(run.Start, run.Length));
            if (bold || run.Style.HasFlag(InlineStyle.Bold)) r.FontWeight = FontWeight.Bold;
            if (italic || run.Style.HasFlag(InlineStyle.Italic)) r.FontStyle = FontStyle.Italic;
            if (strike || run.Style.HasFlag(InlineStyle.Strike)) r.TextDecorations = TextDecorations.Strikethrough;
            if (run.Style.HasFlag(InlineStyle.Code))
            {
                r.FontFamily = Mono;
                r.Background = Shade;
            }
            tb.Inlines!.Add(r);
        }
        return tb;
    }
}
