namespace NEText.Api.Storage;

public class LocalFileStorage : IFileStorage
{
    private readonly string _root;

    public LocalFileStorage(IConfiguration configuration, IWebHostEnvironment environment)
    {
        _root = Path.GetFullPath(configuration["Storage:Path"] ?? "uploads", environment.ContentRootPath);
        Directory.CreateDirectory(_root);
    }

    public async Task SaveAsync(string key, byte[] content)
    {
        await File.WriteAllBytesAsync(PathFor(key), content);
    }

    public Stream? OpenRead(string key)
    {
        var path = PathFor(key);
        return File.Exists(path) ? File.OpenRead(path) : null;
    }

    public void Delete(string key)
    {
        File.Delete(PathFor(key));
    }

    private string PathFor(string key)
    {
        var path = Path.GetFullPath(key, _root);
        if (!path.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new ArgumentException($"Invalid storage key '{key}'.", nameof(key));
        }
        return path;
    }
}
