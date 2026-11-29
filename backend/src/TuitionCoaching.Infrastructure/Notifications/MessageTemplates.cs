using System.Globalization;
using System.Text;
using TuitionCoaching.Application.Portal;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Infrastructure.Notifications;

// All Bangla message texts live here, so wording changes in one place only
internal static class MessageTemplates
{
    private static readonly string[] Months =
    {
        "জানুয়ারি", "ফেব্রুয়ারি", "মার্চ", "এপ্রিল", "মে", "জুন",
        "জুলাই", "আগস্ট", "সেপ্টেম্বর", "অক্টোবর", "নভেম্বর", "ডিসেম্বর"
    };

    public static string Money(decimal value) => "৳" + value.ToString("0.##", CultureInfo.InvariantCulture);

    public static string MonthText(DateOnly date) => $"{Months[date.Month - 1]} {date.Year}";

    private static string MethodText(PaymentMethod method) => method switch
    {
        PaymentMethod.Cash => "ক্যাশ",
        PaymentMethod.Bkash => "বিকাশ",
        PaymentMethod.Nagad => "নগদ",
        PaymentMethod.SslCommerz => "অনলাইন (SSLCommerz)",
        _ => "অনলাইন কার্ড (Stripe)"
    };

    private static string StatusText(AttendanceStatus? status) => status switch
    {
        AttendanceStatus.Present => "উপস্থিত",
        AttendanceStatus.Absent => "অনুপস্থিত",
        AttendanceStatus.Late => "দেরিতে",
        _ => "নেওয়া হয়নি"
    };

    public static (string Subject, string Body) PaymentReceipt(
        string institution, string student, string receiptNo, decimal amount,
        PaymentMethod method, DateOnly feeMonth, decimal balance, string verifyUrl)
    {
        var subject = $"পেমেন্ট রসিদ {receiptNo} - {institution}";

        var body = new StringBuilder()
            .AppendLine("প্রিয় অভিভাবক,")
            .AppendLine()
            .AppendLine($"{institution}-এ {student}-এর {MonthText(feeMonth)} মাসের ফি বাবদ {Money(amount)} গ্রহণ করা হয়েছে।")
            .AppendLine()
            .AppendLine($"রসিদ নং: {receiptNo}")
            .AppendLine($"পরিশোধের মাধ্যম: {MethodText(method)}")
            .AppendLine($"অবশিষ্ট বাকি: {Money(balance)}")
            .AppendLine()
            .AppendLine($"রসিদ যাচাই করুন: {verifyUrl}")
            .AppendLine()
            .AppendLine("ধন্যবাদ।")
            .AppendLine(institution)
            .ToString();

        return (subject, body);
    }

    public static (string Subject, string Body) Report(StudentReport r, string link)
    {
        var subject = $"{r.Name}-এর অগ্রগতি প্রতিবেদন - {r.Institution}";

        var sb = new StringBuilder();
        sb.AppendLine("প্রিয় অভিভাবক,");
        sb.AppendLine();
        sb.AppendLine($"{r.Institution}: {r.Name} (শ্রেণি {r.ClassName}) এর অগ্রগতি প্রতিবেদন, {r.GeneratedOn:dd-MM-yyyy}");

        if (r.Attendance.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("উপস্থিতি:");
            foreach (var a in r.Attendance.Take(6))
            {
                sb.AppendLine(
                    $"- {a.BatchName} ({a.Subject}): {a.AttendancePercent.ToString("0.#", CultureInfo.InvariantCulture)}% " +
                    $"(উপস্থিত {a.Present}, অনুপস্থিত {a.Absent}, দেরি {a.Late})");
            }
        }

        if (r.RecentClasses.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("সাম্প্রতিক ক্লাস:");
            foreach (var c in r.RecentClasses.Take(5))
                sb.AppendLine($"- {c.Date:dd-MM}: {c.Topic} ({StatusText(c.Status)})");
        }

        sb.AppendLine();
        sb.AppendLine(r.TotalDue > 0
            ? $"মোট বাকি ফি: {Money(r.TotalDue)}"
            : "কোনো বাকি ফি নেই।");
        sb.AppendLine();
        sb.AppendLine($"বিস্তারিত রিপোর্ট: {link}");
        sb.AppendLine();
        sb.AppendLine("ধন্যবাদ।");
        sb.AppendLine(r.Institution);

        return (subject, sb.ToString());
    }

    public static string DueReminder(
        string institution, string student, DateOnly feeMonth, decimal balance, DateOnly dueDate)
        => $"প্রিয় অভিভাবক, {student}-এর {MonthText(feeMonth)} মাসের ফি বাবদ {Money(balance)} বাকি আছে " +
           $"(শেষ তারিখ {dueDate:dd-MM-yyyy})। অনুগ্রহ করে পরিশোধ করুন। ধন্যবাদ। - {institution}";
}