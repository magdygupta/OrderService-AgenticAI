namespace OrderService.Api.RAGAI.Models;

public sealed record TenantDocumentDetailRecord(
    string DocumentId,
    string TenantId,
    string DocumentName,
    string DocumentType,
    string FtpPath,
    string DocumentUniqueName,
    DateTimeOffset Period);
