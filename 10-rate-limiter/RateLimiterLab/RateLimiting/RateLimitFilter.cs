using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace RateLimiterLab.RateLimiting;

/// <summary>
/// Global MVC resource filter. Resource filters run before model binding, so a rejected request is turned away
/// before the framework spends time deserializing its body.
/// </summary>
public sealed class RateLimitFilter(
    BucketStore store,
    LimiterMetrics metrics,
    IOptions<LimiterSettings> options,
    ILogger<RateLimitFilter> logger) : IAsyncResourceFilter
{
    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        LimiterSettings settings = options.Value;
        HttpContext http = context.HttpContext;
        EndpointMetadataCollection? metadata = http.GetEndpoint()?.Metadata;

        if (!settings.Enabled || metadata?.GetMetadata<SkipRateLimitAttribute>() is not null)
        {
            await next();
            return;
        }

        double cost = metadata?.GetMetadata<RateLimitCostAttribute>()?.Cost ?? settings.DefaultCost;
        string key = ClientKey(http);
        RateLimitDecision decision;

        try
        {
            decision = store.TryConsume(key, cost);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            // Decision 1: an endpoint whose cost exceeds the bucket is a deployment bug. Say so loudly and
            // return 500, never 429: a 429 with Retry-After would tell well-behaved clients to retry forever.
            logger.LogCritical(ex, "Endpoint cost {Cost} cannot be satisfied by a bucket of {Capacity}", cost, settings.Capacity);
            context.Result = new ObjectResult(new ProblemDetails { Status = 500, Title = "Rate limiter misconfigured" })
            {
                StatusCode = StatusCodes.Status500InternalServerError,
            };
            return;
        }
        catch (Exception ex) when (settings.FailOpen)
        {
            // Decision 2: if the limiter breaks, keep serving and count it. The opposite choice protects the
            // backend harder but turns a limiter bug into a full outage. Stripe's post recommends failing open.
            metrics.CountFailedOpen();
            logger.LogError(ex, "Rate limiter failed; admitting the request (fail-open)");
            await next();
            return;
        }

        if (!decision.Allowed)
        {
            // Retry-After is whole seconds (RFC 9110). Round up so the client never retries too early.
            long seconds = Math.Max(1, (long)Math.Ceiling(decision.RetryAfter.TotalSeconds));
            http.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);

            context.Result = new ObjectResult(new ProblemDetails
            {
                Status = StatusCodes.Status429TooManyRequests,
                Title = "Too many requests",
                Detail = $"Retry after {seconds} s.",
            })
            {
                StatusCode = StatusCodes.Status429TooManyRequests,
            };
            return;
        }

        http.Response.Headers["X-RateLimit-Remaining"] = Math.Floor(decision.Remaining).ToString(CultureInfo.InvariantCulture);
        await next();
    }

    // Stand-in for an authenticated identity (API key, deploy token, user id). A header is spoofable;
    // in a real service derive the key from a validated credential and use the IP only as the fallback.
    private static string ClientKey(HttpContext http)
    {
        string? id = http.Request.Headers["X-Client-Id"];

        if (!string.IsNullOrWhiteSpace(id) && id.Length <= 64)
        {
            return "id:" + id;
        }

        return "ip:" + (http.Connection.RemoteIpAddress?.ToString() ?? "unknown");
    }
}
