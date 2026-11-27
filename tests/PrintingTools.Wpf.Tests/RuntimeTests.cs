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

    [Fact(Skip = "Blocked in LibreWPF: RenderTargetBitmap still calls the native wpfgfx_cor3 (MILFactory2.CreateFactory), which does not exist on macOS/Linux, even after ProGpuWpfNativeMediaServices.Initialize(); it needs a managed implementation over ProGPU.")]
    public void PdfIsWrittenForEveryPage()
    {
        var pdf = AlcHost.Call<byte[]>("Pdf", 2);
        var text = Encoding.Latin1.GetString(pdf);

        Assert.StartsWith("%PDF-1.4", text);
        Assert.Contains("/Count 2", text);
    }
}
