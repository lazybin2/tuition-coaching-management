namespace TuitionCoaching.Application.Insights;

public enum RiskLevel
{
    Low = 1,
    Medium = 2,
    High = 3
}

public record DropoutRiskItem(
    Guid StudentId,
    string StudentName,
    string GuardianPhone,
    int Score,
    RiskLevel Level,
    IReadOnlyList<string> Reasons);