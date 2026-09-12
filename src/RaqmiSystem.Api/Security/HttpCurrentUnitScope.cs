using RaqmiSystem.Api.Endpoints;
using RaqmiSystem.Application.Security;

namespace RaqmiSystem.Api.Security;

public sealed class HttpCurrentUnitScope(IHttpContextAccessor accessor) : ICurrentUnitScope
{
    public IUnitScope Scope => accessor.HttpContext?.User is { Identity.IsAuthenticated: true } user
        ? user.GetUnitScope()
        : UnitScope.Restricted(Array.Empty<string>());
}
