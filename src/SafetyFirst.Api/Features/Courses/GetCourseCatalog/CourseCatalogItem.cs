namespace SafetyFirst.Api.Features.Courses;

public sealed record CourseCatalogItem(Guid Id, string Title, string? Code, int ActiveClassCount, bool Unpublished);
