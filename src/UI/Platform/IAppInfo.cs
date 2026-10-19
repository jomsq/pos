namespace UI.Platform;

public interface IAppInfo
{
    string Version { get; }

    /// <summary>"Web", "Windows" or "macOS".</summary>
    string PlatformName { get; }

    bool IsDesktop { get; }
}
