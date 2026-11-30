namespace FreakyKit.Forge.Samples.EFCore.Data;

// EF Core entities. These are the shapes stored in the database. They are never
// returned from an endpoint directly; every endpoint projects them into a DTO.

public class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";

    // Mapped as an owned type, so its columns live in the Customers table.
    public Address Address { get; set; } = new();

    // Columns that exist in the table but must never reach the API.
    // A projection simply does not SELECT them.
    public string PasswordHash { get; set; } = "";
    public string InternalNotes { get; set; } = "";

    public List<Order> Orders { get; set; } = new();
}

public class Address
{
    public string Street { get; set; } = "";
    public string City { get; set; } = "";
    public string Country { get; set; } = "";
}

public class Order
{
    public int Id { get; set; }
    public DateTime PlacedAt { get; set; }
    public OrderStatus Status { get; set; }

    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;

    public List<OrderLine> Lines { get; set; } = new();
}

public class OrderLine
{
    public int Id { get; set; }
    public string ProductName { get; set; } = "";
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }

    public int OrderId { get; set; }
}

public enum OrderStatus
{
    Pending,
    Paid,
    Shipped,
    Cancelled,
}
