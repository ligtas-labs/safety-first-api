using System.ComponentModel.DataAnnotations;
using SafetyFirst.Api.Validation;

namespace SafetyFirst.Api.Features.Organizations;

public sealed record InviteModeratorRequest([Required, EmailAddress, StringLength(FieldLengths.Email)] string Email, Guid? ReplacesModeratorId);
