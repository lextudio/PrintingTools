using System;
using System.Globalization;

namespace PrintingTools.Core.Geometry;

// UI-framework-neutral double-precision geometry used by the print model. The API mirrors the small subset of
// the common UI-toolkit value types that pagination and metrics need, so adapters and renderers (WPF, Win32,
// CUPS) can convert from their own types without this assembly referencing any UI framework.

public readonly record struct Point(double X, double Y)
{
    public static Point Origin => default;
    public static Point operator +(Point p, Vector v) => new(p.X + v.X, p.Y + v.Y);
    public static Point operator -(Point p, Vector v) => new(p.X - v.X, p.Y - v.Y);
    public static Vector operator -(Point a, Point b) => new(a.X - b.X, a.Y - b.Y);
    public Point WithX(double x) => new(x, Y);
    public Point WithY(double y) => new(X, y);
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{X},{Y}");
}

public readonly record struct Vector(double X, double Y)
{
    public static Vector operator +(Vector a, Vector b) => new(a.X + b.X, a.Y + b.Y);
    public static Vector operator -(Vector a, Vector b) => new(a.X - b.X, a.Y - b.Y);
    public static Vector operator *(Vector v, double scale) => new(v.X * scale, v.Y * scale);
    public static Vector operator /(Vector v, double scale) => new(v.X / scale, v.Y / scale);
    public double Length => Math.Sqrt(X * X + Y * Y);
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{X},{Y}");
}

public readonly record struct Size(double Width, double Height)
{
    public static Size Empty => default;
    public static Size operator *(Size s, double scale) => new(s.Width * scale, s.Height * scale);
    public static Size operator /(Size s, double scale) => new(s.Width / scale, s.Height / scale);
    public Size Inflate(Thickness t) => new(Math.Max(0, Width + t.Left + t.Right), Math.Max(0, Height + t.Top + t.Bottom));
    public Size Deflate(Thickness t) => new(Math.Max(0, Width - t.Left - t.Right), Math.Max(0, Height - t.Top - t.Bottom));
    public Size WithWidth(double width) => new(width, Height);
    public Size WithHeight(double height) => new(Width, height);
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Width},{Height}");
}

public readonly record struct Thickness(double Left, double Top, double Right, double Bottom)
{
    public Thickness(double uniform) : this(uniform, uniform, uniform, uniform) { }
    public Thickness(double horizontal, double vertical) : this(horizontal, vertical, horizontal, vertical) { }
    public double Horizontal => Left + Right;
    public double Vertical => Top + Bottom;
    public bool IsUniform => Left == Top && Top == Right && Right == Bottom;
    public static Thickness operator +(Thickness a, Thickness b) => new(a.Left + b.Left, a.Top + b.Top, a.Right + b.Right, a.Bottom + b.Bottom);
    public static Thickness operator *(Thickness t, double scale) => new(t.Left * scale, t.Top * scale, t.Right * scale, t.Bottom * scale);
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Left},{Top},{Right},{Bottom}");
}

public readonly record struct Rect(double X, double Y, double Width, double Height)
{
    public Rect(Size size) : this(0, 0, size.Width, size.Height) { }
    public Rect(Point position, Size size) : this(position.X, position.Y, size.Width, size.Height) { }
    public Rect(Point topLeft, Point bottomRight) : this(topLeft.X, topLeft.Y, bottomRight.X - topLeft.X, bottomRight.Y - topLeft.Y) { }
    public Point Position => new(X, Y);
    public Size Size => new(Width, Height);
    public double Left => X;
    public double Top => Y;
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public Point TopLeft => new(X, Y);
    public Point BottomRight => new(Right, Bottom);
    public Point Center => new(X + Width / 2, Y + Height / 2);
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public bool Contains(Point p) => p.X >= X && p.X < Right && p.Y >= Y && p.Y < Bottom;
    public bool Contains(Rect r) => r.X >= X && r.Right <= Right && r.Y >= Y && r.Bottom <= Bottom;
    public bool Intersects(Rect r) => r.X < Right && X < r.Right && r.Y < Bottom && Y < r.Bottom;

    public Rect Intersect(Rect r)
    {
        var left = Math.Max(X, r.X);
        var top = Math.Max(Y, r.Y);
        var right = Math.Min(Right, r.Right);
        var bottom = Math.Min(Bottom, r.Bottom);
        return right >= left && bottom >= top ? new Rect(left, top, right - left, bottom - top) : default;
    }

    public Rect Union(Rect r)
    {
        if (IsEmpty) return r;
        if (r.IsEmpty) return this;
        var left = Math.Min(X, r.X);
        var top = Math.Min(Y, r.Y);
        return new Rect(left, top, Math.Max(Right, r.Right) - left, Math.Max(Bottom, r.Bottom) - top);
    }

    public Rect Translate(Vector v) => new(X + v.X, Y + v.Y, Width, Height);
    public Rect Inflate(double thickness) => Inflate(new Thickness(thickness));
    public Rect Inflate(Thickness t) => new(X - t.Left, Y - t.Top, Math.Max(0, Width + t.Left + t.Right), Math.Max(0, Height + t.Top + t.Bottom));
    public Rect Deflate(Thickness t) => new(X + t.Left, Y + t.Top, Math.Max(0, Width - t.Left - t.Right), Math.Max(0, Height - t.Top - t.Bottom));
    public Rect WithX(double x) => this with { X = x };
    public Rect WithY(double y) => this with { Y = y };
    public Rect WithWidth(double w) => this with { Width = w };
    public Rect WithHeight(double h) => this with { Height = h };
    public Rect TransformToAABB(Matrix m)
    {
        var a = m.Transform(TopLeft); var b = m.Transform(new Point(Right, Y));
        var c = m.Transform(BottomRight); var d = m.Transform(new Point(X, Bottom));
        var l = Math.Min(Math.Min(a.X, b.X), Math.Min(c.X, d.X)); var t = Math.Min(Math.Min(a.Y, b.Y), Math.Min(c.Y, d.Y));
        var r = Math.Max(Math.Max(a.X, b.X), Math.Max(c.X, d.X)); var bt = Math.Max(Math.Max(a.Y, b.Y), Math.Max(c.Y, d.Y));
        return new Rect(l, t, r - l, bt - t);
    }
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{X},{Y},{Width},{Height}");
}

/// <summary>Affine matrix in the row-vector convention used by common 2D toolkits (M11 M12 / M21 M22 / M31 M32).</summary>
public readonly record struct Matrix(double M11, double M12, double M21, double M22, double M31, double M32)
{
    public static Matrix Identity => new(1, 0, 0, 1, 0, 0);
    public bool IsIdentity => this == Identity;
    public double Determinant => M11 * M22 - M12 * M21;
    public bool HasInverse => Determinant != 0;

    public static Matrix CreateTranslation(double x, double y) => new(1, 0, 0, 1, x, y);
    public static Matrix CreateTranslation(Vector v) => CreateTranslation(v.X, v.Y);
    public static Matrix CreateTranslation(Point p) => CreateTranslation(p.X, p.Y);
    public static Matrix CreateScale(double sx, double sy) => new(sx, 0, 0, sy, 0, 0);
    public static Matrix CreateScale(double s) => CreateScale(s, s);

    public static Matrix operator *(Matrix a, Matrix b) => new(
        a.M11 * b.M11 + a.M12 * b.M21, a.M11 * b.M12 + a.M12 * b.M22,
        a.M21 * b.M11 + a.M22 * b.M21, a.M21 * b.M12 + a.M22 * b.M22,
        a.M31 * b.M11 + a.M32 * b.M21 + b.M31, a.M31 * b.M12 + a.M32 * b.M22 + b.M32);

    public Point Transform(Point p) => new(p.X * M11 + p.Y * M21 + M31, p.X * M12 + p.Y * M22 + M32);

    public Matrix Invert()
    {
        var d = Determinant;
        if (d == 0) throw new InvalidOperationException("Matrix is not invertible.");
        return new Matrix(M22 / d, -M12 / d, -M21 / d, M11 / d, (M21 * M32 - M22 * M31) / d, (M12 * M31 - M11 * M32) / d);
    }
    public bool TryInvert(out Matrix inverse)
    {
        if (HasInverse) { inverse = Invert(); return true; }
        inverse = default; return false;
    }
}

public readonly record struct PixelSize(int Width, int Height)
{
    public static PixelSize Empty => default;
    public static PixelSize FromSize(Size size, double scale) => new((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale));
    public Size ToSize(double scale) => new(Width / scale, Height / scale);
}

public readonly record struct PixelPoint(int X, int Y);

public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public PixelRect(PixelPoint position, PixelSize size) : this(position.X, position.Y, size.Width, size.Height) { }
    public PixelPoint Position => new(X, Y);
    public PixelSize Size => new(Width, Height);
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public static PixelRect FromRect(Rect rect, double scale) => new(
        (int)Math.Floor(rect.X * scale), (int)Math.Floor(rect.Y * scale),
        (int)Math.Ceiling(rect.Width * scale), (int)Math.Ceiling(rect.Height * scale));
}
