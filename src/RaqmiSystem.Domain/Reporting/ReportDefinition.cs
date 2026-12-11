namespace RaqmiSystem.Domain.Reporting;

/// <summary>
/// One report of the code-defined catalog: a stable code (the wire identifier), the French title
/// and description the catalog screen displays, and the typed parameters an execution accepts.
///
/// <see cref="SourceReadPermission"/> est la cle de lecture du module qui POSSEDE les chiffres,
/// quand ce module en exige une que reports.read n'implique pas : reports.read ouvre le module
/// Rapports, il ne doit pas devenir un chemin detourne vers la tresorerie ou les creances que la
/// route du module refuserait. Null : aucune exigence au-dela de reports.read.
/// </summary>
public sealed record ReportDefinition(
    string Code,
    string Title,
    string Description,
    IReadOnlyCollection<ReportParameterDefinition> Parameters,
    string? SourceReadPermission = null);
