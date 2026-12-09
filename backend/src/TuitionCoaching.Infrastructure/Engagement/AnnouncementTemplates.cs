using System.Text;

namespace TuitionCoaching.Infrastructure.Engagement;

// All Bangla texts of announcements live here
internal static class AnnouncementTemplates
{
    // Inbox and push: the sender is shown in front of the text
    public static string InboxBody(string sender, string body) => $"{sender}: {body}";

    public static (string Subject, string Body) Staff(string institution, string sender, string title, string body)
    {
        var text = new StringBuilder()
            .AppendLine("প্রিয় অভিভাবক,")
            .AppendLine()
            .AppendLine($"{institution}-এর পক্ষ থেকে {sender}-এর বার্তা:")
            .AppendLine()
            .AppendLine(title)
            .AppendLine(body)
            .AppendLine()
            .AppendLine("ধন্যবাদ।")
            .AppendLine(institution)
            .ToString();

        return ($"{title} - {institution}", text);
    }

    public static (string Subject, string Body) Platform(string title, string body)
    {
        var text = new StringBuilder()
            .AppendLine("প্রিয় ব্যবহারকারী,")
            .AppendLine()
            .AppendLine(title)
            .AppendLine(body)
            .AppendLine()
            .AppendLine("ধন্যবাদ।")
            .ToString();

        return (title, text);
    }
}