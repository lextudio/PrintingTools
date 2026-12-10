---
title: "Pagination and Layout Model"
---

# Pagination and Layout Model

Pagination turns a <xref:PrintingTools.Core.PrintDocument> into a list of <xref:PrintingTools.Core.PrintPage>. It only
calculates. A renderer draws the result later.

## Units

Content, page settings and metrics use device-independent pixels, 96 to the inch. Three places differ:

| Type | Unit |
| --- | --- |
| `PrintOptions.PaperSize` and `Margins` | Inches |
| `ReportOptions.Margins` | Inches |
| <xref:PrintingTools.Core.PageMediaSize> | Points, 72 to the inch |

## Steps

1. The content gets the paper, orientation and margins of the <xref:PrintingTools.Core.PrintOptions>. Margins in the content's own
   <xref:PrintingTools.Core.PrintLayoutHints> take precedence, unless `UsePrintableArea` is false.
2. Content that is taller than the page continues on the next one. Content that is wider is cut off, so scale it to fit.
3. `PageRange` selects pages. The numbers refer to these pages, before they are arranged on sheets.
4. `LayoutKind` arranges the pages on sheets.

Pages of a `ReportDocument` already include their margins and fit the paper, so steps 1 and 2 do not change them.

## Layouts

<xref:PrintingTools.Core.PrintLayoutKind> has four values:

| Layout | Result | Options |
| --- | --- | --- |
| `Standard` | One page per sheet | |
| `NUp` | Several smaller pages on one sheet | `NUpRows`, `NUpColumns`, `NUpOrder` |
| `Booklet` | Two pages side by side, in the order for folding. Blank pages fill up to a multiple of four. | |
| `Poster` | One page enlarged across several sheets | `PosterTileCount` |

```csharp
var request = report.CreatePrintRequest();
request.Options!.LayoutKind = PrintLayoutKind.NUp;
request.Options.NUpRows = 2;
request.Options.NUpColumns = 2;
```

### Booklets

A booklet must be printed on both sides. Set `Ticket.Duplex` yourself, and print a short document first to see which edge your
printer needs. The Windows adapter does not send the ticket, so choose duplex in the printer's own settings there.

### Posters

`PosterTileCount` is the most sheets to use for one page. Only square grids keep the proportions, so 4 to 8 gives 4 sheets, 9 to
15 gives 9, and less than 4 prints the page at its normal size.

## Options without effect

Some members of `PrintOptions` come from the original project, and no adapter in this repository reads them: `CollectPreviewFirst`,
`UseManagedPdfExporter`, `ColorSpacePreference`, `ShowPageLayoutDialog` and `EnableSelection`.

## Related

- [Previews, Rendering, and Diagnostics](previews-rendering-and-diagnostics.md)
- [Adapter Extensibility](../advanced/adapter-extensibility.md)
