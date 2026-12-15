using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Binders;

namespace Northwind.OrderOps.Web.Models;

/// <summary>Ignores take in paged mode; otherwise retains MVC's original integer binding and validation.</summary>
public sealed class PageAwareTakeBinder(ILoggerFactory loggerFactory) : IModelBinder
{
    private readonly SimpleTypeModelBinder _integerBinder = new(typeof(int?), loggerFactory);

    public Task BindModelAsync(ModelBindingContext bindingContext)
    {
        if (bindingContext.HttpContext.Request.Query.ContainsKey("page"))
        {
            bindingContext.Result = ModelBindingResult.Success(null);
            return Task.CompletedTask;
        }

        return _integerBinder.BindModelAsync(bindingContext);
    }
}
