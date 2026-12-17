namespace SafetyFirst.Api.Features.Organizations;

public sealed record PreviewInvitationResponse(string Email, string OrganizationName, string Role, bool Accepted);
