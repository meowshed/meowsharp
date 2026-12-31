namespace Shop;

public sealed class Order(int id, decimal total)
{
    public int Id { get; } = id;

    public decimal Total { get; } = total;

    public DateTime? PaidAt { get; set; }
}
