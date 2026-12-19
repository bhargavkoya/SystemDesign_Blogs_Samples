using PasteApi.Keys;
using PasteApi.Options;
using PasteApi.SelfTest;
using PasteApi.Services;
using PasteApi.Storage;

// `dotnet run -- --selftest` runs the in-process checks and exits; no HTTP involved.
if (Array.IndexOf(args, "--selftest") >= 0)
{
    return await Runner.RunAsync();
}

var builder = WebApplication.CreateBuilder(args);

var options = builder.Configuration.GetSection("Paste").Get<PasteOptions>() ?? new PasteOptions();
options.Validate();

var blobRoot = string.IsNullOrWhiteSpace(options.BlobRoot)
    ? Path.Combine(Path.GetTempPath(), "paste-api-blobs")
    : options.BlobRoot;

builder.Services.AddSingleton(options);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IKeySource, RandomKeySource>();
builder.Services.AddSingleton<IBlobStore>(sp => new FileBlobStore(blobRoot, sp.GetRequiredService<TimeProvider>()));
builder.Services.AddSingleton<MetadataStore>();
builder.Services.AddSingleton<PasteStats>();
builder.Services.AddSingleton<PasteService>();
builder.Services.AddSingleton<ExpiryJanitor>();
builder.Services.AddHostedService<ExpiryWorker>();
builder.Services.AddControllers();

var app = builder.Build();
app.MapControllers();
app.Run();
return 0;
