namespace Desktop.Services;

/// <summary>Values from the embedded appsettings. TerminalKey is only set in appsettings.Development.json (Debug).</summary>
public sealed record DesktopOptions(string? TerminalKey);
