namespace RaqmiSystem.Application.Security;

/// <summary>Authenticated caller's unit scope for filtering service queries and resource access.</summary>
public interface ICurrentUnitScope
{
    IUnitScope Scope { get; }
}
