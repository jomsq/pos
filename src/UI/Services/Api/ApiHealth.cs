namespace UI.Services.Api;

/// <summary>Remembers whether the last API call reached the server, so the counter can show the offline banner.</summary>
public sealed class ApiHealth
{
    public bool IsReachable { get; private set; } = true;

    public event Action? Changed;

    public void ReportReachable() => Set(true);

    public void ReportUnreachable() => Set(false);

    private void Set(bool reachable)
    {
        if (IsReachable == reachable)
        {
            return;
        }

        IsReachable = reachable;
        Changed?.Invoke();
    }
}
