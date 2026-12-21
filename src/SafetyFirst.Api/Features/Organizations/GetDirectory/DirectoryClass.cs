namespace SafetyFirst.Api.Features.Organizations;

public sealed record DirectoryClass(Guid Id, string Name, Guid TeacherId, string TeacherName, List<DirectoryStudent> Roster);
