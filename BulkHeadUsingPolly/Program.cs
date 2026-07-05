using Polly;
using BulkHeadUsingPolly;
using Microsoft.ApplicationInsights;
using Microsoft.Extensions.Http.Resilience;
using BulkHeadUsingPolly.Services;
using Polly.Timeout;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.local.json", optional: true, reloadOnChange: true);

// Reads APPLICATIONINSIGHTS_CONNECTION_STRING from the environment;
// no-ops silently when it's unset, so the app runs fine without it.
builder.Services.AddApplicationInsightsTelemetry();

builder.Services.AddHttpClient("ResilientClient")
    .ConfigureHttpClient(c => c.Timeout = Timeout.InfiniteTimeSpan)
    .AddResilienceHandler("default", (pipeline, context) =>
    {
        var circuitStore =
            context.ServiceProvider.GetRequiredService<CircuitStateStore>();
        var telemetryClient =
            context.ServiceProvider.GetRequiredService<TelemetryClient>();

        // IMPORTANT: Policies are added in the order they wrap each other
        // The FIRST added policy is the OUTERMOST
        // Execution flow: Concurrency → Circuit → Retry → Timeout → HTTP Call

        // 4️ CONCURRENCY LIMITER (outermost - added first)
        pipeline.AddConcurrencyLimiter(5);

        // 3️ CIRCUIT BREAKER
        pipeline.AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
        {
            FailureRatio = 0.5,
            MinimumThroughput = 5,
            BreakDuration = TimeSpan.FromSeconds(120),
            SamplingDuration = TimeSpan.FromSeconds(90),

            ShouldHandle = args =>
            {
                // Count timeouts as failures
                if (args.Outcome.Exception is TimeoutRejectedException ||
                    args.Outcome.Exception is OperationCanceledException ||
                    args.Outcome.Exception is TaskCanceledException)
                {
                    Console.WriteLine("[Circuit Breaker] Counting timeout as failure");
                    return ValueTask.FromResult(true);
                }

                // Count HttpRequestException as failures
                if (args.Outcome.Exception is HttpRequestException)
                {
                    Console.WriteLine("[Circuit Breaker] Counting HttpRequestException as failure");
                    return ValueTask.FromResult(true);
                }

                // Count HTTP 5xx as failures
                if (args.Outcome.Result is HttpResponseMessage response &&
                    (int)response.StatusCode >= 500)
                {
                    Console.WriteLine($"[Circuit Breaker] Counting {response.StatusCode} as failure");
                    return ValueTask.FromResult(true);
                }

                return ValueTask.FromResult(false);
            },

            OnOpened = args =>
            {
                Console.WriteLine("🔴 [Circuit Breaker] Circuit OPENED - blocking requests for 120 seconds");
                circuitStore.SetOpen();
                telemetryClient.TrackEvent("CircuitBreakerOpened");
                return ValueTask.CompletedTask;
            },
            OnHalfOpened = _ =>
            {
                Console.WriteLine("🟡 [Circuit Breaker] Circuit HALF-OPEN - testing with trial request");
                circuitStore.SetHalfOpen();
                telemetryClient.TrackEvent("CircuitBreakerHalfOpened");
                return ValueTask.CompletedTask;
            },
            OnClosed = _ =>
            {
                Console.WriteLine("🟢 [Circuit Breaker] Circuit CLOSED - normal operation resumed");
                circuitStore.SetClosed();
                telemetryClient.TrackEvent("CircuitBreakerClosed");
                return ValueTask.CompletedTask;
            }
        });

        // 2️ RETRY POLICY (wraps the timeout)
        pipeline.AddRetry(new HttpRetryStrategyOptions
        {
            MaxRetryAttempts = 1, // 1 retry = 2 total attempts
            Delay = TimeSpan.FromSeconds(2),
            BackoffType = DelayBackoffType.Constant,

            ShouldHandle = args =>
            {
                // Retry on timeouts
                if (args.Outcome.Exception is TimeoutRejectedException ||
                    args.Outcome.Exception is OperationCanceledException ||
                    args.Outcome.Exception is TaskCanceledException)
                {
                    Console.WriteLine("⚠️ [Retry] Timeout detected - will retry");
                    return ValueTask.FromResult(true);
                }

                // Retry on HTTP 5xx
                if (args.Outcome.Result is HttpResponseMessage response &&
                    (int)response.StatusCode >= 500)
                {
                    Console.WriteLine($"⚠️ [Retry] {response.StatusCode} detected - will retry");
                    return ValueTask.FromResult(true);
                }

                return ValueTask.FromResult(false);
            },

            OnRetry = args =>
            {
                Console.WriteLine($"🔄 [Retry] Starting retry attempt {args.AttemptNumber} after {args.RetryDelay.TotalSeconds}s delay");
                telemetryClient.TrackEvent("RetryAttempted", new Dictionary<string, string>
                {
                    ["AttemptNumber"] = args.AttemptNumber.ToString(),
                    ["RetryDelaySeconds"] = args.RetryDelay.TotalSeconds.ToString()
                });
                return ValueTask.CompletedTask;
            }
        });

        // 1️ TIMEOUT POLICY (innermost - closest to HTTP call, added last)
        pipeline.AddTimeout(new TimeoutStrategyOptions
        {
            Timeout = TimeSpan.FromSeconds(3),
            OnTimeout = args =>
            {
                Console.WriteLine("⏱️ [Timeout] Request exceeded 3 seconds - timing out");
                telemetryClient.TrackEvent("RequestTimedOut");
                return ValueTask.CompletedTask;
            }
        });
    });

builder.Services.AddScoped<WeatherService>();
builder.Services.AddSingleton<CircuitStateStore>();

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseAuthorization();
app.MapControllers();

app.Run();