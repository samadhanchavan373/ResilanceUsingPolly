using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http.Json;

// Test Concurrency Limiter
var handler = new HttpClientHandler
{
    ServerCertificateCustomValidationCallback = (message, cert, chain, errors) => true
};

using var httpClient = new HttpClient(handler);
var url = "https://localhost:44347/api/weather?seconds=2";

Console.WriteLine("🚀 Sending 10 concurrent requests to test concurrency limiter...");
Console.WriteLine("Expected: 5 requests succeed (take ~2s each), 5 rejected immediately");
Console.WriteLine();

var statuses = new ConcurrentDictionary<string, int>();
statuses.TryAdd("SUCCESS", 0);
statuses.TryAdd("REJECTED", 0);

Task.Delay(10000).Wait();
var tasks = new List<Task>();   
// Launch 10 requests simultaneously
for (int i = 1; i <= 10; i++)
{
    int requestId = i;
    var task = Task.Run(async () =>
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var response = await httpClient.GetFromJsonAsync<WeatherResponse>(url);
            sw.Stop();

            var status = response?.Message?.Contains("concurrent") == true
                ? "REJECTED"
                : "SUCCESS";

            // ✅ CORRECT WAY - Thread-safe increment using AddOrUpdate
            statuses.AddOrUpdate(
                status,           // key
                1,                // value if key doesn't exist
                (key, oldValue) => oldValue + 1  // increment if key exists
            );
        }
        catch (Exception ex)
        {
            sw.Stop();
        }
    });
    tasks.Add(task);

}

await Task.WhenAll(tasks);


Console.WriteLine();
Console.WriteLine("SUMMARY:");


Console.WriteLine($"Succeeded: {statuses["SUCCESS"]}");
Console.WriteLine($"Rejected : {statuses["REJECTED"]}");

// Response model
public record WeatherResponse(string? Data, string CircuitState, string Message, double Time);