using DatabaseProfiler.App.Models;

namespace DatabaseProfiler.App.Services.Reporting;

public sealed class ErdLayoutState
{
    public string SchemaScopeKey { get; set; } = "all";

    public string LayoutMode { get; set; } = "auto";

    public string SpacingMode { get; set; } = "normal";

    public string FontMode { get; set; } = "medium";

    public double ZoomScale { get; set; } = 1;

    public List<ErdNodeLayoutState> Nodes { get; set; } = [];

    public List<ErdAnnotationDto> Annotations { get; set; } = [];

    public DateTimeOffset SavedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class ErdNodeLayoutState
{
    public string NodeKey { get; set; } = string.Empty;

    public double X { get; set; }

    public double Y { get; set; }

    public bool IsLocked { get; set; }
}
