namespace OrderService.Api.RAGAI.Models;

public record TenantDocumentDetailSeedDto(
    string DocumentId,
    string TenantId,
    string? DocumentName,
    string DocumentType,
    string FtpPath,
    string DocumentUniqueName,
    string? Period,
    string? SampleText);
