namespace BulkHeadUsingPolly.Services
{
    using Microsoft.Extensions.Logging;
    using Polly;
    using Polly.CircuitBreaker;
    using Polly.RateLimiting;
    using Polly.Timeout;
    using System.Net;
    using System.Threading.RateLimiting;
    using System.Diagnostics;

    public class WeatherService
    {
        private readonly HttpClient _client;
        private readonly CircuitStateStore _circuitState;

        public WeatherService(
            IHttpClientFactory factory,
            CircuitStateStore circuitState)
        {
            _client = factory.CreateClient("ResilientClient");
            _circuitState = circuitState;
        }

        public async Task<object> GetWeatherAsync(int seconds)
        {
            var watch = Stopwatch.StartNew();

            try
            {
                Console.WriteLine($"[WeatherService] Starting request to delay/{seconds}...");

                var response = await _client.GetAsync(
                    $"https://postman-echo.com/delay/{seconds}");

                watch.Stop();

                Console.WriteLine($"[WeatherService] Request completed in {watch.ElapsedMilliseconds}ms with status {response.StatusCode}");

                // Explicit handling of HTTP failures (5xx)
                if (!response.IsSuccessStatusCode)
                {
                    return new
                    {
                        data = (string?)null,
                        circuitState = _circuitState.State,
                        message = $"Downstream returned {(int)response.StatusCode}",
                        time = Math.Round(watch.ElapsedMilliseconds / 1000.0, 2)
                    };
                }

                return new
                {
                    data = await response.Content.ReadAsStringAsync(),
                    circuitState = _circuitState.State,
                    message = "Success",
                    time = Math.Round(watch.ElapsedMilliseconds / 1000.0, 2)
                };
            }
            // 🔌 CIRCUIT BREAKER - Catch this FIRST before other exceptions
            catch (BrokenCircuitException ex)
            {
                watch.Stop();
                Console.WriteLine($"[WeatherService] ❌ Circuit breaker is OPEN - request rejected immediately");

                return new
                {
                    data = (string?)null,
                    circuitState = _circuitState.State,
                    message = "Circuit breaker is OPEN. Weather service is temporarily unavailable. Try again later.",
                    time = Math.Round(watch.ElapsedMilliseconds / 1000.0, 2)
                };
            }
            // 🧱 BULKHEAD (Concurrency limiter)
            catch (RateLimiterRejectedException ex)
            {
                watch.Stop();
                Console.WriteLine($"[WeatherService] ❌ Rate limiter rejected - too many concurrent requests");

                return new
                {
                    data = (string?)null,
                    circuitState = _circuitState.State,
                    message = "Too many concurrent requests. Please slow down.",
                    time = Math.Round(watch.ElapsedMilliseconds / 1000.0, 2)
                };
            }
            // ⏱️ TIMEOUT - This means ALL retries exhausted with timeouts
            catch (Exception ex) when (ex is TimeoutRejectedException ||
                                       ex is OperationCanceledException ||
                                       ex is TaskCanceledException)
            {
                watch.Stop();
                Console.WriteLine($"[WeatherService] ❌ Request failed with timeout after all retries: {ex.GetType().Name}");

                return new
                {
                    data = (string?)null,
                    circuitState = _circuitState.State,
                    message = "Request timed out after all retry attempts. The service took too long to respond.",
                    time = Math.Round(watch.ElapsedMilliseconds / 1000.0, 2),
                    exceptionType = ex.GetType().Name
                };
            }
            // 🔁 HTTP REQUEST EXCEPTION (connection issues, DNS, etc.)
            catch (HttpRequestException ex)
            {
                watch.Stop();
                Console.WriteLine($"[WeatherService] ❌ HttpRequestException after retries: {ex.Message}");

                return new
                {
                    data = (string?)null,
                    circuitState = _circuitState.State,
                    message = "Failed to reach weather service after retries.",
                    time = Math.Round(watch.ElapsedMilliseconds / 1000.0, 2)
                };
            }
            // ❌ UNEXPECTED ERRORS
            catch (Exception ex)
            {
                watch.Stop();
                Console.WriteLine($"[WeatherService] ❌ Unexpected error: {ex.GetType().Name} - {ex.Message}");

                return new
                {
                    data = (string?)null,
                    circuitState = _circuitState.State,
                    message = $"Unexpected error: {ex.GetType().Name}",
                    time = Math.Round(watch.ElapsedMilliseconds / 1000.0, 2)
                };
            }
        }
    }
}