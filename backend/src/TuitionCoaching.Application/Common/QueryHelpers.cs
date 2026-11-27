namespace TuitionCoaching.Application.Common;

public static class QueryHelpers
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    // Protects the database: no one can request millions of rows in one call
    public static (int Page, int PageSize) NormalizePaging(int page, int pageSize)
    {
        var p = page < 1 ? 1 : page;
        var s = pageSize < 1 ? DefaultPageSize : Math.Min(pageSize, MaxPageSize);
        return (p, s);
    }

    // Escapes special characters so users cannot inject wildcards into ILIKE searches
    public static string EscapeLike(string value)
        => value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
}