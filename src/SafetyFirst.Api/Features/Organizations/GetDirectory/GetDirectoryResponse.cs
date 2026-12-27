namespace SafetyFirst.Api.Features.Organizations;

public sealed record GetDirectoryResponse(DirectoryOrganization Organization, List<DirectoryMember> People, List<DirectoryClass> Classes);
