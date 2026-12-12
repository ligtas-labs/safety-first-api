namespace SafetyFirst.Api.Validation;

public static class FieldLengths
{
    public const int Small = 40;
    public const int Medium = 80;
    public const int Large = 120;
    public const int ExtraLarge = 160;

    public const int CourseTitle = Medium;
    public const int CourseCode = Small;
    public const int ClassStub = Small;
    public const int ClassCode = 64;
    public const int DisplayName = Large;
    public const int OrganizationName = ExtraLarge;
    public const int OrganizationDescription = 2000;
    public const int Search = ExtraLarge;
    public const int Email = 254;
}
