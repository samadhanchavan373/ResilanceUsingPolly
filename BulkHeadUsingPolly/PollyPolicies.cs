using Polly.Extensions.Http;
using Polly.Timeout;
using Polly;

namespace BulkHeadUsingPolly
{
    public static class PollyPolicies
    {
        // 1️⃣ Retry Policy
        public static IAsyncPolicy<HttpResponseMessage> RetryPolicy =
            HttpPolicyExtensions
                .HandleTransientHttpError()
                .WaitAndRetryAsync(
                    retryCount: 3,
                    sleepDurationProvider: retry => TimeSpan.FromSeconds(Math.Pow(2, retry))
                );

        // 2️⃣ Timeout Policy
        public static IAsyncPolicy<HttpResponseMessage> TimeoutPolicy =
            Policy.TimeoutAsync<HttpResponseMessage>(
                TimeSpan.FromSeconds(3),
                TimeoutStrategy.Pessimistic);

        // 3️⃣ Circuit Breaker Policy
        public static IAsyncPolicy<HttpResponseMessage> CircuitBreakerPolicy =
            HttpPolicyExtensions
                .HandleTransientHttpError()
                .CircuitBreakerAsync(
                    handledEventsAllowedBeforeBreaking: 3,
                    durationOfBreak: TimeSpan.FromSeconds(30)
                );

        // 4️⃣ Bulkhead Policy
        public static IAsyncPolicy<HttpResponseMessage> BulkheadPolicy =
            Policy.BulkheadAsync<HttpResponseMessage>(
                maxParallelization: 5,
                maxQueuingActions: 10);
    }
}
