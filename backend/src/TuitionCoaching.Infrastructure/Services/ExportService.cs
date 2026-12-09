using System.Globalization;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Application.Operations;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Persistence;
using TuitionCoaching.Infrastructure.Reports;

namespace TuitionCoaching.Infrastructure.Services;

public class ExportService : IExportService
{
    private const int MaxRows = 20000;
    private const int MaxPdfRows = 3000;
    private const string ExcelType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private sealed record FeeLine(
        string Student, string ClassName, string Batch, DateOnly Month, bool IsCycle,
        decimal Amount, decimal Discount, decimal Paid, DateOnly DueDate);

    private sealed record PayLine(
        string Receipt, DateOnly PaidOn, string Student, string Batch, DateOnly FeeMonth,
        decimal Amount, PaymentMethod Method, string? Transaction, string? ReceivedBy);

    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public ExportService(AppDbContext db, ICurrentUserService currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    // The tenant filter is automatic: every query below sees only the logged-in workspace.

    // =====================================================================
    // Students
    // =====================================================================

    public async Task<Result<ExportFile>> StudentsExcelAsync(CancellationToken ct)
    {
        var rows = await _db.Students.AsNoTracking()
            .OrderBy(s => s.Name).ThenBy(s => s.Id)
            .Select(s => new
            {
                s.Name, s.ClassName, s.School, s.GuardianName, s.GuardianPhone, s.GuardianEmail,
                s.AdmissionDate, s.IsActive,
                Batches = s.Enrollments.Where(e => e.IsActive).Select(e => e.Batch.Name).ToList()
            })
            .Take(MaxRows + 1)
            .ToListAsync(ct);

        if (rows.Count > MaxRows) return TooMany();

        var bytes = ToExcel(
            "Students",
            new[] { "Name", "Class", "School", "Guardian", "Guardian phone", "Guardian email", "Admission date", "Active", "Batches" },
            rows.Select(r => new object?[]
            {
                r.Name, r.ClassName, r.School, r.GuardianName, r.GuardianPhone, r.GuardianEmail,
                r.AdmissionDate, r.IsActive, string.Join(", ", r.Batches)
            }));

        return Result<ExportFile>.Success(new ExportFile(bytes, $"students-{BdTime.Today:yyyy-MM-dd}.xlsx", ExcelType));
    }

    // =====================================================================
    // Fees
    // =====================================================================

    public async Task<Result<ExportFile>> FeesExcelAsync(DateOnly? input, CancellationToken ct)
    {
        var (month, error) = NormalizeMonth(input);
        if (error is not null) return Failures.Validation<ExportFile>(error);

        var rows = await LoadFeesAsync(month, false, MaxRows + 1, ct);
        if (rows.Count > MaxRows) return TooMany();

        var bytes = ToExcel(
            "Fees " + month.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            new[] { "Student", "Class", "Batch", "Month", "Type", "Amount", "Discount", "Net", "Paid", "Balance", "Due date", "Status" },
            rows.Select(r =>
            {
                var net = r.Amount - r.Discount;
                var balance = net - r.Paid;
                var status = balance <= 0 ? "Paid" : r.Paid > 0 ? "Partial" : "Unpaid";

                return new object?[]
                {
                    r.Student, r.ClassName, r.Batch, r.Month.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                    r.IsCycle ? "Cycle" : "Month", r.Amount, r.Discount, net, r.Paid, balance, r.DueDate, status
                };
            }));

        return Result<ExportFile>.Success(
            new ExportFile(bytes, $"fees-{month:yyyy-MM}.xlsx", ExcelType));
    }

    public async Task<Result<ExportFile>> FeesPdfAsync(DateOnly? input, bool onlyDue, CancellationToken ct)
    {
        var (month, error) = NormalizeMonth(input);
        if (error is not null) return Failures.Validation<ExportFile>(error);

        var rows = await LoadFeesAsync(month, onlyDue, MaxPdfRows + 1, ct);
        if (rows.Count > MaxPdfRows)
            return Failures.Validation<ExportFile>(
                $"A PDF can hold at most {MaxPdfRows} rows. Use the Excel export for a bigger list.");

        var institution = _currentUser.OrganizationId is { } orgId
            ? await _db.Organizations.AsNoTracking().Where(o => o.Id == orgId).Select(o => o.Name).FirstOrDefaultAsync(ct) ?? string.Empty
            : string.Empty;

        // PDF drawing is CPU work: keep it off the request thread
        var bytes = await Task.Run(() => BuildFeesPdf(institution, month, onlyDue, rows), ct);

        return Result<ExportFile>.Success(new ExportFile(
            bytes, $"{(onlyDue ? "dues" : "fees")}-{month:yyyy-MM}.pdf", "application/pdf"));
    }

    private async Task<List<FeeLine>> LoadFeesAsync(DateOnly month, bool onlyDue, int take, CancellationToken ct)
        => await _db.Fees.AsNoTracking()
            .Where(f => f.Month == month)
            .Where(f => !onlyDue || f.Amount - f.Discount - f.Payments.Sum(p => p.Amount) > 0)
            .OrderBy(f => f.Enrollment.Student.Name).ThenBy(f => f.Id)
            .Select(f => new FeeLine(
                f.Enrollment.Student.Name, f.Enrollment.Student.ClassName, f.Enrollment.Batch.Name,
                f.Month, f.CycleId != null, f.Amount, f.Discount, f.Payments.Sum(p => p.Amount), f.DueDate))
            .Take(take)
            .ToListAsync(ct);

    // =====================================================================
    // Payments
    // =====================================================================

    public async Task<Result<ExportFile>> PaymentsExcelAsync(DateOnly? input, CancellationToken ct)
    {
        var (month, error) = NormalizeMonth(input);
        if (error is not null) return Failures.Validation<ExportFile>(error);

        var next = month.AddMonths(1);

        var rows = await _db.Payments.AsNoTracking()
            .Where(p => p.PaidOn >= month && p.PaidOn < next)
            .OrderBy(p => p.PaidOn).ThenBy(p => p.CreatedAt).ThenBy(p => p.Id)
            .Select(p => new PayLine(
                p.ReceiptNo, p.PaidOn, p.Fee.Enrollment.Student.Name, p.Fee.Enrollment.Batch.Name, p.Fee.Month,
                p.Amount, p.Method, p.TransactionId,
                _db.Users.Where(u => u.Id == p.ReceivedBy).Select(u => u.Name).FirstOrDefault()))
            .Take(MaxRows + 1)
            .ToListAsync(ct);

        if (rows.Count > MaxRows) return TooMany();

        var bytes = ToExcel(
            "Payments " + month.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            new[] { "Receipt no", "Date", "Student", "Batch", "Fee month", "Amount", "Method", "Transaction ID", "Received by" },
            rows.Select(r => new object?[]
            {
                r.Receipt, r.PaidOn, r.Student, r.Batch, r.FeeMonth.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                r.Amount, r.Method, r.Transaction, r.ReceivedBy ?? "System"
            }));

        return Result<ExportFile>.Success(new ExportFile(bytes, $"payments-{month:yyyy-MM}.xlsx", ExcelType));
    }

    // =====================================================================
    // Helpers
    // =====================================================================

    private static Result<ExportFile> TooMany()
        => Failures.Validation<ExportFile>(
            $"The list has more than {MaxRows} rows. Choose a smaller month or filter.");

    private static (DateOnly Month, string? Error) NormalizeMonth(DateOnly? input)
    {
        var today = BdTime.Today;
        var current = new DateOnly(today.Year, today.Month, 1);
        var month = input is { } v ? new DateOnly(v.Year, v.Month, 1) : current;

        return month > current.AddMonths(1) || month < current.AddMonths(-36)
            ? (month, "Month must be within the last 36 months or the next month.")
            : (month, null);
    }

    // Text is always stored as text, so a name such as "=1+1" is never run as a formula
    private static byte[] ToExcel(string sheet, string[] headers, IEnumerable<object?[]> rows)
    {
        using var workbook = new XLWorkbook();
        var ws = workbook.Worksheets.Add(sheet.Length > 31 ? sheet[..31] : sheet);

        for (var c = 0; c < headers.Length; c++)
        {
            var cell = ws.Cell(1, c + 1);
            cell.Value = headers[c];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.LightGray;
        }

        var r = 2;

        foreach (var row in rows)
        {
            for (var c = 0; c < row.Length; c++) SetCell(ws.Cell(r, c + 1), row[c]);
            r++;
        }

        ws.SheetView.FreezeRows(1);
        ws.ColumnsUsed().AdjustToContents(1, Math.Min(r, 200));

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static void SetCell(IXLCell cell, object? value)
    {
        switch (value)
        {
            case null:
                break;

            case decimal d:
                cell.Value = (double)d;
                cell.Style.NumberFormat.Format = "#,##0.00";
                break;

            case int i:
                cell.Value = i;
                break;

            case bool b:
                cell.Value = b ? "Yes" : "No";
                break;

            case DateOnly d:
                cell.Value = d.ToDateTime(TimeOnly.MinValue);
                cell.Style.DateFormat.Format = "yyyy-mm-dd";
                break;

            default:
                cell.Value = value.ToString() ?? string.Empty;
                break;
        }
    }

    // ---------- PDF ----------

    private static IContainer HeadCell(IContainer c)
        => c.Background(Colors.Grey.Lighten3).Padding(3).DefaultTextStyle(x => x.SemiBold());

    private static IContainer BodyCell(IContainer c)
        => c.BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3);

    private static string Num(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static byte[] BuildFeesPdf(string institution, DateOnly month, bool onlyDue, List<FeeLine> rows)
    {
        var bn = PdfFonts.BengaliAvailable; // also sets the QuestPDF license
        string T(string bangla, string english) => bn ? bangla : english;
        var currency = bn ? "৳" : "BDT";

        var net = rows.Sum(r => r.Amount - r.Discount);
        var paid = rows.Sum(r => r.Paid);
        var balance = net - paid;

        var title = onlyDue ? T("বাকি ফি-র তালিকা", "Dues list") : T("ফি-র তালিকা", "Fee list");

        return Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4.Landscape());
            page.Margin(20);
            page.DefaultTextStyle(t =>
            {
                t = t.FontSize(9);
                return bn ? t.FontFamily(PdfFonts.Family) : t;
            });

            page.Header().Column(col =>
            {
                col.Item().Text(institution).FontSize(14).Bold();
                col.Item().Text($"{title}: {month.ToString("MMMM yyyy", CultureInfo.InvariantCulture)}").FontSize(11);
                col.Item().Text($"{T("তৈরির তারিখ", "Generated")}: {BdTime.Today:dd-MM-yyyy}").FontSize(8);
                col.Item().PaddingBottom(6);
            });

            page.Content().Column(col =>
            {
                col.Item().Table(table =>
                {
                    table.ColumnsDefinition(c =>
                    {
                        c.RelativeColumn(3);
                        c.RelativeColumn(2.5f);
                        c.RelativeColumn(1);
                        c.RelativeColumn(1.3f);
                        c.RelativeColumn(1.3f);
                        c.RelativeColumn(1.3f);
                        c.RelativeColumn(1.5f);
                    });

                    table.Header(h =>
                    {
                        h.Cell().Element(HeadCell).Text(T("শিক্ষার্থী", "Student"));
                        h.Cell().Element(HeadCell).Text(T("ব্যাচ", "Batch"));
                        h.Cell().Element(HeadCell).Text(T("ধরন", "Type"));
                        h.Cell().Element(HeadCell).AlignRight().Text(T("ফি", "Net"));
                        h.Cell().Element(HeadCell).AlignRight().Text(T("পরিশোধিত", "Paid"));
                        h.Cell().Element(HeadCell).AlignRight().Text(T("বাকি", "Balance"));
                        h.Cell().Element(HeadCell).Text(T("শেষ তারিখ", "Due date"));
                    });

                    foreach (var r in rows)
                    {
                        var rowNet = r.Amount - r.Discount;

                        table.Cell().Element(BodyCell).Text(r.Student);
                        table.Cell().Element(BodyCell).Text(r.Batch);
                        table.Cell().Element(BodyCell).Text(r.IsCycle ? T("চক্র", "Cycle") : T("মাস", "Month"));
                        table.Cell().Element(BodyCell).AlignRight().Text(Num(rowNet));
                        table.Cell().Element(BodyCell).AlignRight().Text(Num(r.Paid));
                        table.Cell().Element(BodyCell).AlignRight().Text(Num(rowNet - r.Paid));
                        table.Cell().Element(BodyCell).Text(r.DueDate.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture));
                    }
                });

                col.Item().PaddingTop(8).AlignRight().Text(
                        $"{T("মোট ফি", "Total")}: {currency} {Num(net)}   " +
                        $"{T("পরিশোধিত", "Paid")}: {currency} {Num(paid)}   " +
                        $"{T("বাকি", "Balance")}: {currency} {Num(balance)}")
                    .Bold();
            });

            page.Footer().AlignCenter().Text(t =>
            {
                t.CurrentPageNumber();
                t.Span(" / ");
                t.TotalPages();
            });
        })).GeneratePdf();
    }
}