using System.ComponentModel.DataAnnotations;
using SafetyFirst.Api.Validation;

namespace SafetyFirst.Api.Features.Organizations;

public sealed record InviteTeacherRequest([Required, EmailAddress, StringLength(FieldLengths.Email)] string Email);
