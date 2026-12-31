namespace Shop;

public sealed class Checkout(OrderService service)
{
    public string Run(Order order)
    {
        service.Submit(order);
        return order.PaidAt is null ? "" : OrderPrinter.Print(order);
    }

    public static decimal Total(IEnumerable<Order> orders, decimal discount)
    {
        var sum = 0m;
        foreach (var order in orders)
        {
            sum += order.Total * (1 - discount);
        }

        return sum;
    }
}
