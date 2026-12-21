using System.ComponentModel.DataAnnotations;
using SafetyFirst.Api.Validation;

namespace SafetyFirst.Api.Features.Classes;

public sealed record JoinClassRequest([Required, StringLength(FieldLengths.ClassCode)] string Code);
