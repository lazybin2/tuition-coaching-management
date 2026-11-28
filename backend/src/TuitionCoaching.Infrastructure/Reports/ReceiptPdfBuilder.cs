using QRCoder;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Infrastructure.Reports;

public record ReceiptPdfData(
    string Institution,
    string? InstitutionPhone,
    string? InstitutionAddress,
    string ReceiptNo,
    DateOnly PaidOn,
    string StudentName,
    string ClassName,
    string BatchName,
    DateOnly FeeMonth,
    decimal Amount,
    PaymentMethod Method,
    string? TransactionId,
    decimal BalanceAfter,
    string? ReceivedBy,
    string VerifyUrl);

public static class ReceiptPdfBuilder
{
    private static readonly string[] BengaliMonths =
    {
        "জানুয়ারি", "ফেব্রুয়ারি", "মার্চ", "এপ্রিল", "মে", "জুন",
        "জুলাই", "আগস্ট", "সেপ্টেম্বর", "অক্টোবর", "নভেম্বর", "ডিসেম্বর"
    };

    public static byte[] Build(ReceiptPdfData d)
    {
        var bn = PdfFonts.BengaliAvailable;
        string T(string bangla, string english) => bn ? bangla : english;

        var currency = bn ? "৳" : "BDT";
        var monthText = bn
            ? $"{BengaliMonths[d.FeeMonth.Month - 1]} {d.FeeMonth.Year}"
            : d.FeeMonth.ToString("MMMM yyyy");

        var methodText = d.Method switch
        {
            PaymentMethod.Cash => T("ক্যাশ", "Cash"),
            PaymentMethod.Bkash => T("বিকাশ", "bKash"),
            PaymentMethod.Nagad => T("নগদ অ্যাপ", "Nagad"),
            PaymentMethod.SslCommerz => T("SSLCommerz (অনলাইন)", "SSLCommerz (online)"),
            _ => T("Stripe (অনলাইন)", "Stripe (online)")
        };

        var qr = CreateQr(d.VerifyUrl);

        return Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A5);
            page.Margin(24);
            page.DefaultTextStyle(t =>
            {
                t = t.FontSize(11);
                return bn ? t.FontFamily(PdfFonts.Family) : t;
            });

            page.Content().Column(col =>
            {
                col.Spacing(8);

                col.Item().AlignCenter().Text(d.Institution).FontSize(18).Bold();

                if (!string.IsNullOrWhiteSpace(d.InstitutionAddress))
                    col.Item().AlignCenter().Text(d.InstitutionAddress).FontSize(9);
                if (!string.IsNullOrWhiteSpace(d.InstitutionPhone))
                    col.Item().AlignCenter().Text(d.InstitutionPhone).FontSize(9);

                col.Item().AlignCenter().Text(T("পেমেন্ট রসিদ", "Payment Receipt")).FontSize(13).Bold();
                col.Item().LineHorizontal(1);

                col.Item().Table(table =>
                {
                    table.ColumnsDefinition(c =>
                    {
                        c.ConstantColumn(115);
                        c.RelativeColumn();
                    });

                    void Row(string label, string value)
                    {
                        table.Cell().PaddingVertical(3).Text(label).Bold();
                        table.Cell().PaddingVertical(3).Text(value);
                    }

                    Row(T("রসিদ নং", "Receipt No"), d.ReceiptNo);
                    Row(T("তারিখ", "Date"), d.PaidOn.ToString("dd-MM-yyyy"));
                    Row(T("শিক্ষার্থী", "Student"), d.StudentName);
                    Row(T("শ্রেণি", "Class"), d.ClassName);
                    Row(T("ব্যাচ", "Batch"), d.BatchName);
                    Row(T("কোন মাসের ফি", "Fee month"), monthText);
                    Row(T("পরিশোধের মাধ্যম", "Method"), methodText);

                    if (!string.IsNullOrWhiteSpace(d.TransactionId))
                        Row(T("ট্রানজ্যাকশন আইডি", "Transaction ID"), d.TransactionId!);
                });

                col.Item().LineHorizontal(1);

                col.Item().Row(row =>
                {
                    row.RelativeItem().Text(T("পরিশোধিত পরিমাণ", "Amount paid")).FontSize(13).Bold();
                    row.AutoItem().Text($"{currency} {d.Amount:0.##}").FontSize(15).Bold();
                });

                col.Item().Row(row =>
                {
                    row.RelativeItem().Text(T("অবশিষ্ট বাকি", "Balance due"));
                    row.AutoItem().Text($"{currency} {d.BalanceAfter:0.##}");
                });

                if (!string.IsNullOrWhiteSpace(d.ReceivedBy))
                    col.Item().Text($"{T("গ্রহণকারী", "Received by")}: {d.ReceivedBy}").FontSize(10);

                col.Item().PaddingTop(6).AlignCenter().Width(90).Image(qr);
                col.Item().AlignCenter().Text(T("সত্যতা যাচাই করতে QR স্ক্যান করুন", "Scan the QR code to verify"))
                    .FontSize(9);
            });

            page.Footer().AlignCenter()
                .Text(T("ধন্যবাদ। এটি কম্পিউটারে তৈরি রসিদ।", "Thank you. This is a computer generated receipt."))
                .FontSize(9);
        })).GeneratePdf();
    }

    private static byte[] CreateQr(string text)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        return new PngByteQRCode(data).GetGraphic(8);
    }
}