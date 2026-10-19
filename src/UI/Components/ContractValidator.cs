using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using UI.Services.Api;

namespace UI.Components;

/// <summary>
/// DataAnnotations validation for an EditForm whose fields map onto a request DTO from src/Contracts.
/// The attributes on the DTO are the single source of the rules: <see cref="Build"/> turns the form into the DTO,
/// and each message is shown next to the form field with the same name. Server ProblemDetails errors are shown
/// the same way through <see cref="ShowProblem"/>.
/// </summary>
public sealed class ContractValidator : ComponentBase, IDisposable
{
    private ValidationMessageStore? _store;
    private EditContext? _context;

    [CascadingParameter] private EditContext? CurrentEditContext { get; set; }

    /// <summary>Creates the request DTO from the current form values.</summary>
    [Parameter, EditorRequired] public Func<object> Build { get; set; } = default!;

    /// <summary>Extra client-side rules (e.g. EAN-13 check digit): field name and message.</summary>
    [Parameter] public Func<IEnumerable<(FieldIdentifier Field, string Message)>>? Extra { get; set; }

    /// <summary>Maps a ProblemDetails key ("tiers[0].price") to a form field; defaults to the form's property of the same name.</summary>
    [Parameter] public Func<string, FieldIdentifier?>? ResolveField { get; set; }

    protected override void OnInitialized()
    {
        _context = CurrentEditContext ?? throw new InvalidOperationException($"{nameof(ContractValidator)} must be inside an EditForm.");
        _store = new ValidationMessageStore(_context);
        _context.OnValidationRequested += OnValidationRequested;
        _context.OnFieldChanged += OnFieldChanged;
    }

    /// <summary>Shows server-side field errors; returns messages that matched no field.</summary>
    public IReadOnlyList<string> ShowProblem(Problem problem)
    {
        if (_store is null || _context is null)
        {
            return [];
        }

        var unmatched = new List<string>();
        foreach (var (key, messages) in problem.Errors)
        {
            var field = Resolve(key);
            if (field is null)
            {
                unmatched.AddRange(messages);
                continue;
            }

            _store.Add(field.Value, messages);
        }

        _context.NotifyValidationStateChanged();
        return unmatched;
    }

    public void Dispose()
    {
        if (_context is not null)
        {
            _context.OnValidationRequested -= OnValidationRequested;
            _context.OnFieldChanged -= OnFieldChanged;
        }
    }

    private FieldIdentifier? Resolve(string key)
    {
        if (ResolveField?.Invoke(key) is { } custom)
        {
            return custom;
        }

        if (key.Contains('[') || key.Contains('.') || string.IsNullOrEmpty(key))
        {
            return null;
        }

        var name = char.ToUpperInvariant(key[0]) + key[1..];
        return _context!.Model.GetType().GetProperty(name) is null ? null : new FieldIdentifier(_context.Model, name);
    }

    private void OnValidationRequested(object? sender, ValidationRequestedEventArgs e)
    {
        _store!.Clear();
        foreach (var (field, message) in Validate())
        {
            _store.Add(field, message);
        }

        _context!.NotifyValidationStateChanged();
    }

    private void OnFieldChanged(object? sender, FieldChangedEventArgs e)
    {
        _store!.Clear(e.FieldIdentifier);
        foreach (var (field, message) in Validate().Where(v => v.Field.Equals(e.FieldIdentifier)))
        {
            _store.Add(field, message);
        }

        _context!.NotifyValidationStateChanged();
    }

    private List<(FieldIdentifier Field, string Message)> Validate()
    {
        var results = new List<(FieldIdentifier, string)>();
        var dto = Build();
        var validationResults = new List<ValidationResult>();
        Validator.TryValidateObject(dto, new ValidationContext(dto), validationResults, validateAllProperties: true);
        foreach (var result in validationResults)
        {
            foreach (var member in result.MemberNames.DefaultIfEmpty(""))
            {
                var field = string.IsNullOrEmpty(member) ? (FieldIdentifier?)null : Resolve(member);
                if (field is not null && result.ErrorMessage is not null)
                {
                    results.Add((field.Value, result.ErrorMessage));
                }
            }
        }

        if (Extra is not null)
        {
            results.AddRange(Extra());
        }

        return results;
    }
}
