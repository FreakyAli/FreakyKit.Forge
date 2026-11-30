namespace FreakyKit.Forge.Samples.EFCore.Dtos;

// API response shapes. Forge matches members by name, so only what is declared
// here gets SELECTed. Note that there is no PasswordHash or InternalNotes.
//
// Written the way you'd write them with <Nullable>enable</Nullable>: `AddressDto?` still
// uses the ToAddressDto(Address) forge method, and `string? CustomerName` still flattens
// from Customer.Name — Forge ignores nullable reference annotations when matching.

public class AddressDto
{
    public string Street { get; set; } = "";
    public string City { get; set; } = "";
    public string Country { get; set; } = "";
}

public class CustomerDto
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public AddressDto? Address { get; set; }
}

public class OrderLineDto
{
    public string ProductName { get; set; } = "";
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
}

/// <summary>Lightweight row for list screens. Customer fields are flattened in.</summary>
public class OrderListItemDto
{
    public int Id { get; set; }
    public DateTime PlacedAt { get; set; }

    // OrderStatus enum -> string ("Paid", "Shipped", ...): Forge emits Status.ToString(),
    // which EF translates in the SELECT.
    public string Status { get; set; } = "";

    // Flattened from Order.Customer.Name / Order.Customer.Email (AllowFlattening).
    // Becomes a JOIN in SQL; no Customer object is materialized.
    public string? CustomerName { get; set; }
    public string? CustomerEmail { get; set; }
}

/// <summary>Full order view: nested customer object plus a collection of lines.</summary>
public class OrderDetailDto
{
    public int Id { get; set; }
    public DateTime PlacedAt { get; set; }
    public string Status { get; set; } = "";
    public CustomerDto? Customer { get; set; }
    public List<OrderLineDto> Lines { get; set; } = new();
}
