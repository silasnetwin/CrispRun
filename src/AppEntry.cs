namespace CrispRun;

internal sealed class AppEntry
{
    public required string Name { get; init; }
    public required string Path { get; init; }
    public required string LaunchTarget { get; init; }
    public string? Arguments { get; init; }
    public string Kind { get; init; } = "App";
    public Bitmap? Icon { get; set; }
    public int ScoreBoost { get; set; }

    private string? _lowerName;
    public string LowerName => _lowerName ??= Name.ToLowerInvariant();
}
