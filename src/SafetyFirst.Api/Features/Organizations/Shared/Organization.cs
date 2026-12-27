using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using SafetyFirst.Api.Validation;

namespace SafetyFirst.Api.Features.Organizations;

[Table("organizations")]
public sealed class Organization
{
    [Column("created_at")] public DateTimeOffset CreatedAt { get; set; }
    [Column("id")] public Guid Id { get; set; }
    [Column("disabled_at")] public DateTimeOffset? DisabledAt { get; set; }
    [Column("join_code_prefix"), MaxLength(3)] public string? JoinCodePrefix { get; set; }
    [Column("name"), MaxLength(FieldLengths.OrganizationName)] public required string Name { get; set; }
    [Column("description"), MaxLength(FieldLengths.OrganizationDescription)] public required string Description { get; set; }
}
