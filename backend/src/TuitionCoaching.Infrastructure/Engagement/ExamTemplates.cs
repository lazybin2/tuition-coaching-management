using System.Globalization;
using System.Text;
using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Infrastructure.Engagement;

internal record ExamNotice(
    string Institution, string Batch, string Title, string? Subject, DateOnly Date, TimeOnly? Start,
    int? Duration, string? Syllabus, string? Location, string? Note);

// All Bangla texts of exam messages live here
internal static class ExamTemplates
{
    public static string When(ExamNotice n)
    {
        var day = $"{EngagementTemplates.DayName(n.Date.DayOfWeek)}, {n.Date:dd-MM-yyyy}";

        return n.Start is { } start
            ? $"{day}, {start.ToString("hh:mm tt", CultureInfo.InvariantCulture)}"
            : day;
    }

    // "আজ", "আগামীকাল" or null
    private static string? DayWord(DateOnly date)
    {
        var today = BdTime.Today;
        if (date == today) return "আজ";
        if (date == today.AddDays(1)) return "আগামীকাল";
        return null;
    }

    private static string Details(ExamNotice n, int syllabusLimit)
    {
        var sb = new StringBuilder();

        if (!string.IsNullOrWhiteSpace(n.Subject)) sb.AppendLine($"বিষয়: {n.Subject}");
        if (n.Duration is { } minutes) sb.AppendLine($"সময়কাল: {minutes} মিনিট");
        if (!string.IsNullOrWhiteSpace(n.Location)) sb.AppendLine($"স্থান: {n.Location}");

        if (!string.IsNullOrWhiteSpace(n.Syllabus))
        {
            var text = n.Syllabus!.Trim();
            if (text.Length > syllabusLimit) text = text[..syllabusLimit] + "...";
            sb.AppendLine($"পাঠ্যসূচি: {text}");
        }

        return sb.ToString().TrimEnd();
    }

    private static string Remaining(int minutes)
        => minutes >= 55 ? "১ ঘণ্টা" : $"{Math.Max(1, minutes)} মিনিট";

    // ---------- In-app and push ----------

    public static (string Title, string Body) Inbox(ExamNoticeKind kind, ExamNotice n, int minutesLeft)
    {
        var details = Details(n, 250);
        var tail = details.Length > 0 ? $"\n{details}" : string.Empty;

        switch (kind)
        {
            case ExamNoticeKind.Scheduled:
                return ($"নতুন পরীক্ষা: {n.Title}", $"{n.Batch}: {n.Title}, {When(n)}।{tail}");

            case ExamNoticeKind.Updated:
                return ($"পরীক্ষার সময়সূচি বদলেছে: {n.Title}", $"{n.Batch}: {n.Title}, এখন {When(n)}।{tail}");

            case ExamNoticeKind.Cancelled:
                var reason = string.IsNullOrWhiteSpace(n.Note) ? string.Empty : $" কারণ: {n.Note}।";
                return ($"পরীক্ষা বাতিল: {n.Title}", $"{n.Batch}: {n.Title} ({When(n)}) বাতিল হয়েছে।{reason}");

            case ExamNoticeKind.DayBefore:
                var word = DayWord(n.Date) ?? "শীঘ্রই";
                return ($"{word} পরীক্ষা: {n.Title}", $"{n.Batch}: {n.Title}, {When(n)}।{tail}");

            default:
                return ($"{Remaining(minutesLeft)} পরে পরীক্ষা: {n.Title}",
                    $"{n.Batch}: {n.Title} শুরু হবে {When(n)}-এ।{tail}");
        }
    }

    // ---------- Email ----------

    public static (string Subject, string Body) Email(ExamNoticeKind kind, ExamNotice n, int minutesLeft)
    {
        var (title, _) = Inbox(kind, n, minutesLeft);

        var intro = kind switch
        {
            ExamNoticeKind.Scheduled => "একটি নতুন পরীক্ষা নির্ধারণ করা হয়েছে।",
            ExamNoticeKind.Updated => "পরীক্ষার সময়সূচি বদলানো হয়েছে।",
            ExamNoticeKind.Cancelled => "একটি পরীক্ষা বাতিল করা হয়েছে।",
            _ => "পরীক্ষার কথা মনে করিয়ে দিচ্ছি।"
        };

        var sb = new StringBuilder()
            .AppendLine("প্রিয় অভিভাবক,")
            .AppendLine()
            .AppendLine($"{n.Institution}, ব্যাচ: {n.Batch}")
            .AppendLine(intro)
            .AppendLine()
            .AppendLine($"পরীক্ষা: {n.Title}")
            .AppendLine($"সময়: {When(n)}");

        var details = Details(n, 1500);
        if (details.Length > 0) sb.AppendLine(details);

        if (kind == ExamNoticeKind.Cancelled && !string.IsNullOrWhiteSpace(n.Note))
            sb.AppendLine($"কারণ: {n.Note}");

        sb.AppendLine()
            .AppendLine("ধন্যবাদ।")
            .AppendLine(n.Institution);

        return ($"{title} - {n.Institution}", sb.ToString());
    }
}