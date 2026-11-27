using PrintingTools.Core.Geometry;

namespace PrintingTools.Core.Rendering;

/// <summary>
/// Metadata about one element of a content tree, collected by the UI layer through
/// <see cref="IPrintContentInspector"/> to help pagination and rendering diagnostics.
/// </summary>
public sealed record VisualRenderMetadata(
    string TypeName,
    string? Name,
    Rect LocalBounds,
    Rect WorldBounds,
    Matrix WorldTransform,
    double Opacity,
    bool HasMirrorTransform,
    bool HasRenderTransform,
    bool ClipToBounds,
    bool HasGeometryClip,
    bool HasOpacityMask,
    int ChildCount);
