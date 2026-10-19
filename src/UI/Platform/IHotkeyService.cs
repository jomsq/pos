namespace UI.Platform;

/// <summary>
/// Keyboard shortcuts for the counter screens (F1–F12, Esc, Enter, Delete, Backspace, digits, Ctrl+key, Alt+digit).
/// Chords are written like "F2", "Escape", "Enter", "Delete", "Backspace", "5", "Ctrl+S", "Alt+1".
/// The newest registration gets a chord first (a dialog over a page). Plain keys (digits, Enter, Delete,
/// Backspace) are not delivered while the focus is in a text field.
/// Dispose the returned handle when the page or dialog goes away.
/// </summary>
public interface IHotkeyService
{
    ValueTask<IAsyncDisposable> RegisterAsync(IReadOnlyCollection<string> chords, Func<string, Task> onPressed);
}
