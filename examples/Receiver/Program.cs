using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Avatcado;

var fixtures = JsonSerializer.Deserialize<JsonElement>(
    await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "contract-v1.json")));
var secret = fixtures.GetProperty("webhook_secret").GetString()!;
var inbox = new DemoInbox();
foreach (var item in fixtures.GetProperty("cases").EnumerateArray())
{
    if (!item.TryGetProperty("callbacks", out var callbacks)) continue;
    foreach (var callback in callbacks.EnumerateArray())
    {
        var body = Encoding.UTF8.GetBytes(callback.GetProperty("body").GetString()!);
        var headers = callback.GetProperty("headers").Deserialize<Dictionary<string, string>>()!;
        // The example uses fixture time. In a deployed receiver always use the current clock.
        var instant = DateTimeOffset.FromUnixTimeSeconds(
            long.Parse(headers["x-avatcado-timestamp"], CultureInfo.InvariantCulture));
        var verified = WebhookVerifier.Verify(body, headers, secret, now: instant);
        inbox.Accept(verified);
        inbox.Accept(verified);
    }
}
if (inbox.Count != 3) throw new InvalidOperationException("The receiver lost an event or applied a duplicate.");
Console.WriteLine("Three unique job and batch events accepted.");

// In production, persist the unique identity and pending work in one durable transaction.
internal sealed class DemoInbox
{
    private readonly ConcurrentDictionary<string, WebhookEvent> _received = new();
    public int Count => _received.Count;

    public void Accept(WebhookEvent callback)
    {
        var key = callback switch
        {
            ValidationCompletedEvent complete => "job/" + complete.Meta.RequestId,
            ValidationFailedEvent failed => "job/" + failed.Meta.RequestId,
            BatchCompletedEvent batch => "batch/" + batch.Data.BatchId,
            _ => null
        };
        if (key is not null) _received.TryAdd(key, callback);
    }
}
