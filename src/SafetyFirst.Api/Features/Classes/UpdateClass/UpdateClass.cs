using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace SafetyFirst.Api.Features.Classes;

public sealed partial class ClassesController
{
    [HttpPatch("{classId:guid}")]
    [ProducesResponseType(204)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    [ProducesResponseType(403)]
    [ProducesResponseType(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    public async Task<IActionResult> Update(Guid classId, UpdateClassRequest input, CancellationToken ct)
    {
        var classes = await OwnedActiveClass(classId, ct);
        if (classes is null) return Forbid();

        var stubCode = NormalizeStub(input.StubCode);
        var term = input.StartsOn is { } start && input.EndsOn is { } end ? FormatTerm(start, end) : null;
        try
        {
            var changed = await classes.ExecuteUpdateAsync(set => set
                .SetProperty(c => c.StubCode, c => input.StubCode == null ? c.StubCode : stubCode)
                .SetProperty(c => c.Term, c => term ?? c.Term)
                .SetProperty(c => c.StartsOn, c => input.StartsOn ?? c.StartsOn)
                .SetProperty(c => c.EndsOn, c => input.EndsOn ?? c.EndsOn), ct);
            return changed == 1 ? NoContent() : NotFound();
        }
        catch (PostgresException ex) when (IsDuplicateStub(ex))
        {
            return DuplicateStub();
        }
    }
}
