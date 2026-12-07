namespace CrispRun;

internal enum ResultKind
{
    App,
    Calculator,
    Converter,
    SystemCommand,
    WebSearch,
    MarketplacePlugin,
    Info
}

internal sealed class SearchResult
{
    public required string Title { get; init; }
    public string Subtitle { get; init; } = string.Empty;
    public required ResultKind Kind { get; init; }
    public string? CopyText { get; init; }
    public Action? Execute { get; init; }
    public Bitmap? Icon { get; init; }
    public double Score { get; init; }
    public string? IconPath { get; init; }
    public string? Badge { get; init; }
}
