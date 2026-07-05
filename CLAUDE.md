# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this repo is

A learning/demo project for resilience patterns (bulkhead/concurrency limiting, circuit breaker, retry, timeout) in ASP.NET Core using Polly v8's new resilience pipeline API. It is a solution (`BulkHeadUsingPolly.sln`) with two projects:

- **`BulkHeadUsingPolly/`** — the ASP.NET Core Web API (net8.0) that exposes the resilience-wrapped endpoint.
- **`ConcurancyTest/`** — a standalone console app (not a unit test project) that fires 10 concurrent HTTP requests at the running API to manually observe the concurrency limiter in action.

## Commands

Build and run from the solution root:

```
dotnet build
dotnet run --project BulkHeadUsingPolly
```

Run via the `https` launch profile (Swagger UI opens automatically) so the port matches what `ConcurancyTest` expects:

```
dotnet run --project BulkHeadUsingPolly --launch-profile https
```

There is no automated test suite (no xUnit/NUnit project). Verification is manual:

1. Start `BulkHeadUsingPolly` (must be listening on `https://localhost:44347`, the IIS Express SSL port from `launchSettings.json` — `ConcurancyTest/Program.cs` hardcodes this URL).
2. In a second terminal, run `dotnet run --project ConcurancyTest`. It waits 10s, then fires 10 concurrent requests to `/api/weather?seconds=2` and prints how many succeeded vs. were rejected by the concurrency limiter (expected: 5 succeed, 5 rejected).

## Architecture

### Resilience pipeline (the core of this repo)

Everything is wired up in `BulkHeadUsingPolly/Program.cs` via `AddHttpClient("ResilientClient").AddResilienceHandler(...)`. This is the **new** Polly v8 / `Microsoft.Extensions.Http.Resilience` pipeline API — policies are added to a single pipeline builder, not composed as separate `IAsyncPolicy` objects.

Policy order matters and is called out explicitly in comments in `Program.cs`: the **first policy added is the outermost**. Execution flow is:

```
Concurrency Limiter → Circuit Breaker → Retry → Timeout → actual HTTP call
```

- **Concurrency limiter** (`AddConcurrencyLimiter(5)`) acts as the bulkhead — this is what `ConcurancyTest` exercises.
- **Circuit breaker** opens on 5xx, `HttpRequestException`, or timeout-related exceptions; state transitions (`OnOpened`/`OnHalfOpened`/`OnClosed`) are mirrored into the singleton `CircuitStateStore` so the current state can be surfaced in API responses.
- **Retry** does 1 retry (2 total attempts) with a constant 2s delay, on timeouts and 5xx.
- **Timeout** is 3s and is innermost (closest to the actual HTTP call).

`WeatherService.GetWeatherAsync` (in `Services/WeatherService.cs`) calls `https://postman-echo.com/delay/{seconds}` (a real external endpoint used to simulate variable latency) through this pipeline and catches the resulting exceptions in a specific, meaningful order: `BrokenCircuitException` (circuit breaker) → `RateLimiterRejectedException` (bulkhead rejection) → timeout-family exceptions → `HttpRequestException` → generic fallback. Each branch returns a structured object with `data`, `circuitState`, `message`, and elapsed `time`.

The single endpoint is `GET /api/weather?seconds={n}`, defined in `Controllers/WeatherForecastController.cs` (note: the file is named `WeatherForecastController.cs` but the class inside is `WeatherController`, routed at `api/weather`).

### Legacy/unused code — do not assume it's wired up

- **`PollyPolicies.cs`** defines a set of classic Polly v7-style `IAsyncPolicy<HttpResponseMessage>` statics (`RetryPolicy`, `TimeoutPolicy`, `CircuitBreakerPolicy`, `BulkheadPolicy` using the old `Polly.Bulkhead` API). These are **not referenced anywhere** — they exist for comparison against the new pipeline approach in `Program.cs`. If updating resilience behavior, change `Program.cs`, not this file.
- **`appsettings.json`**'s `ResiliencePolicies` section (with `OrderProcessing`/`OrderQuery`/`PaymentProcessing` sub-configs) is **not read or bound anywhere in the code**. All actual policy values are hardcoded in `Program.cs`. Don't assume changing this JSON has any effect.

##instructions
1 Always ask for permission while running commands on terminal
2 Make changes locally only — never commit or push. The user reviews and commits changes manually.
3 Never run the database commands.
