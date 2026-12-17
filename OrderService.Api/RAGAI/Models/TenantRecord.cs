namespace OrderService.Api.RAGAI.Models;

public sealed record TenantRecord(
    string TenantId,
    string TenantName,
    string? EmailId,
    DateOnly LeaseStart,
    DateOnly? LeaseEnd,
    DateOnly? IndexationDate,
    decimal AnnualRent,
    decimal CommonCost,
    decimal Heating);
