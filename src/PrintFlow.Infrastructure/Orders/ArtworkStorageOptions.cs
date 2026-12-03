namespace PrintFlow.Infrastructure.Orders;

public sealed class ArtworkStorageOptions
{
    public const string SectionName = "ArtworkStorage";

    /// <summary>Root directory for artwork files; not under any public web root (spec section 2/NFR-07).</summary>
    public string RootPath { get; set; } = "artworks";
}

