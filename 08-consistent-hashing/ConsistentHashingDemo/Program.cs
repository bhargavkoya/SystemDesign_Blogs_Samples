using ConsistentHashingDemo.Hashing;

var builder = WebApplication.CreateBuilder(args);

// The virtual-node count is the one number that decides balance vs memory, so it lives in configuration.
// Fail at startup on a bad value instead of building a lopsided ring and finding out in production.
var virtualNodes = builder.Configuration.GetValue("Ring:VirtualNodes", 200);
if (virtualNodes is < 1 or > 2_000)
{
    throw new InvalidOperationException($"Ring:VirtualNodes must be between 1 and 2000, got {virtualNodes}.");
}

// One ring for the whole process. It is safe to share: reads are lock-free, writes swap a snapshot.
builder.Services.AddSingleton(new HashRing(virtualNodes));
builder.Services.AddControllers();

var app = builder.Build();

app.MapControllers();

app.Run();
