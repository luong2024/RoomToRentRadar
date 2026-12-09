using System.Globalization;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace RoomToRentRadar.Api.Models;

public sealed class InvariantFormNumberBinder : IModelBinder
{
    public Task BindModelAsync(ModelBindingContext context)
    {
        var value = context.ValueProvider.GetValue(context.ModelName);
        if (value == ValueProviderResult.None) return Task.CompletedTask;

        context.ModelState.SetModelValue(context.ModelName, value);
        var type = Nullable.GetUnderlyingType(context.ModelType) ?? context.ModelType;
        if (type == typeof(decimal) && decimal.TryParse(value.FirstValue, NumberStyles.Float,
                CultureInfo.InvariantCulture, out var amount))
        {
            context.Result = ModelBindingResult.Success(amount);
        }
        else if (type == typeof(double) && double.TryParse(value.FirstValue, NumberStyles.Float,
                     CultureInfo.InvariantCulture, out var number) && double.IsFinite(number))
        {
            context.Result = ModelBindingResult.Success(number);
        }
        else
        {
            context.ModelState.TryAddModelError(context.ModelName, "Giá trị số không hợp lệ.");
        }
        return Task.CompletedTask;
    }
}
