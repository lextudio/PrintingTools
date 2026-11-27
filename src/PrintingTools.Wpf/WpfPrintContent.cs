using System.Windows;
using System.Windows.Media;
using PrintingTools.Core;
using PrintingTools.Core.Rendering;
using CoreRect = PrintingTools.Core.Geometry.Rect;

namespace PrintingTools.Wpf;

/// <summary>Attached properties that carry per-visual print layout hints.</summary>
public static class PrintLayout
{
    public static readonly DependencyProperty IsPrintableProperty =
        DependencyProperty.RegisterAttached("IsPrintable", typeof(bool), typeof(PrintLayout), new PropertyMetadata(true));

    public static readonly DependencyProperty IsPageBreakAfterProperty =
        DependencyProperty.RegisterAttached("IsPageBreakAfter", typeof(bool), typeof(PrintLayout), new PropertyMetadata(false));

    public static readonly DependencyProperty ScaleProperty =
        DependencyProperty.RegisterAttached("Scale", typeof(double?), typeof(PrintLayout), new PropertyMetadata(null));

    public static readonly DependencyProperty MarginsProperty =
        DependencyProperty.RegisterAttached("Margins", typeof(System.Windows.Thickness?), typeof(PrintLayout), new PropertyMetadata(null));

    /// <summary>Selection to print, in the visual's own coordinates (selection-only printing).</summary>
    public static readonly DependencyProperty SelectionBoundsProperty =
        DependencyProperty.RegisterAttached("SelectionBounds", typeof(Rect?), typeof(PrintLayout), new PropertyMetadata(null));

    public static Rect? GetSelectionBounds(DependencyObject element) => (Rect?)element.GetValue(SelectionBoundsProperty);

    public static void SetSelectionBounds(DependencyObject element, Rect? value) => element.SetValue(SelectionBoundsProperty, value);

    public static bool GetIsPrintable(DependencyObject element) => (bool)element.GetValue(IsPrintableProperty);

    public static void SetIsPrintable(DependencyObject element, bool value) => element.SetValue(IsPrintableProperty, value);

    public static bool GetIsPageBreakAfter(DependencyObject element) => (bool)element.GetValue(IsPageBreakAfterProperty);

    public static void SetIsPageBreakAfter(DependencyObject element, bool value) => element.SetValue(IsPageBreakAfterProperty, value);

    public static double? GetScale(DependencyObject element) => (double?)element.GetValue(ScaleProperty);

    public static void SetScale(DependencyObject element, double? value) => element.SetValue(ScaleProperty, value);

    public static System.Windows.Thickness? GetMargins(DependencyObject element) => (System.Windows.Thickness?)element.GetValue(MarginsProperty);

    public static void SetMargins(DependencyObject element, System.Windows.Thickness? value) => element.SetValue(MarginsProperty, value);

    internal static PrintLayoutHints Read(DependencyObject element)
    {
        var margins = GetMargins(element);
        var selection = GetSelectionBounds(element);
        return new PrintLayoutHints
        {
            SelectionBounds = selection is { IsEmpty: false } r ? new CoreRect(r.X, r.Y, r.Width, r.Height) : null,
            IsPrintable = GetIsPrintable(element),
            IsPageBreakAfter = GetIsPageBreakAfter(element),
            Scale = GetScale(element),
            Margins = margins is { } m ? new PrintingTools.Core.Geometry.Thickness(m.Left, m.Top, m.Right, m.Bottom) : null,
        };
    }
}

/// <summary>Print content backed by a WPF <see cref="Visual"/>.</summary>
public sealed class WpfVisualContent : IPrintContent, IPrintContentInspector
{
    public WpfVisualContent(Visual visual)
    {
        Visual = visual ?? throw new ArgumentNullException(nameof(visual));
    }

    public Visual Visual { get; }

    public CoreRect Bounds
    {
        get
        {
            var rect = Visual is UIElement { IsMeasureValid: true, IsArrangeValid: true } element
                ? new Rect(0, 0, element.RenderSize.Width, element.RenderSize.Height)
                : VisualTreeHelper.GetDescendantBounds(Visual);
            return rect.IsEmpty ? default : new CoreRect(rect.X, rect.Y, rect.Width, rect.Height);
        }
    }

    public PrintLayoutHints? LayoutHints => Visual is DependencyObject d ? PrintLayout.Read(d) : null;

    public IReadOnlyList<VisualRenderMetadata> CollectRenderMetadata()
    {
        var result = new List<VisualRenderMetadata>();
        Collect(Visual, Matrix.Identity, result);
        return result;
    }

    public IEnumerable<CoreRect?> EnumerateDescendantSelectionBounds()
    {
        var stack = new Stack<Visual>();
        stack.Push(Visual);
        while (stack.Count > 0)
        {
            var visual = stack.Pop();
            if (visual is DependencyObject d && PrintLayout.GetSelectionBounds(d) is { IsEmpty: false } local)
            {
                // The inspector contract is in the content's (root visual's) coordinates.
                var rect = local;
                var usable = true;
                if (!ReferenceEquals(visual, Visual))
                {
                    try
                    {
                        rect = visual.TransformToAncestor(Visual).TransformBounds(local);
                    }
                    catch (InvalidOperationException)
                    {
                        usable = false; // detached from the root: no usable bounds
                    }
                }

                yield return usable ? new CoreRect(rect.X, rect.Y, rect.Width, rect.Height) : null;
            }
            else
            {
                yield return null;
            }

            for (var i = VisualTreeHelper.GetChildrenCount(visual) - 1; i >= 0; i--)
            {
                if (VisualTreeHelper.GetChild(visual, i) is Visual child)
                {
                    stack.Push(child);
                }
            }
        }
    }

    private static void Collect(Visual visual, Matrix parent, List<VisualRenderMetadata> into)
    {
        var local = Matrix.Identity;
        if (VisualTreeHelper.GetTransform(visual) is { } transform)
        {
            local = transform.Value;
        }

        var offset = VisualTreeHelper.GetOffset(visual);
        local.Translate(offset.X, offset.Y);
        var world = local * parent;
        var bounds = visual is UIElement e ? new Rect(0, 0, e.RenderSize.Width, e.RenderSize.Height) : VisualTreeHelper.GetContentBounds(visual);
        if (bounds.IsEmpty)
        {
            bounds = default;
        }

        var worldBounds = Rect.Transform(bounds, world);
        var count = VisualTreeHelper.GetChildrenCount(visual);
        into.Add(new VisualRenderMetadata(
            visual.GetType().Name,
            (visual as FrameworkElement)?.Name,
            new CoreRect(bounds.X, bounds.Y, bounds.Width, bounds.Height),
            worldBounds.IsEmpty ? default : new CoreRect(worldBounds.X, worldBounds.Y, worldBounds.Width, worldBounds.Height),
            new PrintingTools.Core.Geometry.Matrix(world.M11, world.M12, world.M21, world.M22, world.OffsetX, world.OffsetY),
            (visual as UIElement)?.Opacity ?? 1d,
            false,
            VisualTreeHelper.GetTransform(visual) is not null,
            (visual as UIElement)?.ClipToBounds ?? false,
            VisualTreeHelper.GetClip(visual) is not null,
            VisualTreeHelper.GetOpacityMask(visual) is not null,
            count));
        for (var i = 0; i < count; i++)
        {
            if (VisualTreeHelper.GetChild(visual, i) is Visual child)
            {
                Collect(child, world, into);
            }
        }
    }
}
