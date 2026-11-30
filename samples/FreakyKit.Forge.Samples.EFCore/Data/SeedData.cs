namespace FreakyKit.Forge.Samples.EFCore.Data;

public static class SeedData
{
    public static void Populate(ShopDbContext db)
    {
        var ada = new Customer
        {
            Name = "Ada Lovelace",
            Email = "ada@example.com",
            Address = new Address { Street = "12 St James's Square", City = "London", Country = "UK" },
            PasswordHash = "$2a$11$not-a-real-hash",
            InternalNotes = "Prefers email contact.",
        };
        var grace = new Customer
        {
            Name = "Grace Hopper",
            Email = "grace@example.com",
            Address = new Address { Street = "1 Navy Way", City = "Arlington", Country = "USA" },
            PasswordHash = "$2a$11$also-not-a-real-hash",
            InternalNotes = "Long-time customer.",
        };
        var alan = new Customer
        {
            Name = "Alan Turing",
            Email = "alan@example.com",
            Address = new Address { Street = "Bletchley Park", City = "Milton Keynes", Country = "UK" },
            PasswordHash = "$2a$11$still-not-a-real-hash",
            InternalNotes = "",
        };

        db.Customers.AddRange(ada, grace, alan);

        db.Orders.AddRange(
            new Order
            {
                Customer = ada,
                PlacedAt = new DateTime(2025, 1, 15, 9, 30, 0, DateTimeKind.Utc),
                Status = OrderStatus.Shipped,
                Lines =
                [
                    new OrderLine { ProductName = "Analytical Engine Gear", Quantity = 4, UnitPrice = 12.50m },
                    new OrderLine { ProductName = "Punched Card Pack", Quantity = 10, UnitPrice = 1.99m },
                ],
            },
            new Order
            {
                Customer = grace,
                PlacedAt = new DateTime(2025, 2, 3, 14, 0, 0, DateTimeKind.Utc),
                Status = OrderStatus.Paid,
                Lines =
                [
                    new OrderLine { ProductName = "Compiler Handbook", Quantity = 1, UnitPrice = 39.00m },
                ],
            },
            new Order
            {
                Customer = grace,
                PlacedAt = new DateTime(2025, 3, 21, 11, 15, 0, DateTimeKind.Utc),
                Status = OrderStatus.Pending,
                Lines =
                [
                    new OrderLine { ProductName = "Moth (framed)", Quantity = 1, UnitPrice = 99.99m },
                    new OrderLine { ProductName = "Nanosecond Wire", Quantity = 3, UnitPrice = 0.30m },
                ],
            },
            new Order
            {
                Customer = alan,
                PlacedAt = new DateTime(2025, 4, 2, 16, 45, 0, DateTimeKind.Utc),
                Status = OrderStatus.Cancelled,
                Lines =
                [
                    new OrderLine { ProductName = "Enigma Rotor", Quantity = 3, UnitPrice = 45.00m },
                ],
            });

        db.SaveChanges();
    }
}
