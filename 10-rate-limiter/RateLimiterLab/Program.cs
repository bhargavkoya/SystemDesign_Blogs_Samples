using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using RateLimiterLab.RateLimiting;
using RateLimiterLab.SelfTest;

// "dotnet run -- --selftest" runs the deterministic checks and the concurrency check, then exits.
if (args.Contains("--selftest"))
{
    return SelfTests.Run();
}

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddOptions<LimiterSettings>()
    .Bind(builder.Configuration.GetSection("Limiter"))
    .Validate(s => s.IsValid(out _), "Limiter settings are invalid: every number must be positive and DefaultCost must not exceed Capacity.")
    .ValidateOnStart();

builder.Services.AddSingleton<IClock, MonotonicClock>();
builder.Services.AddSingleton<LimiterMetrics>();
builder.Services.AddSingleton(sp => new BucketStore(
    sp.GetRequiredService<IOptions<LimiterSettings>>().Value,
    sp.GetRequiredService<IClock>(),
    sp.GetRequiredService<LimiterMetrics>()));
builder.Services.AddSingleton<RateLimitFilter>();
builder.Services.AddHostedService<BucketSweeper>();

builder.Services.AddControllers(mvc => mvc.Filters.AddService<RateLimitFilter>());

// The built-in limiter, partitioned per client id, for the side-by-side endpoint.
builder.Services.AddRateLimiter(limiter =>
{
    limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    limiter.AddPolicy("builtin", http =>
        RateLimitPartition.GetTokenBucketLimiter(
            http.Request.Headers["X-Client-Id"].ToString() is { Length: > 0 } id ? id : "anonymous",
            _ => new TokenBucketRateLimiterOptions
            {
                TokenLimit = 20,
                TokensPerPeriod = 5,
                ReplenishmentPeriod = TimeSpan.FromSeconds(1),
                QueueLimit = 0,
                AutoReplenishment = true,
            }));
});

WebApplication app = builder.Build();

// A disabled limiter admits everything and looks perfectly healthy. Make that state impossible to miss.
if (!app.Services.GetRequiredService<IOptions<LimiterSettings>>().Value.Enabled)
{
    app.Logger.LogCritical("Rate limiting is DISABLED (Limiter:Enabled=false). Every request is admitted.");
}

app.UseRateLimiter();
app.MapControllers();
app.Run();

return 0;
