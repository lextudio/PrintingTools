using PrintingTools.Core;
using PrintingTools.Core.Geometry;

namespace PrintingTools.Documents;

/// <summary>The page set-up of a <see cref="ReportDocument"/>.</summary>
public sealed class ReportOptions
{
    /// <summary>Gets or sets the paper, upright. Defaults to Letter, like <see cref="PrintTicketModel"/>.</summary>
    public PageMediaSize Paper { get; set; } = CommonPageMediaSizes.Letter;

    public PageOrientation Orientation { get; set; } = PageOrientation.Portrait;

    /// <summary>Gets or sets the margins in inches.</summary>
    public Thickness Margins { get; set; } = new(0.75);

    /// <summary>Gets or sets the fonts; <see cref="FontSet.Default"/> when null.</summary>
    public FontSet? Fonts { get; set; }

    /// <summary>Gets or sets the document title, which is also the default job name.</summary>
    public string? Title { get; set; }

    /// <summary>Gets or sets a line in the top margin. <c>{page}</c> and <c>{pages}</c> become the page number and count.</summary>
    public string? Header { get; set; }

    /// <summary>Gets or sets a line in the bottom margin, with the same placeholders as <see cref="Header"/>.</summary>
    public string? Footer { get; set; }

    public TextStyle HeaderFooterStyle { get; set; } = new() { Size = 9, Color = DocumentColor.Gray, Alignment = HorizontalAlignment.Center };
}

/// <summary>
/// A document made of text, tables and images that flow onto pages. It needs no UI framework: write it to PDF or XPS, or
/// print it through a <see cref="IPrintManager"/> whose render service is a <see cref="DocumentRenderService"/>.
/// </summary>
public sealed class ReportDocument
{
    private const double DipsPerPoint = 96d / 72d;
    private const double CellPadding = 4;
    private const double RuleThickness = 0.75;
    private static readonly DocumentColor RuleColor = new(160, 160, 160);
    private static readonly DocumentColor HeaderFill = new(235, 235, 235);

    private readonly List<Action<PageBuilder>> _blocks = new();

    public ReportDocument(ReportOptions? options = null) => Options = options ?? new ReportOptions();

    public ReportOptions Options { get; }

    /// <summary>Adds a bold heading; level 1 is the largest, 3 the smallest.</summary>
    public ReportDocument AddHeading(string text, int level = 1)
    {
        var size = level switch { <= 1 => 20d, 2 => 15d, _ => 12d };
        return AddText(text, new TextStyle { Size = size, Bold = true, SpaceAfter = size / 2 }, keepWithNext: true);
    }

    /// <summary>Adds text that wraps at the margins. Line breaks in the text are kept.</summary>
    public ReportDocument AddParagraph(string text, TextStyle? style = null) => AddText(text, style ?? TextStyle.Default, keepWithNext: false);

    /// <summary>Adds source code or console output in a fixed-width font.</summary>
    public ReportDocument AddPreformatted(string text, double size = 9) =>
        AddText(text, new TextStyle { Size = size, LineSpacing = 1, Fonts = FontSet.Monospace }, keepWithNext: false);

    /// <summary>Adds vertical space in points.</summary>
    public ReportDocument AddSpace(double points)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(points);
        _blocks.Add(page => page.Y += points * DipsPerPoint);
        return this;
    }

    /// <summary>Continues on a new page.</summary>
    public ReportDocument AddPageBreak()
    {
        _blocks.Add(page => page.NewPage());
        return this;
    }

    /// <summary>Adds an image, shrunk when it is larger than the page.</summary>
    /// <param name="image">The image.</param>
    /// <param name="width">The width in inches; null prints 96 pixels per inch.</param>
    /// <param name="alignment">Where the image sits between the margins.</param>
    public ReportDocument AddImage(DocumentImage image, double? width = null, HorizontalAlignment alignment = HorizontalAlignment.Left)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (width is { } requested)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(requested);
        }

        _blocks.Add(page =>
        {
            var natural = width * 96 ?? image.PixelWidth;
            var ratio = (double)image.PixelHeight / image.PixelWidth;
            var w = Math.Min(Math.Min(natural, page.Body.Width), page.Body.Height / ratio);
            page.Reserve(w * ratio);
            var x = page.Body.X + alignment switch
            {
                HorizontalAlignment.Center => (page.Body.Width - w) / 2,
                HorizontalAlignment.Right => page.Body.Width - w,
                _ => 0,
            };
            page.Commands.Add(new ImageCommand(new Rect(x, page.Y, w, w * ratio), image));
            page.Y += w * ratio + 6 * DipsPerPoint;
        });
        return this;
    }

    /// <summary>Adds a table as wide as the page. Cells wrap, and the headings repeat on every page.</summary>
    /// <param name="columns">The columns.</param>
    /// <param name="rows">The rows; each must have one value per column.</param>
    /// <param name="style">The text style of the cells; its alignment is taken from the columns.</param>
    public ReportDocument AddTable(IReadOnlyList<TableColumn> columns, IEnumerable<IReadOnlyList<string?>> rows, TextStyle? style = null)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(rows);
        if (columns.Count == 0 || columns.Any(c => !(c.Width > 0)))
        {
            throw new ArgumentException("A table needs at least one column, and every width must be greater than zero.", nameof(columns));
        }

        var content = rows.Select(r => r.ToArray()).ToList();
        if (content.FindIndex(r => r.Length != columns.Count) is var bad and >= 0)
        {
            throw new ArgumentException($"Row {bad} has {content[bad].Length} values for {columns.Count} columns.", nameof(rows));
        }

        _blocks.Add(page => LayOutTable(page, columns, content, style ?? new TextStyle { Size = 10, LineSpacing = 1 }));
        return this;
    }

    /// <summary>Lays the document out for printing with a <see cref="DocumentRenderService"/>.</summary>
    public PrintDocument ToPrintDocument()
    {
        var builder = new PrintSessionBuilder();
        foreach (var page in LayOut())
        {
            builder.AddContent(page);
        }

        return builder.Build().Document;
    }

    /// <summary>
    /// Creates a request that prints this document on its own paper without showing any dialog. Set the printer name, copies
    /// or duplex on its <see cref="PrintRequest.Options"/> and <see cref="PrintRequest.Ticket"/>.
    /// </summary>
    public PrintRequest CreatePrintRequest(string? jobName = null) =>
        new(ToPrintDocument())
        {
            Description = jobName ?? Options.Title,
            Options = new PrintOptions
            {
                ShowPrintDialog = false,
                PaperSize = new Size(ToDips(Options.Paper).Width / 96, ToDips(Options.Paper).Height / 96),
                Orientation = Options.Orientation,
            },
            Ticket = new PrintTicketModel(Options.Paper) { Orientation = Options.Orientation },
        };

    /// <summary>Writes the document as PDF, with text as text and only the used glyphs of each font embedded.</summary>
    public byte[] ToPdf() => new DocumentRenderService { Title = Options.Title }.CreatePdf(Pages());

    /// <summary>Writes the document as an XPS package.</summary>
    public byte[] ToXps() => new DocumentRenderService { Title = Options.Title }.CreateXps(Pages());

    internal IReadOnlyList<DocumentPageContent> LayOut()
    {
        var fonts = Options.Fonts ?? FontSet.Default;
        var size = ToDips(Options.Paper);
        if (Options.Orientation == PageOrientation.Landscape)
        {
            size = new Size(size.Height, size.Width);
        }

        var body = new Rect(size).Deflate(Options.Margins * 96);
        if (body.Width < 1 || body.Height < 1)
        {
            throw new InvalidOperationException("The margins leave no room on the page.");
        }

        var builder = new PageBuilder(body, fonts);
        foreach (var block in _blocks)
        {
            block(builder);
        }

        for (var i = 0; i < builder.Pages.Count; i++)
        {
            DrawMarginLine(Options.Header, i, top: 0, height: body.Y);
            DrawMarginLine(Options.Footer, i, top: body.Bottom, height: size.Height - body.Bottom);
        }

        return builder.Pages.Select(commands => new DocumentPageContent(size, commands)).ToList();

        void DrawMarginLine(string? template, int index, double top, double height)
        {
            if (string.IsNullOrEmpty(template))
            {
                return;
            }

            var text = template.Replace("{page}", $"{index + 1}").Replace("{pages}", $"{builder.Pages.Count}");
            var line = TextLayout.Break(text, Options.HeaderFooterStyle, fonts, body.Width)[0];
            line.Draw(builder.Pages[index], body.X, top + Math.Max(0, (height - line.Height) / 2), body.Width);
        }
    }

    private IReadOnlyList<PrintPage> Pages() =>
        LayOut().Select(p => new PrintPage(p, p.LayoutHints.CreateSettings(PrintPageSettings.Default), true)).ToList();

    private static Size ToDips(PageMediaSize paper)
    {
        // Points unless the media says otherwise, as in the print model.
        var scale = paper.Unit.ToLowerInvariant() switch
        {
            "points" or "pt" => DipsPerPoint,
            "inches" or "in" => 96,
            "millimeters" or "mm" => 96 / 25.4,
            _ => throw new NotSupportedException($"The paper unit '{paper.Unit}' is not supported."),
        };
        return new Size(paper.Width * scale, paper.Height * scale);
    }

    private ReportDocument AddText(string text, TextStyle style, bool keepWithNext)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(style.Size, nameof(style));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(style.LineSpacing, nameof(style));
        _blocks.Add(page =>
        {
            var lines = TextLayout.Break(text, style, page.Fonts, page.Body.Width);
            if (keepWithNext)
            {
                // Do not leave a heading alone at the bottom: ask for room for about two lines of text after it.
                page.Reserve(lines.Sum(l => l.Height) + style.SpaceAfter * DipsPerPoint + 36);
            }

            foreach (var line in lines)
            {
                page.Reserve(line.Height);
                line.Draw(page.Commands, page.Body.X, page.Y, page.Body.Width);
                page.Y += line.Height;
            }

            page.Y += style.SpaceAfter * DipsPerPoint;
        });
        return this;
    }

    private static void LayOutTable(PageBuilder page, IReadOnlyList<TableColumn> columns, List<string?[]> rows, TextStyle style)
    {
        var total = columns.Sum(c => c.Width);
        var widths = columns.Select(c => page.Body.Width * c.Width / total).ToArray();
        List<TextLine>[] Cells(IEnumerable<string?> values, TextStyle cellStyle) =>
            values.Select((value, i) => TextLayout.Break(
                value ?? string.Empty,
                cellStyle with { Alignment = columns[i].Alignment },
                page.Fonts,
                Math.Max(1, widths[i] - 2 * CellPadding))).ToArray();
        static double Height(IEnumerable<List<TextLine>> cells) => cells.Max(c => c.Sum(l => l.Height)) + 2 * CellPadding;

        var header = Cells(columns.Select(c => (string?)c.Header), style with { Bold = true });
        var headerHeight = Height(header);
        var hasHeader = columns.Any(c => !string.IsNullOrEmpty(c.Header));
        // A heading taller than the page cannot repeat; print it like an ordinary row instead.
        var repeat = hasHeader && headerHeight < page.Body.Height / 2;
        if (!repeat && hasHeader)
        {
            rows = rows.Prepend(columns.Select(c => (string?)c.Header).ToArray()).ToList();
        }

        var firstRow = rows.Count > 0 ? Height(Cells(rows[0], style)) : 0;
        page.Reserve(Math.Min(page.Body.Height, (repeat ? headerHeight : 0) + firstRow));
        DrawHeader();
        foreach (var row in rows)
        {
            var cells = Cells(row, style);
            var fullPage = page.Body.Height - (repeat ? headerHeight : 0);
            if (Height(cells) > page.Remaining && (Height(cells) <= fullPage || page.Remaining < fullPage / 4))
            {
                page.NewPage();
                DrawHeader();
            }

            // Usually one pass; a row taller than a page continues on the next ones.
            while (Height(cells) > page.Remaining + 0.01)
            {
                var room = page.Remaining - 2 * CellPadding;
                var parts = cells.Select(c => TakeLines(c, room, atLeastOne: page.Remaining > fullPage - 0.01)).ToArray();
                if (parts.Any(p => p.Count > 0))
                {
                    DrawRow(parts, null);
                    cells = cells.Select((c, i) => c.Skip(parts[i].Count).ToList()).ToArray();
                }

                if (cells.All(c => c.Count == 0))
                {
                    break;
                }

                page.NewPage();
                DrawHeader();
            }

            if (cells.Any(c => c.Count > 0))
            {
                DrawRow(cells, null);
            }
        }

        page.Y += style.SpaceAfter * DipsPerPoint;

        void DrawHeader()
        {
            if (repeat)
            {
                DrawRow(header, HeaderFill);
            }
        }

        void DrawRow(List<TextLine>[] cells, DocumentColor? fill)
        {
            var height = Height(cells);
            var bounds = new Rect(page.Body.X, page.Y, page.Body.Width, height);
            if (fill is { } color)
            {
                page.Commands.Add(new RectangleCommand(bounds, color));
            }

            page.Commands.Add(new RectangleCommand(bounds with { Height = RuleThickness }, RuleColor));
            page.Commands.Add(new RectangleCommand(bounds with { Y = bounds.Bottom, Height = RuleThickness }, RuleColor));
            var x = bounds.X;
            for (var i = 0; i < cells.Length; i++)
            {
                page.Commands.Add(new RectangleCommand(new Rect(x, bounds.Y, RuleThickness, height), RuleColor));
                var y = bounds.Y + CellPadding;
                foreach (var line in cells[i])
                {
                    line.Draw(page.Commands, x + CellPadding, y, widths[i] - 2 * CellPadding);
                    y += line.Height;
                }

                x += widths[i];
            }

            page.Commands.Add(new RectangleCommand(new Rect(x - RuleThickness, bounds.Y, RuleThickness, height), RuleColor));
            page.Y += height;
        }

        static List<TextLine> TakeLines(List<TextLine> lines, double room, bool atLeastOne)
        {
            var count = 0;
            for (; count < lines.Count && (room -= lines[count].Height) >= -0.01; count++)
            {
            }

            return lines.Take(atLeastOne ? Math.Max(1, count) : count).ToList();
        }
    }

    private sealed class PageBuilder
    {
        public PageBuilder(Rect body, FontSet fonts)
        {
            Body = body;
            Fonts = fonts;
            Pages.Add(new List<DrawCommand>());
            Y = body.Y;
        }

        public Rect Body { get; }

        public FontSet Fonts { get; }

        public List<List<DrawCommand>> Pages { get; } = new();

        public List<DrawCommand> Commands => Pages[^1];

        public double Y { get; set; }

        public double Remaining => Body.Bottom - Y;

        public void NewPage()
        {
            Pages.Add(new List<DrawCommand>());
            Y = Body.Y;
        }

        /// <summary>Starts a new page when <paramref name="height"/> does not fit, unless the page is still empty.</summary>
        public void Reserve(double height)
        {
            if (height > Remaining + 0.01 && Y > Body.Y)
            {
                NewPage();
            }
        }
    }
}
