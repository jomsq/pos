using System.Collections;
using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.Json;
using Contracts.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;

namespace Api.Errors;

/// <summary>
/// Validates request DTOs with their DataAnnotations. The Contracts records put attributes on properties
/// ([property: Required]) so Blazor forms can use them; MVC's built-in validator rejects that for positional
/// records, so this validator runs System.ComponentModel.DataAnnotations directly and walks nested Contracts types.
/// </summary>
public sealed class DataAnnotationsObjectValidator : IObjectModelValidator
{
    private const int MaxDepth = 8;
    private static readonly Assembly ContractsAssembly = typeof(PagedResult<>).Assembly;

    public void Validate(ActionContext actionContext, ValidationStateDictionary? validationState, string prefix, object? model)
    {
        if (model is not null)
        {
            ValidateNode(model, prefix, actionContext.ModelState, 0);
        }

        // Bound values without errors are valid; MVC treats unvalidated entries as an invalid model state.
        foreach (var entry in actionContext.ModelState.Values)
        {
            if (entry.ValidationState == ModelValidationState.Unvalidated)
            {
                entry.ValidationState = ModelValidationState.Valid;
            }
        }
    }

    private static void ValidateNode(object model, string prefix, ModelStateDictionary state, int depth)
    {
        if (depth > MaxDepth)
        {
            return;
        }

        if (model is IEnumerable items and not string)
        {
            var index = 0;
            foreach (var item in items)
            {
                if (item is not null)
                {
                    ValidateNode(item, $"{prefix}[{index}]", state, depth + 1);
                }

                index++;
            }

            return;
        }

        var type = model.GetType();
        if (type.Assembly != ContractsAssembly)
        {
            return;
        }

        var results = new List<ValidationResult>();
        Validator.TryValidateObject(model, new ValidationContext(model), results, validateAllProperties: true);
        foreach (var result in results)
        {
            var members = result.MemberNames.Any() ? result.MemberNames : [""];
            foreach (var member in members)
            {
                state.AddModelError(Key(prefix, member), result.ErrorMessage ?? "Invalid value.");
            }
        }

        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length > 0 || IsSimple(property.PropertyType))
            {
                continue;
            }

            if (property.GetValue(model) is { } value)
            {
                ValidateNode(value, Key(prefix, property.Name), state, depth + 1);
            }
        }
    }

    private static bool IsSimple(Type type)
    {
        var t = Nullable.GetUnderlyingType(type) ?? type;
        return t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(decimal) || t == typeof(Guid)
               || t == typeof(DateTime) || t == typeof(DateTimeOffset) || t == typeof(TimeSpan);
    }

    private static string Key(string prefix, string member)
    {
        var name = string.IsNullOrEmpty(member) ? "" : JsonNamingPolicy.CamelCase.ConvertName(member);
        return string.IsNullOrEmpty(prefix) ? name : string.IsNullOrEmpty(name) ? prefix : $"{prefix}.{name}";
    }
}
