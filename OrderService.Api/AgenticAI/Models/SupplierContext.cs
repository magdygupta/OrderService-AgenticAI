namespace OrderService.Api.AgenticAI.Models;

public record SupplierContext(
    int SupplierId,
    [property: PiiField("Suppliers.Name")] string Name,
    string Country,
    decimal Rating,
    int ActiveProductCount);
