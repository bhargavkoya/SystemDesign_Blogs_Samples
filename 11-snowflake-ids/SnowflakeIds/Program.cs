using System.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using SnowflakeIds;
using SnowflakeIds.Ids;

if (args.Contains("--selftest"))
{
    return SelfTest.Run();
}

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddOptions<SnowflakeOptions>()
    .Bind(builder.Configuration.GetSection(SnowflakeOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddSingleton<IClock, SystemClock>();
builder.Services.AddSingleton<ILeaseStore>(sp =>
    new FileLeaseStore(sp.GetRequiredService<IOptions<SnowflakeOptions>>().Value.LeaseFile));
builder.Services.AddSingleton<SnowflakeGenerator>();
builder.Services.AddControllers();

var app = builder.Build();

// Build the generator now, not on the first request, so a bad lease or a bad clock stops the process at startup.
app.Services.GetRequiredService<SnowflakeGenerator>();

app.MapControllers();
app.Run();
return 0;
