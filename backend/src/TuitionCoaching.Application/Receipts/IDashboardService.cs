using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Application.Receipts;

public record ReceiptFile(byte[] Content, string FileName);

public interface IReceiptService
{
    Task<Result<ReceiptFile>> GetPdfAsync(Guid paymentId, CancellationToken ct);
}