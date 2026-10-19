using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Localization;
using UI.Components;
using UI.Resources;
using UI.Services.Api;

namespace UI.Features.Settings;

/// <summary>Shared save outcome for the biller and load promo dialogs.</summary>
internal static class EServiceDialogs
{
    /// <summary>Calls <paramref name="onSaved"/> on success; otherwise shows field errors and returns the message for the banner.</summary>
    public static async Task<string?> HandleAsync<T>(ApiResult<T> result, ContractValidator? validator, EventCallback<T> onSaved, IStringLocalizer<Strings> l)
    {
        switch (result.Status)
        {
            case ApiStatus.Ok:
                await onSaved.InvokeAsync(result.Value!);
                return null;
            case ApiStatus.Cancelled:
                return null;
            case ApiStatus.Invalid:
                var unmatched = validator?.ShowProblem(result.Problem) ?? [];
                return unmatched.Count > 0 ? string.Join(" ", unmatched) : result.Problem.Errors.Count == 0 ? result.Problem.Message ?? l["State.ErrorBody"] : null;
            case ApiStatus.Conflict:
                return result.Problem.Message ?? l["EsSet.Duplicate"];
            case ApiStatus.Offline:
                return l["State.OfflineBody"];
            case ApiStatus.Forbidden:
                return l["EsSet.Forbidden"];
            default:
                return result.Problem.Message ?? l["State.ErrorBody"];
        }
    }
}
