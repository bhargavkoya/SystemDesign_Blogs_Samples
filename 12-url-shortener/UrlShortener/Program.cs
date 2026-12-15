using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using UrlShortener;
using UrlShortener.Allocation;
using UrlShortener.Options;
using UrlShortener.Storage;

// dotnet run -- --selftest   runs the scenarios in SelfTest.cs and exits.
if (args.Contains("--selftest"))
{
    return await SelfTest.RunAsync();
}

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<ShortenerOptions>(builder.Configuration.GetSection(ShortenerOptions.SectionName));
builder.Services.AddSingleton<ShortenerOptions>(sp => sp.GetRequiredService<IOptions<ShortenerOptions>>().Value);

// The allocator and the store are shared state. In production both live outside the process.
builder.Services.AddSingleton<IBlockAllocator, InMemoryBlockAllocator>();
builder.Services.AddSingleton<IUrlStore, InMemoryUrlStore>();

// One generator per instance: it keeps the leased block in memory.
builder.Services.AddSingleton<CodeGenerator>(sp =>
    new CodeGenerator(sp.GetRequiredService<IBlockAllocator>(), sp.GetRequiredService<ShortenerOptions>().BlockSize));

builder.Services.AddControllers();

var app = builder.Build();
app.MapControllers();
app.Run();
return 0;
