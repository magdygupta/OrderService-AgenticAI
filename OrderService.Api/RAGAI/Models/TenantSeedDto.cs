namespace OrderService.Api.RAGAI.Models;

public record TenantSeedDto(
    string TenantId,
    string TenantName,
    string? EmailId,
    string LeaseStart,
    string? LeaseEnd,
    string? IndexationDate,
    decimal AnnualRent,
    decimal CommonCost,
    decimal Heating);
