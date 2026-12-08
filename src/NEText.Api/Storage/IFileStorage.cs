namespace NEText.Api.Storage;

public interface IFileStorage
{
    Task SaveAsync(string key, byte[] content);

    Stream? OpenRead(string key);

    void Delete(string key);
}
