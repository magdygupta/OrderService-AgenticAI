using Microsoft.Data.Sqlite;
using OrderService.Api.AgenticAI.Models;

namespace OrderService.Api.AgenticAI.Database;

public sealed partial class InMemoryOrderDatabase
{
    public async Task<OrderContext?> GetOrderContextAsync(string orderId)
    {
        await using var conn = await OpenReadOnlyConnectionAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT o.OrderId, o.Status,
                   COALESCE(SUM(p.UnitPrice * oi.Quantity * (1.0 - oi.DiscountPercent / 100.0)), 0) AS Total,
                   COALESCE(MAX(p.IsFragile), 0) AS HasFragile,
                   COALESCE(GROUP_CONCAT(DISTINCT p.Category), '') AS Categories
            FROM Orders o
            LEFT JOIN OrderItems oi ON oi.OrderId = o.OrderId
            LEFT JOIN Products p ON p.ProductId = oi.ProductId
            WHERE o.OrderId = @orderId
            GROUP BY o.OrderId, o.Status
            """;
        cmd.Parameters.AddWithValue("@orderId", orderId.Trim());

        await using var reader = await cmd.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return null;

        var categories = reader.GetString(4)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

        return new OrderContext(
            OrderId: reader.GetString(0),
            Status: reader.GetString(1),
            CalculatedTotal: Math.Round(Convert.ToDecimal(reader.GetDouble(2)), 2),
            HasFragileItems: reader.GetInt32(3) == 1,
            Categories: categories
        );
    }

    public async Task<CustomerContext?> GetCustomerContextByOrderAsync(string orderId)
    {
        await using var conn = await OpenReadOnlyConnectionAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT c.CustomerId, c.FullName, c.Tier,
                   (SELECT COUNT(*) FROM Orders o2 WHERE o2.CustomerId = c.CustomerId AND o2.Status = 'Refunded') AS RefundCount,
                   c.IsFlagged
            FROM Orders o
            JOIN Customers c ON c.CustomerId = o.CustomerId
            WHERE o.OrderId = @orderId
            """;
        cmd.Parameters.AddWithValue("@orderId", orderId.Trim());

        await using var reader = await cmd.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return null;

        return new CustomerContext(
            CustomerId: reader.GetInt32(0),
            FullName: reader.GetString(1),
            Tier: reader.GetString(2),
            RefundsLast90Days: reader.GetInt32(3),
            IsAccountFlagged: reader.GetInt32(4) == 1
        );
    }

    public async Task<SupplierContext?> GetSupplierContextAsync(int supplierId)
    {
        await using var conn = await OpenReadOnlyConnectionAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT s.SupplierId, s.Name, s.Country, s.Rating,
                   (SELECT COUNT(*) FROM Products p WHERE p.SupplierId = s.SupplierId) AS ActiveProducts
            FROM Suppliers s
            WHERE s.SupplierId = @supplierId
            """;
        cmd.Parameters.AddWithValue("@supplierId", supplierId);

        await using var reader = await cmd.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return null;

        return new SupplierContext(
            SupplierId: reader.GetInt32(0),
            Name: reader.GetString(1),
            Country: reader.GetString(2),
            Rating: Convert.ToDecimal(reader.GetDouble(3)),
            ActiveProductCount: reader.GetInt32(4)
        );
    }

    /// <summary>
    /// Atomically updates the order status to 'Refunded' if not already refunded,
    /// preventing concurrent double-refund race conditions (TOCTOU).
    /// </summary>
    public async Task<bool> TryMarkOrderRefundedAsync(string orderId)
    {
        await using var conn = new SqliteConnection(WriteConnectionString);
        await conn.OpenAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE Orders SET Status = 'Refunded' WHERE OrderId = @orderId AND Status != 'Refunded'";
        cmd.Parameters.AddWithValue("@orderId", orderId.Trim());
        return await cmd.ExecuteNonQueryAsync() == 1;
    }
}
