using Microsoft.Extensions.Options;
using PrintFlow.Application.Documents;

namespace PrintFlow.Infrastructure.Documents;

/// <summary>Local-disk storage for rendered order documents, random file names (spec NFR-07),
/// mirroring <see cref="Orders.FileSystemArtworkStorage"/>.</summary>
public sealed class FileSystemDocumentStorage(IOptions<DocumentStorageOptions> options) : IDocumentStorage
{
    private readonly string _root = Path.GetFullPath(options.Value.RootPath);

    public async Task<string> SaveAsync(byte[] content, string extension, CancellationToken ct = default)
    {
        Directory.CreateDirectory(_root);
        var storageKey = $"{Guid.NewGuid():N}.{extension}";
        var path = Path.Combine(_root, storageKey);

        await File.WriteAllBytesAsync(path, content, ct);
        return storageKey;
    }

    public Task<Stream> OpenReadAsync(string storageKey, CancellationToken ct = default)
    {
        _ = ct;
        var fileName = Path.GetFileName(storageKey);
        var path = Path.Combine(_root, fileName);
        Stream stream = File.OpenRead(path);
        return Task.FromResult(stream);
    }
}
