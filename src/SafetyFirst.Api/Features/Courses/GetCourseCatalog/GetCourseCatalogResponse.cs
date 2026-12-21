namespace SafetyFirst.Api.Features.Courses;

public sealed record GetCourseCatalogResponse(Guid Id, string Title, string? Code, int ActiveClassCount, bool Unpublished);
