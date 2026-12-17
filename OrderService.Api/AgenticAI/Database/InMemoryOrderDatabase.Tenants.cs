using OrderService.Api.RAGAI.Models;

namespace OrderService.Api.AgenticAI.Database;

public sealed partial class InMemoryOrderDatabase
{
    public async Task<List<TenantRecord>> GetAllTenantsAsync()
    {
        var list = new List<TenantRecord>();
        await using var conn = await OpenReadOnlyConnectionAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
        SELECT TenantId, TenantName, EmailId, LeaseStart, LeaseEnd, IndexationDate, AnnualRent, CommonCost, Heating
        FROM Tenants;
        """;

        using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(new TenantRecord(
                TenantId: reader.GetString(0),
                TenantName: reader.GetString(1),
                EmailId: reader.IsDBNull(2) ? null : reader.GetString(2),
                LeaseStart: DateOnly.Parse(reader.GetString(3)),
                LeaseEnd: reader.IsDBNull(4) ? null : DateOnly.Parse(reader.GetString(4)),
                IndexationDate: reader.IsDBNull(5) ? null : DateOnly.Parse(reader.GetString(5)),
                AnnualRent: Convert.ToDecimal(reader.GetDouble(6)),
                CommonCost: Convert.ToDecimal(reader.GetDouble(7)),
                Heating: Convert.ToDecimal(reader.GetDouble(8))
            ));
        }

        return list;
    }

    public async Task<List<TenantDocumentDetailRecord>> GetAllTenantDocumentsAsync()
    {
        var list = new List<TenantDocumentDetailRecord>();
        await using var conn = await OpenReadOnlyConnectionAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
        SELECT DocumentId, TenantId, DocumentName, DocumentType, FtpPath, DocumentUniqueName, Period
        FROM TenantDocumentDetails;
        """;

        using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var periodDate = DateOnly.Parse(reader.GetString(6));
            var periodOffset = new DateTimeOffset(periodDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));

            list.Add(new TenantDocumentDetailRecord(
                DocumentId: reader.GetString(0),
                TenantId: reader.GetString(1),
                DocumentName: reader.GetString(2),
                DocumentType: reader.GetString(3),
                FtpPath: reader.GetString(4),
                DocumentUniqueName: reader.GetString(5),
                Period: periodOffset
            ));
        }

        return list;
    }
}
