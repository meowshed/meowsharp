namespace Shop;

public sealed class MemoryStore : IOrderStore
{
    private readonly Dictionary<int, Order> _orders = [];

    public void Save(Order order) => _orders[order.Id] = order;

    public bool Remove(int id) => _orders.Remove(id);
}
