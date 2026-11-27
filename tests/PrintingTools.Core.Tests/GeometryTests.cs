using PrintingTools.Core.Geometry;
using Xunit;

namespace PrintingTools.Core.Tests;

public class GeometryTests
{
    [Fact]
    public void RectIntersectAndUnion()
    {
        var a = new Rect(0, 0, 10, 10);
        var b = new Rect(5, 5, 10, 10);
        Assert.Equal(new Rect(5, 5, 5, 5), a.Intersect(b));
        Assert.Equal(new Rect(0, 0, 15, 15), a.Union(b));
        Assert.True(a.Intersect(new Rect(20, 20, 1, 1)).IsEmpty);
        Assert.Equal(b, new Rect().Union(b));
    }

    [Fact]
    public void RectTwoPointConstructorMatchesPositionAndSize()
    {
        Assert.Equal(new Rect(2, 3, 4, 5), new Rect(new Point(2, 3), new Point(6, 8)));
        Assert.Equal(new Rect(2, 3, 4, 5), new Rect(new Point(2, 3), new Size(4, 5)));
    }

    [Fact]
    public void MatrixComposesInRowVectorOrder()
    {
        // Scale then translate: a point is scaled first, then moved.
        var m = Matrix.CreateScale(2, 3) * Matrix.CreateTranslation(10, 20);
        Assert.Equal(new Point(12, 26), m.Transform(new Point(1, 2)));
    }

    [Fact]
    public void MatrixInvertRoundTrips()
    {
        var m = Matrix.CreateScale(2, 4) * Matrix.CreateTranslation(7, -3);
        var p = new Point(5, 6);
        var back = m.Invert().Transform(m.Transform(p));
        Assert.Equal(p.X, back.X, 9);
        Assert.Equal(p.Y, back.Y, 9);
        Assert.False(new Matrix(0, 0, 0, 0, 0, 0).TryInvert(out _));
    }

    [Fact]
    public void TransformToAabbBoundsARotation()
    {
        var quarterTurn = new Matrix(0, 1, -1, 0, 0, 0);
        var box = new Rect(0, 0, 4, 2).TransformToAABB(quarterTurn);
        Assert.Equal(-2, box.X, 9);
        Assert.Equal(0, box.Y, 9);
        Assert.Equal(2, box.Width, 9);
        Assert.Equal(4, box.Height, 9);
    }

    [Fact]
    public void ThicknessAndSizeDeflateClampAtZero()
    {
        var t = new Thickness(5, 5, 5, 5);
        Assert.Equal(new Size(0, 0), new Size(4, 4).Deflate(t));
        Assert.Equal(new Size(20, 20), new Size(10, 10).Inflate(t));
        Assert.Equal(new Rect(5, 5, 0, 0), new Rect(0, 0, 8, 8).Deflate(new Thickness(5, 5, 5, 5)));
    }

    [Fact]
    public void PixelConversionsRoundOutward()
    {
        Assert.Equal(new PixelSize(11, 21), PixelSize.FromSize(new Size(10.2, 20.1), 1));
        var rect = PixelRect.FromRect(new Rect(1.5, 2.5, 3.2, 4.2), 2);
        Assert.Equal(new PixelRect(3, 5, 7, 9), rect);
    }
}
