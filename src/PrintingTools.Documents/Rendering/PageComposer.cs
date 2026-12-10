using PrintingTools.Core;
using PrintingTools.Core.Geometry;

namespace PrintingTools.Documents.Rendering;

/// <summary>Receives a page as nested clips, transforms and drawing commands.</summary>
internal interface IPageSink
{
    void PushClip(Rect clip);

    void PushTransform(Matrix matrix);

    void Pop();

    void Draw(DrawCommand command);
}

/// <summary>Walks a page, including the composites that pagination builds. Mirrors WpfPageComposer in the WPF layer.</summary>
internal static class PageComposer
{
    public static Size PageSize(PrintPage page) => page.Metrics?.PageSize ?? page.Content.Bounds.Size;

    public static void Compose(PrintPage page, IPageSink sink)
    {
        switch (page.Content)
        {
            case BlankPageContent:
                return;
            case NUpSheetContent sheet:
                foreach (var tile in sheet.Tiles)
                {
                    sink.PushClip(tile.Bounds);
                    sink.PushTransform(Matrix.CreateTranslation(tile.Bounds.Position));
                    // The tile's own metrics carry the shrink-to-fit scale.
                    Compose(new PrintPage(tile.Page.Content, tile.Page.Settings, tile.Page.IsPageBreakAfter, tile.Metrics), sink);
                    sink.Pop();
                    sink.Pop();
                }

                return;
            case PosterTileContent poster:
                sink.PushClip(poster.ContentClip);
                sink.PushTransform(poster.GetSourceTransform() * Matrix.CreateTranslation(poster.ContentClip.Position));
                DrawContent(poster.SourcePage.Content, sink);
                sink.Pop();
                sink.Pop();
                return;
            default:
                if (page.Metrics is not { } metrics)
                {
                    DrawContent(page.Content, sink);
                    return;
                }

                sink.PushClip(metrics.ContentRect);
                sink.PushTransform(metrics.GetContentTransform());
                DrawContent(page.Content, sink);
                sink.Pop();
                sink.Pop();
                return;
        }
    }

    private static void DrawContent(IPrintContent content, IPageSink sink)
    {
        if (content is not DocumentPageContent page)
        {
            throw new NotSupportedException($"{content.GetType().Name} is not a document page.");
        }

        foreach (var command in page.Commands)
        {
            sink.Draw(command);
        }
    }
}
