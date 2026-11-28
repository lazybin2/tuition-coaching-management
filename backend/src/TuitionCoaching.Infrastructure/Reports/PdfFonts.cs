using QuestPDF.Drawing;
using QuestPDF.Infrastructure;

namespace TuitionCoaching.Infrastructure.Reports;

// Loads the Bengali font once for the whole application
internal static class PdfFonts
{
    public const string Family = "Noto Sans Bengali";

    private static readonly Lazy<bool> Loaded = new(Load);

    public static bool BengaliAvailable => Loaded.Value;

    private static bool Load()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        QuestPDF.Settings.CheckIfAllTextGlyphsAreAvailable = false;

        var directory = Path.Combine(AppContext.BaseDirectory, "Fonts");
        var found = 0;

        foreach (var name in new[] { "NotoSansBengali-Regular.ttf", "NotoSansBengali-Bold.ttf" })
        {
            var path = Path.Combine(directory, name);
            if (!File.Exists(path)) continue;

            using var stream = File.OpenRead(path);
            FontManager.RegisterFont(stream);
            found++;
        }

        return found > 0;
    }
}