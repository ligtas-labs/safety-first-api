using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SafetyFirst.Api.Validation;

namespace SafetyFirst.Api.Features.Identity;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RegisterStudentRequest(Guid OrganizationId, [Required, StringLength(FieldLengths.DisplayName)] string DisplayName);
