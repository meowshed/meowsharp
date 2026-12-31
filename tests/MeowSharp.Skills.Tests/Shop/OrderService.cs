namespace Shop;

public sealed class OrderService(IOrderStore store)
{
    public void Submit(Order order)
    {
        order.PaidAt = DateTime.Now;
        store.Save(order);
    }

    public bool Cancel(int id)
    {
        try
        {
            return store.Remove(id);
        }
        catch (InvalidOperationException)
        {
        }

        return false;
    }

    private static decimal Round(decimal value) => Math.Round(value, 2);
}

public static class OrderPrinter
{
    public static string Print(Order? order)
    {
        int unused;
        return order is null ? string.Empty : $"{order.Id}: {order.Total}";
    }
}
