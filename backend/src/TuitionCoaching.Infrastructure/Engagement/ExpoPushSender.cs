using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using TuitionCoaching.Application.Engagement;

namespace TuitionCoaching.Infrastructure.Engagement;

// Expo's free push service. It forwards the message to Google (Android) or Apple (iPhone).
public class ExpoPushSender : IPushSender
{
    private const string Url = "https://exp.host/--/api/v2/push/send";
    private const int ChunkSize = 100;

    private readonly HttpClient _http;
    private readonly ILogger<ExpoPushSender> _logger;

    public ExpoPushSender(HttpClient http, ILogger<ExpoPushSender> logger)
    {
        _http = http;
        _logger = logger;
    }

    public async Task<IReadOnlyList<PushOutcome>> SendAsync(IReadOnlyList<PushMessage> messages, CancellationToken ct)
    {
        var results = new List<PushOutcome>(messages.Count);

        for (var offset = 0; offset < messages.Count; offset += ChunkSize)
        {
            var chunk = messages.Skip(offset).Take(ChunkSize).ToList();
            results.AddRange(await SendChunkAsync(chunk, ct));
        }

        return results;
    }

    private async Task<IReadOnlyList<PushOutcome>> SendChunkAsync(List<PushMessage> chunk, CancellationToken ct)
    {
        IReadOnlyList<PushOutcome> AllError() => chunk.Select(_ => PushOutcome.Error).ToList();

        try
        {
            var payload = chunk.Select(m => new
            {
                to = m.To,
                title = m.Title,
                body = m.Body,
                sound = "default",
                data = new { inboxId = m.InboxId, type = m.Type }
            });

            using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            using var request = new HttpRequestMessage(HttpMethod.Post, Url) { Content = content };
            request.Headers.Accept.ParseAdd("application/json");

            using var response = await _http.SendAsync(request, ct);
            var json = await response.Content.ReadAsStringAsync(ct);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Expo push failed with status {Status}", (int)response.StatusCode);
                return AllError();
            }

            using var doc = JsonDocument.Parse(json);

            if (!doc.RootElement.TryGetProperty("data", out var data)
                || data.ValueKind != JsonValueKind.Array
                || data.GetArrayLength() != chunk.Count)
                return AllError();

            var outcomes = new List<PushOutcome>(chunk.Count);

            foreach (var item in data.EnumerateArray())
            {
                var status = item.TryGetProperty("status", out var s) ? s.GetString() : null;

                if (status == "ok") { outcomes.Add(PushOutcome.Ok); continue; }

                var error = item.TryGetProperty("details", out var details)
                            && details.TryGetProperty("error", out var e)
                    ? e.GetString()
                    : null;

                outcomes.Add(error == "DeviceNotRegistered" ? PushOutcome.DeviceNotRegistered : PushOutcome.Error);
            }

            return outcomes;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            _logger.LogWarning(ex, "Expo push request failed");
            return AllError();
        }
    }
}