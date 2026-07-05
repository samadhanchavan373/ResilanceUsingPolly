namespace BulkHeadUsingPolly.Services
{
    using Microsoft.ApplicationInsights;
    using Microsoft.Extensions.Logging;
    using Polly;
    using Polly.CircuitBreaker;
    using Polly.RateLimiting;
    using Polly.Timeout;
    using System.Net;
    using System.Threading.RateLimiting;
    using System.Diagnostics;

    public record WeatherResult(string? Data, string CircuitState, string Message, double Time, string? ExceptionType = null);

    public class WeatherService
    {
        private readonly HttpClient _client;
        private readonly CircuitStateStore _circuitState;
        private readonly TelemetryClient _telemetryClient;

        public WeatherService(
            IHttpClientFactory factory,
            CircuitStateStore circuitState,
            TelemetryClient telemetryClient)
        {
            _client = factory.CreateClient("ResilientClient");
            _circuitState = circuitState;
            _telemetryClient = telemetryClient;
        }

        private static double ElapsedSeconds(Stopwatch watch) => Math.Round(watch.ElapsedMilliseconds / 1000.0, 2);

        private Dictionary<string, string> BuildTelemetryProperties(int seconds, Stopwatch watch)
        {
            return new Dictionary<string, string>
            {
                ["seconds"] = seconds.ToString(),
                ["elapsedSeconds"] = ElapsedSeconds(watch).ToString(),
                ["circuitState"] = _circuitState.State
            };
        }

        public async Task<WeatherResult> GetWeatherAsync(int seconds)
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
                    var failedProperties = BuildTelemetryProperties(seconds, watch);
                    failedProperties["statusCode"] = ((int)response.StatusCode).ToString();
                    _telemetryClient.TrackEvent("WeatherRequestFailedDownstream", failedProperties);

                    return new WeatherResult(null, _circuitState.State,
                        $"Downstream returned {(int)response.StatusCode}",
                        ElapsedSeconds(watch));
                }

                _telemetryClient.TrackEvent(
                    "WeatherRequestSucceeded",
                    BuildTelemetryProperties(seconds, watch),
                    new Dictionary<string, double> { ["ElapsedSeconds"] = ElapsedSeconds(watch) });

                return new WeatherResult(
                    await response.Content.ReadAsStringAsync(),
                    _circuitState.State,
                    "Success",
                    ElapsedSeconds(watch));
            }
            // CIRCUIT BREAKER - Catch this FIRST before other exceptions
            catch (BrokenCircuitException ex)
            {
                watch.Stop();
                Console.WriteLine($"[WeatherService] Circuit breaker is OPEN - request rejected immediately");

                var properties = BuildTelemetryProperties(seconds, watch);
                _telemetryClient.TrackEvent("CircuitBreakerRejected", properties);
                _telemetryClient.TrackException(ex, properties);

                return new WeatherResult(null, _circuitState.State,
                    "Circuit breaker is OPEN. Weather service is temporarily unavailable. Try again later.",
                    ElapsedSeconds(watch));
            }
            // BULKHEAD (Concurrency limiter)
            catch (RateLimiterRejectedException ex)
            {
                watch.Stop();
                Console.WriteLine($"[WeatherService] Rate limiter rejected - too many concurrent requests");

                var properties = BuildTelemetryProperties(seconds, watch);
                _telemetryClient.TrackEvent("ConcurrencyLimiterRejected", properties);
                _telemetryClient.TrackException(ex, properties);

                return new WeatherResult(null, _circuitState.State,
                    "Too many concurrent requests. Please slow down.",
                    ElapsedSeconds(watch));
            }
            // TIMEOUT - This means ALL retries exhausted with timeouts
            catch (Exception ex) when (ex is TimeoutRejectedException ||
                                       ex is OperationCanceledException ||
                                       ex is TaskCanceledException)
            {
                watch.Stop();
                Console.WriteLine($"[WeatherService] Request failed with timeout after all retries: {ex.GetType().Name}");

                var timeoutProperties = BuildTelemetryProperties(seconds, watch);
                _telemetryClient.TrackEvent("RequestTimedOutAfterRetries", timeoutProperties);
                _telemetryClient.TrackException(ex, timeoutProperties);

                return new WeatherResult(null, _circuitState.State,
                    "Request timed out after all retry attempts. The service took too long to respond.",
                    ElapsedSeconds(watch),
                    ex.GetType().Name);
            }
            // HTTP REQUEST EXCEPTION (connection issues, DNS, etc.)
            catch (HttpRequestException ex)
            {
                watch.Stop();
                Console.WriteLine($"[WeatherService] HttpRequestException after retries: {ex.Message}");

                _telemetryClient.TrackException(ex, BuildTelemetryProperties(seconds, watch));

                return new WeatherResult(null, _circuitState.State,
                    "Failed to reach weather service after retries.",
                    ElapsedSeconds(watch));
            }
            // UNEXPECTED ERRORS
            catch (Exception ex)
            {
                watch.Stop();
                Console.WriteLine($"[WeatherService] Unexpected error: {ex.GetType().Name} - {ex.Message}");

                _telemetryClient.TrackException(ex, BuildTelemetryProperties(seconds, watch));

                return new WeatherResult(null, _circuitState.State,
                    $"Unexpected error: {ex.GetType().Name}",
                    ElapsedSeconds(watch));
            }
        }
    }
}
