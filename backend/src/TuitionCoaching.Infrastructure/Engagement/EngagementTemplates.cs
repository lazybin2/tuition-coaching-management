using System.Globalization;
using System.Text;
using TuitionCoaching.Infrastructure.Notifications;

namespace TuitionCoaching.Infrastructure.Engagement;

internal record CycleNotice(
    string Institution, string Student, string Batch, int Number, DateOnly Start, DateOnly End,
    int Counted, decimal Net, DateOnly Due, string Link);

// All Bangla texts of this step live here
internal static class EngagementTemplates
{
    // Indexed by (int)DayOfWeek, Sunday = 0
    private static readonly string[] DayNames =
        { "রবিবার", "সোমবার", "মঙ্গলবার", "বুধবার", "বৃহস্পতিবার", "শুক্রবার", "শনিবার" };

    public static string DayName(DayOfWeek day) => DayNames[(int)day];

    private static string Pct(int yes, int no)
        => yes + no == 0 ? "-" : (yes * 100m / (yes + no)).ToString("0", CultureInfo.InvariantCulture) + "%";

    // ---------- Report digest ----------

    public static string DigestSection(DigestData d)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"রিপোর্ট করা দিন: {d.DaysRecorded}");
        sb.AppendLine($"হোমওয়ার্ক: হ্যাঁ {d.HomeworkYes}, না {d.HomeworkNo} ({Pct(d.HomeworkYes, d.HomeworkNo)})");
        sb.AppendLine($"পড়া: হ্যাঁ {d.StudyYes}, না {d.StudyNo} ({Pct(d.StudyYes, d.StudyNo)})");
        sb.AppendLine($"উপস্থিতি: উপস্থিত {d.Present}, অনুপস্থিত {d.Absent}, দেরি {d.Late}");

        if (d.CycleCounted is { } counted)
        {
            sb.AppendLine(d.CycleTarget is { } target
                ? $"চক্রে ক্লাস: {counted}/{target} দিন"
                : $"চক্রে ক্লাস: {counted} দিন");
        }

        foreach (var remark in d.Remarks) sb.AppendLine($"শিক্ষকের মন্তব্য: {remark}");

        sb.AppendLine(d.TotalDue > 0 ? $"মোট বাকি ফি: {MessageTemplates.Money(d.TotalDue)}" : "কোনো বাকি ফি নেই।");
        return sb.ToString();
    }

    public static (string Subject, string Body) Digest(DigestData d, string link)
    {
        var subject = $"{d.StudentName}-এর প্রতিবেদন ({d.BatchName}) - {d.Institution}";

        var body = new StringBuilder()
            .AppendLine("প্রিয় অভিভাবক,")
            .AppendLine()
            .AppendLine($"{d.Institution}: {d.StudentName}-এর {d.BatchName} ব্যাচের প্রতিবেদন ({d.From:dd-MM} থেকে {d.To:dd-MM})")
            .AppendLine()
            .Append(DigestSection(d))
            .AppendLine()
            .AppendLine($"বিস্তারিত: {link}")
            .AppendLine()
            .AppendLine("ধন্যবাদ।")
            .AppendLine(d.Institution)
            .ToString();

        return (subject, body);
    }

    public static string DigestShort(DigestData d)
        => $"{d.BatchName}: হোমওয়ার্ক {Pct(d.HomeworkYes, d.HomeworkNo)}, পড়া {Pct(d.StudyYes, d.StudyNo)}, " +
           $"উপস্থিত {d.Present}, অনুপস্থিত {d.Absent}" +
           (d.TotalDue > 0 ? $", বাকি {MessageTemplates.Money(d.TotalDue)}" : string.Empty);

    // ---------- Cycle finished ----------

    public static (string Subject, string Body) CycleEmail(CycleNotice n, DigestData? digest)
    {
        var subject = $"চক্র {n.Number} শেষ: {n.Student} - {n.Institution}";

        var sb = new StringBuilder()
            .AppendLine("প্রিয় অভিভাবক,")
            .AppendLine()
            .AppendLine($"{n.Institution}-এ {n.Student}-এর {n.Batch} ব্যাচের চক্র {n.Number} " +
                        $"({n.Start:dd-MM-yyyy} থেকে {n.End:dd-MM-yyyy}) শেষ হয়েছে।")
            .AppendLine($"এই চক্রে ক্লাস হয়েছে: {n.Counted} দিন")
            .AppendLine()
            .AppendLine($"চক্রের ফি: {MessageTemplates.Money(n.Net)}")
            .AppendLine($"ফি দেওয়ার শেষ তারিখ: {n.Due:dd-MM-yyyy}");

        if (digest is not null)
        {
            sb.AppendLine().AppendLine("এই চক্রের প্রতিবেদন:").Append(DigestSection(digest));
        }

        sb.AppendLine()
            .AppendLine($"বিস্তারিত: {n.Link}")
            .AppendLine()
            .AppendLine("ধন্যবাদ।")
            .AppendLine(n.Institution);

        return (subject, sb.ToString());
    }

    public static (string Title, string Body) CycleGuardian(CycleNotice n)
        => ($"চক্র শেষ: {n.Student}",
            $"{n.Batch}: চক্র {n.Number} শেষ ({n.Counted} দিন)। ফি {MessageTemplates.Money(n.Net)}, শেষ তারিখ {n.Due:dd-MM-yyyy}।");

    public static (string Title, string Body) CycleTeacher(CycleNotice n)
        => ($"চক্র শেষ: {n.Student}",
            $"{n.Batch}: চক্র {n.Number} শেষ ({n.Counted} দিন)। {MessageTemplates.Money(n.Net)} ফি তৈরি হয়েছে।");

    // ---------- Teacher reminders ----------

    public static (string Title, string Body) DayTracker(DateOnly today, int total, string batches, bool scheduled)
        => (scheduled ? "আজ ক্লাসের দিন: দিন গোনা বাকি" : "আজকের দিন যোগ করুন",
            $"আজ {DayName(today.DayOfWeek)}। {total} জন শিক্ষার্থীর দিন গোনা বাকি: {batches}। " +
            "App খুলে আজকের দিন যোগ বা আপডেট করুন।");

    public static (string Title, string Body) ReportReminder(DateOnly today, int total, string batches, bool scheduled)
        => (scheduled ? "আজ ক্লাসের দিন: report বাকি" : "আজকের report ভরুন",
            $"আজ {DayName(today.DayOfWeek)}। {total} জন শিক্ষার্থীর দৈনিক report ভরা হয়নি: {batches}। " +
            "App খুলে report ভরুন বা আপডেট করুন।");
}