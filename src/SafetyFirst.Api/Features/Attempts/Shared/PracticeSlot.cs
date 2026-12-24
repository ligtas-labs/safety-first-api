namespace SafetyFirst.Api.Features.Attempts;

public sealed class PracticeSlot
{
    public Guid LearnerId { get; set; }
    public required string ModuleCode { get; set; }
    public Guid DeviceId { get; set; }
    public Guid BaselineId { get; set; }
    public int AuthorityRevision { get; set; } = 1;
    public int Revision { get; set; }
    public string? GuidedDraft { get; set; }
    public string? IndependentDraft { get; set; }
    public Guid? LastIndependentId { get; set; }
}
