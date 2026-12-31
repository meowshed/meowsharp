namespace Shop;

public interface IOrderStore
{
    void Save(Order order);

    bool Remove(int id);
}
