namespace OrderService.Api.AgenticAI.Models;

[AttributeUsage(AttributeTargets.Property)]
public sealed class PiiFieldAttribute(string catalogKey) : Attribute
{
    public string CatalogKey { get; } = catalogKey;
}
