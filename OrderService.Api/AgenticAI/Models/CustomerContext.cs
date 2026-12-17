namespace OrderService.Api.AgenticAI.Models;

public record CustomerContext(
    int CustomerId,
    [property: PiiField("Customers.FullName")] string FullName,
    string Tier,
    int RefundsLast90Days,
    bool IsAccountFlagged);
