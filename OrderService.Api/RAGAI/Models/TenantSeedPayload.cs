namespace OrderService.Api.RAGAI.Models;

public record TenantSeedPayload(
    List<TenantSeedDto> Tenants,
    List<TenantDocumentDetailSeedDto> TenantDocumentDetails);
