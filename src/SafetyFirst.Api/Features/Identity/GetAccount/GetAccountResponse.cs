namespace SafetyFirst.Api.Features.Identity;

public sealed record GetAccountResponse(string Status, Guid Id, string DisplayName, string Email, string Role, AccountOrganization? Organization);
