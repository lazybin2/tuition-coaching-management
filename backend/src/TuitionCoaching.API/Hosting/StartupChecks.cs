namespace TuitionCoaching.API.Hosting;

// In Production the app refuses to start with unsafe or unfinished settings
public static class StartupChecks
{
    public static void Validate(IConfiguration config, IHostEnvironment env)
    {
        if (!env.IsProduction()) return;

        var problems = new List<string>();

        var secret = config["Jwt:Secret"] ?? string.Empty;
        if (secret.Length < 32 || secret.Contains("CHANGE_ME", StringComparison.OrdinalIgnoreCase)
            || secret.Contains("PUT_A_RANDOM", StringComparison.OrdinalIgnoreCase))
            problems.Add("Jwt:Secret must be a random value of at least 32 characters.");

        var connection = config.GetConnectionString("DefaultConnection") ?? string.Empty;
        if (connection.Length == 0 || connection.Contains("CHANGE_ME", StringComparison.OrdinalIgnoreCase))
            problems.Add("ConnectionStrings:DefaultConnection is missing or still a placeholder.");

        var origins = config.GetSection("Cors:Origins").Get<string[]>() ?? Array.Empty<string>();
        if (origins.Length == 0 || origins.Any(o =>
                o.Contains("localhost", StringComparison.OrdinalIgnoreCase) || o.Contains("127.0.0.1")))
            problems.Add("Cors:Origins must list the real website address (not localhost).");

        foreach (var key in new[] { "Payments:PublicBaseUrl", "Payments:FrontendBaseUrl" })
        {
            var value = config[key] ?? string.Empty;
            if (!value.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                problems.Add($"{key} must start with https://");
        }

        if (problems.Count > 0)
            throw new InvalidOperationException("Unsafe production configuration:\n- " + string.Join("\n- ", problems));
    }
}