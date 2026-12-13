using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.RateLimiting;

namespace TradeWithBeast.RateLimiting;

/// <summary>Applies the general API rate limit to controller actions unless they already declare a policy.</summary>
public sealed class DefaultApiRateLimitConvention : IControllerModelConvention
{
    public void Apply(ControllerModel controller)
    {
        if (string.Equals(controller.ControllerName, "Auth", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        foreach (var action in controller.Actions)
        {
            if (action.Attributes.OfType<EnableRateLimitingAttribute>().Any())
            {
                continue;
            }

            foreach (var selector in action.Selectors)
            {
                if (selector.EndpointMetadata.OfType<EnableRateLimitingAttribute>().Any())
                {
                    continue;
                }

                selector.EndpointMetadata.Add(new EnableRateLimitingAttribute(RateLimitPolicyNames.Api));
            }
        }
    }
}