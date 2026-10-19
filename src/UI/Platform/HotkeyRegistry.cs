namespace UI.Platform;

/// <summary>
/// Shared scope stack used by the host IHotkeyService implementations: the newest registration
/// that listens for a chord handles it.
/// </summary>
public sealed class HotkeyRegistry
{
    private readonly List<Registration> _registrations = [];
    private readonly Lock _gate = new();

    public event Action? ChordsChanged;

    public IReadOnlyCollection<string> ActiveChords
    {
        get
        {
            lock (_gate)
            {
                return _registrations.SelectMany(r => r.Chords).ToHashSet(StringComparer.OrdinalIgnoreCase);
            }
        }
    }

    public IAsyncDisposable Add(IReadOnlyCollection<string> chords, Func<string, Task> onPressed)
    {
        var registration = new Registration(this, chords.ToHashSet(StringComparer.OrdinalIgnoreCase), onPressed);
        lock (_gate)
        {
            _registrations.Add(registration);
        }

        ChordsChanged?.Invoke();
        return registration;
    }

    /// <summary>Returns true when a registration handled the chord.</summary>
    public async Task<bool> DispatchAsync(string chord)
    {
        Registration? target;
        lock (_gate)
        {
            target = _registrations.LastOrDefault(r => r.Chords.Contains(chord));
        }

        if (target is null)
        {
            return false;
        }

        await target.OnPressed(chord);
        return true;
    }

    private void Remove(Registration registration)
    {
        lock (_gate)
        {
            _registrations.Remove(registration);
        }

        ChordsChanged?.Invoke();
    }

    private sealed class Registration(HotkeyRegistry owner, HashSet<string> chords, Func<string, Task> onPressed) : IAsyncDisposable
    {
        public HashSet<string> Chords { get; } = chords;

        public Func<string, Task> OnPressed { get; } = onPressed;

        public ValueTask DisposeAsync()
        {
            owner.Remove(this);
            return ValueTask.CompletedTask;
        }
    }
}
