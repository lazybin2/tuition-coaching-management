using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Application.Insights;

public interface IInsightService
{
    // Returns students whose risk is at least minLevel, highest score first
    Task<Result<IReadOnlyList<DropoutRiskItem>>> GetDropoutRiskAsync(RiskLevel minLevel, CancellationToken ct);
}