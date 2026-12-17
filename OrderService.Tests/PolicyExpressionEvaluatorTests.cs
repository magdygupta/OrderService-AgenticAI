using System.Globalization;
using System.Text.Json;
using OrderService.Api.AgenticAI.Models;
using OrderService.Api.AgenticAI.Security;
using Xunit;

namespace OrderService.Tests;

public sealed class PolicyExpressionEvaluatorTests
{
    private static PolicyEvaluationEnvelope BuildEnvelope(
        decimal amount,
        string orderStatus = "Delivered",
        decimal orderTotal = 1500m,
        bool hasFragile = false,
        List<string>? categories = null,
        string customerTier = "Gold",
        bool isFlagged = false)
    {
        var jsonAmount = JsonDocument.Parse(amount.ToString(CultureInfo.InvariantCulture)).RootElement;

        return new PolicyEvaluationEnvelope(
            Operator: new OperatorContext("mangaldeepgupta@outlook.com", "Supervisor", 1000m),
            Args: new Dictionary<string, object?> { ["amount"] = jsonAmount },
            Order: new OrderContext("ORD-1002", orderStatus, orderTotal, hasFragile, categories ?? ["Homeware"]),
            Customer: new CustomerContext(2, "Priya Verma", customerTier, 0, isFlagged)
        );
    }

    [Fact]
    public void Evaluate_AutoBlock_WhenAmountExceedsOrderTotal()
    {
        var env = BuildEnvelope(amount: 1600m, orderTotal: 1500m);
        Assert.True(PolicyExpressionEvaluator.Evaluate("Args.amount > Order.CalculatedTotal", env));
    }

    [Fact]
    public void Evaluate_RequireFraudApproval_WhenCustomerIsFlagged()
    {
        var env = BuildEnvelope(amount: 50m, isFlagged: true);
        Assert.True(PolicyExpressionEvaluator.Evaluate("Customer.IsAccountFlagged == true", env));
    }

    [Fact]
    public void Evaluate_RequireSupervisorApproval_ForFragileItemsOver250()
    {
        var fragileOver250 = BuildEnvelope(amount: 300m, hasFragile: true);
        var fragileUnder250 = BuildEnvelope(amount: 200m, hasFragile: true);

        const string expr = "Order.HasFragileItems == true && Args.amount > 250";
        Assert.True(PolicyExpressionEvaluator.Evaluate(expr, fragileOver250));
        Assert.False(PolicyExpressionEvaluator.Evaluate(expr, fragileUnder250));
    }

    [Fact]
    public void Evaluate_RequireFinanceDirector_ForVipElectronicsOver1000()
    {
        var vipElectronics = BuildEnvelope(
            amount: 1200m,
            customerTier: "VIP",
            categories: ["Electronics", "Homeware"]);

        const string expr = "Customer.Tier == \"VIP\" && Order.Categories contains \"Electronics\" && Args.amount > 1000";
        Assert.True(PolicyExpressionEvaluator.Evaluate(expr, vipElectronics));
    }
}