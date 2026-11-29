namespace ConsistentHashingDemo.Hashing;

/// <summary>
/// The naive router: serverIndex = hash(key) % serverCount.
/// It exists in this project only as the baseline the ring is measured against.
/// </summary>
public sealed class ModuloRouter
{
    private readonly string[] _servers;

    public ModuloRouter(IEnumerable<string> servers)
    {
        _servers = servers.ToArray();
        if (_servers.Length == 0)
        {
            throw new ArgumentException("At least one server is required.", nameof(servers));
        }
    }

    public string GetServer(string key) =>
        _servers[(int)(KeyHasher.Hash64(key) % (ulong)_servers.Length)];
}
