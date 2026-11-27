using System.Text;
using Xunit;

namespace PrintingTools.Wpf.Tests;

/// <summary>Runs PrintingTools.Wpf on LibreWPF's real WPF assemblies (see <see cref="AlcHost"/>).</summary>
public class RuntimeTests
{
    [Fact]
    public void VisualContentReportsItsBounds() =>
        Assert.Equal(100, AlcHost.Call<double>("ContentWidth"));

    private static void AssertMatrices(double[] data, int expectedCount)
    {
        // data = expectedCount expected matrices followed by the actual ones, 6 numbers each.
        Assert.Equal(expectedCount * 2 * 6, data.Length);
        for (var i = 0; i < expectedCount * 6; i++)
        {
            Assert.Equal(data[i], data[expectedCount * 6 + i], precision: 6);
        }
    }

    [Fact]
    public void SinglePageDrawsItsContentWithTheMetricsContentTransform() =>
        AssertMatrices(AlcHost.Call<double[]>("SinglePageTransform"), 1);

    [Fact]
    public void NUpTilesUseTheirOwnMetricsMovedToTheTileOrigin() =>
        AssertMatrices(AlcHost.Call<double[]>("NUpTransforms"), 2);

    [Fact]
    public void PosterTilesUseTheSourceTransformThenTheClipOrigin() =>
        AssertMatrices(AlcHost.Call<double[]>("PosterTransform"), 1);

    [Fact]
    public void LayoutHintsComeFromAttachedProperties() =>
        Assert.Equal("False;True;0.5;1,2,3,4", AlcHost.Call<string>("Hints"));

    [Fact]
    public void NestedSelectionBoundsAreInRootCoordinates() =>
        Assert.Equal(new[] { 10d, 20d, 5d, 6d }, AlcHost.Call<double[]>("NestedSelection"));

    [Fact]
    public void XpsWriterIsSingleShotAndRefusesPrintTickets() =>
        Assert.Equal("none/XpsWriterException;-/PlatformNotSupportedException", AlcHost.Call<string>("XpsWriterBehaviour"));

    [Fact]
    public void XpsPackageContainsTheFixedDocument()
    {
        var xps = AlcHost.Call<byte[]>("Xps");
        var names = AlcHost.Call<string[]>("ListZip", xps);

        Assert.Equal((byte)'P', xps[0]);
        Assert.Contains(names, n => n.EndsWith(".fpage", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(names, n => n.EndsWith(".fdoc", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void BitmapContainsTheRenderedVisualOnAWhitePage()
    {
        var (width, height, pixels) = AlcHost.Call<Tuple<int, int, byte[]>>("Bitmap").ToValueTuple();
        Assert.Equal((200, 200), (width, height));

        // BGRA, premultiplied. The page is 200x200 and the red square covers its top-left 100x100.
        (byte B, byte G, byte R, byte A) At(int x, int y)
        {
            var i = ((y * width) + x) * 4;
            return (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]);
        }

        var red = ((byte)0, (byte)0, (byte)255, (byte)255);
        var white = ((byte)255, (byte)255, (byte)255, (byte)255);
        foreach (var (x, y) in new[] { (2, 2), (97, 2), (2, 97), (97, 97), (50, 50) })
        {
            Assert.Equal(red, At(x, y)); // the whole 100x100 square, corners included
        }

        foreach (var (x, y) in new[] { (102, 2), (102, 102), (2, 102), (150, 150), (197, 197), (150, 50) })
        {
            Assert.Equal(white, At(x, y)); // everything outside it is the white page
        }
    }

    [Fact]
    public void QueueCapabilitiesComeFromTheBackendAsPrintSchema() =>
        Assert.Equal("ISOA4,ISOA5,NorthAmericaLetter;Landscape,Portrait;OneSided,TwoSidedLongEdge;Color,Monochrome;5",
            // Orientation and duplex order are the Print Schema collection order, not the backend's.
            string.Join(";", AlcHost.Call<string>("QueueCapabilities").Split(';').Select(Normalize)));

    private static string Normalize(string part) => string.Join(",", part.Split(',').OrderBy(x => x, StringComparer.Ordinal));

    [Fact]
    public void QueueDefaultTicketUsesTheQueueDefaults() =>
        Assert.Equal("ISOA4;Portrait;OneSided;Color;1", AlcHost.Call<string>("QueueDefaultTicket"));

    [Fact]
    public void MergeAndValidateReplacesUnsupportedSettingsAndReportsTheConflict() =>
        Assert.Equal(
            "ConflictResolved|ISOA4;Portrait;OneSided;Monochrome;1;" +
            "NoConflict|NorthAmericaLetter;Landscape;TwoSidedLongEdge;Color;3;" +
            "NoConflict|NorthAmericaLetter;Landscape;TwoSidedLongEdge;Color;3;" + // null base ticket = queue defaults
            "ConflictResolved|ISOA4;Portrait;OneSided;Color;1;" + // 500x700 is not a size of the queue: replaced by the default
            "NoConflict|ISOA5;Portrait;OneSided;Color;1;" + // a keyword size outside Core's default list
            "ConflictResolved|ISOA4;Portrait;OneSided;Color;1", // A3 named without dimensions, not a size of this queue
            AlcHost.Call<string>("QueueMergeAndValidate"));

    [Fact]
    public void QueuesWithoutPageSizesDoNotInventOneAndNullDeltaIsRejected() =>
        Assert.Equal("False;False;ArgumentNullException", AlcHost.Call<string>("QueueWithoutPageSizes"));

    [Fact]
    public void TheAdapterNeverSeesAPlaceholderSize() =>
        Assert.Equal("A4|A5", AlcHost.Call<string>("AdapterNeverSeesAPlaceholderSize"));

    [Fact]
    public void WritingAVisualToAQueueSubmitsAOnePagePdfOnTheQueuesDefaultPage() =>
        // A4 is 595x842 pt; the second Write on the same writer is refused like for a document destination.
        Assert.Equal("office|application/pdf|Document;1;595x842;XpsWriterException", AlcHost.Call<string>("QueueWriterVisual"));

    [Fact]
    public void WritingAFixedDocumentToAQueueKeepsEachPagesOwnSize() =>
        Assert.Equal("2;150x75,150x75", AlcHost.Call<string>("QueueWriterFixedDocument"));

    [Fact]
    public void WritingAnUnmeasuredElementToAQueueStillDrawsIt() =>
        Assert.Equal("255,0,0;255,255,255", AlcHost.Call<string>("QueueWriterLaysOutAnUnmeasuredElement"));

    [Fact]
    public void AFailedSubmissionDoesNotUseTheWriterUp() =>
        Assert.Equal("InvalidOperationException/True/none/office|application/pdf|Document,595x842/XpsWriterException", AlcHost.Call<string>("QueueWriterRetryAfterAFailedSubmission"));

    [Fact]
    public void APageWithoutASizeIsPlacedOnTheQueuesDefaultPage() =>
        Assert.Equal("595x842", AlcHost.Call<string>("QueueWriterPageWithoutSize"));

    [Fact]
    public void WritingToAQueueIsRefusedBeforeAnythingIsRenderedOrSent() =>
        Assert.Equal("PlatformNotSupportedException;PlatformNotSupportedException/True;ArgumentNullException", AlcHost.Call<string>("QueueWriterRefusals"));

    [Fact]
    public void CapabilitiesQueriedWithATicketUseTheQueuesOwnSizes() =>
        Assert.Equal("ISOA4,ISOA5,NorthAmericaLetter", string.Join(",", AlcHost.Call<string>("QueueCapabilitiesWithTicket").Split(',').OrderBy(x => x, StringComparer.Ordinal)));

    [Fact]
    public void RenderTargetBitmapRendersScalesAndClears() =>
        // inside: opaque red (BGRA); outside: transparent; 192 dpi doubles the pixels per logical unit; Clear() empties it.
        Assert.Equal("0,0,255,255|0,0,0,0|0,0,255,255|0,0,0,0", AlcHost.Call<string>("RenderTargetBitmapBasics"));

    [Fact]
    public void RenderTargetBitmapScalesExactlyOnEachAxis() =>
        // 144 dpi: pixel 59 is the last covered one, 60 is empty, on both axes. 96x192 dpi: 50 wide (x=49 covered, x=50 not,
        // also on the last row) and 100 tall (the last row is covered).
        Assert.Equal(
            "0,0,255,255|0,0,0,0|0,0,255,255|0,0,0,0|0,0,255,255|0,0,0,0|0,0,255,255|0,0,0,0",
            AlcHost.Call<string>("RenderTargetBitmapScalesExactlyPerAxis"));

    [Fact]
    public void RenderTargetBitmapRepeatedRendersLeaveNoRemnants() =>
        Assert.Equal("0,0,255,255|255,0,0,255|0,0,0,0", AlcHost.Call<string>("RenderTargetBitmapRepeatedRendersAreIndependent"));

    [Fact]
    public void RenderTargetBitmapRenderCompositesOverExistingPixels() =>
        // 50% blue over opaque red, premultiplied: B = 128, R = 255 - 128 = 127... A stays opaque.
        Assert.Equal("128,0,127,255", AlcHost.Call<string>("RenderTargetBitmapComposites"));

    [Fact]
    public void RenderTargetBitmapCloneIsIndependent() =>
        Assert.Equal("True|True", AlcHost.Call<string>("RenderTargetBitmapClones"));

    [Fact]
    public void PdfIsWrittenForEveryPage()
    {
        var pdf = AlcHost.Call<byte[]>("Pdf", 2);
        var text = Encoding.Latin1.GetString(pdf);

        Assert.StartsWith("%PDF-1.4", text);
        Assert.Contains("/Count 2", text);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(text, @"/Type /Page /Parent").Count); // one page object per page
    }
}
