using Microsoft.AspNetCore.Mvc.ModelBinding;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Api.Binders;

/// <summary>
/// Binds the optional <c>status</c> query parameter of <c>operationId: listMyListings</c> (UC-31).
/// Accepts exactly one <see cref="ListingStatus"/> name (case-insensitive); numeric values are rejected so
/// clients can only send the documented names (GUARDRAILS §1.5.1). No usable value (<c>?status=</c>)
/// binds to <c>null</c>, i.e. "all statuses"; several non-empty values are a 400, never silently ignored.
/// </summary>
public sealed class ListingStatusQueryModelBinder : IModelBinder
{
    public Task BindModelAsync(ModelBindingContext bindingContext)
    {
        ArgumentNullException.ThrowIfNull(bindingContext);

        var valueProviderResult = bindingContext.ValueProvider.GetValue(bindingContext.ModelName);
        if (valueProviderResult == ValueProviderResult.None)
        {
            // Không có tham số → null (use case coi như "không lọc theo trạng thái").
            bindingContext.Result = ModelBindingResult.Success(null);
            return Task.CompletedTask;
        }

        bindingContext.ModelState.SetModelValue(bindingContext.ModelName, valueProviderResult);

        var values = new List<string>();
        foreach (var rawValue in valueProviderResult.Values)
        {
            if (!string.IsNullOrWhiteSpace(rawValue))
            {
                values.Add(rawValue.Trim());
            }
        }

        // Có tham số nhưng toàn giá trị rỗng (`?status=`): null như "không lọc theo trạng thái".
        if (values.Count == 0)
        {
            bindingContext.Result = ModelBindingResult.Success(null);
            return Task.CompletedTask;
        }

        if (values.Count > 1)
        {
            bindingContext.ModelState.TryAddModelError(
                bindingContext.ModelName,
                $"Only one status value is allowed. Allowed values: {string.Join(", ", Enum.GetNames<ListingStatus>())}.");
            bindingContext.Result = ModelBindingResult.Failed();
            return Task.CompletedTask;
        }

        var value = values[0];

        // GUARDRAILS §1.5.1: whitelist enum NAMES only. Enum.TryParse would also accept numeric
        // strings ("2") and comma-separated combinations ("Available,Rejected") that OR to a defined
        // value, so match the incoming string against the exact names instead.
        var allowedNames = Enum.GetNames<ListingStatus>();
        var match = allowedNames.FirstOrDefault(name =>
            string.Equals(name, value, StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            bindingContext.ModelState.TryAddModelError(
                bindingContext.ModelName,
                $"The value '{value}' is not a valid status. Allowed values: {string.Join(", ", allowedNames)}.");
            bindingContext.Result = ModelBindingResult.Failed();
            return Task.CompletedTask;
        }

        bindingContext.Result = ModelBindingResult.Success(Enum.Parse<ListingStatus>(match));
        return Task.CompletedTask;
    }
}
