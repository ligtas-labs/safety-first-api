namespace SafetyFirst.Api.Features.Organizations;

public sealed record GetOrganizationCatalogResponse(
    Guid Id,
    string Name,
    string Description,
    DateTimeOffset? DisabledAt,
    DateTimeOffset CreatedAt,
    int ActiveTeachers,
    int ActiveStudents,
    List<ModeratorSummary> Managers);
