namespace PrintFlow.Application.Documents;

/// <summary>Storage for rendered order documents (spec NFR-07/NFR-08), mirroring <see cref="Orders.IArtworkStorage"/>.</summary>
public interface IDocumentStorage
{
    Task<string> SaveAsync(byte[] content, string extension, CancellationToken ct = default);

    Task<Stream> OpenReadAsync(string storageKey, CancellationToken ct = default);
}
