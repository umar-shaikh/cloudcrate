namespace CloudCrate.Application.Options;

public sealed class CatalogOptions
{
    public const string SectionName = "CloudCrate:Catalog";

    public string ImageRegistry { get; set; } = "ghcr.io/your-org";
}
