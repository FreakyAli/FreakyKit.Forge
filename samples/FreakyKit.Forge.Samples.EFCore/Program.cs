using System.Text.Json.Serialization;
using FreakyKit.Forge.Samples.EFCore.Data;
using FreakyKit.Forge.Samples.EFCore.Dtos;
using FreakyKit.Forge.Samples.EFCore.Forges;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// ─── Database ───────────────────────────────────────────────────────────────
// Sqlite in-memory keeps the sample self-contained. A named, shared-cache in-memory
// database is visible to every connection that uses the same connection string, and it
// lives as long as at least one of those connections is open. So one keep-alive
// connection is opened here and held until the app stops (`using` disposes it after
// app.Run() returns), while each DbContext opens its own connection from the connection
// string. A single SqliteConnection must not be shared by concurrent requests.
// Unlike the EF "InMemory" provider, Sqlite really translates queries to SQL, so a
// projection that can't be translated fails loudly instead of quietly running in memory.
const string connectionString = "Data Source=ForgeEFCoreSample;Mode=Memory;Cache=Shared";
using var keepAliveConnection = new SqliteConnection(connectionString);
keepAliveConnection.Open();
builder.Services.AddDbContext<ShopDbContext>(options => options.UseSqlite(connectionString));

// Write enums as their names ("Shipped") rather than numbers.
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// EF Core logs every SQL command at Information level under
// "Microsoft.EntityFrameworkCore.Database.Command", so the console shows the exact
// query each endpoint runs. See appsettings.json.

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ShopDbContext>();
    db.Database.EnsureCreated();
    SeedData.Populate(db);
}

// ─── Projected endpoints ────────────────────────────────────────────────────
// Each of these passes a Forge-generated expression to Select(...). EF Core turns
// the mapping into the SELECT list: one query, only the DTO's columns, no Include().

// Nested object projection: Customer + owned Address -> CustomerDto { Address = AddressDto }.
app.MapGet("/customers", async (ShopDbContext db) =>
    await db.Customers
        .OrderBy(c => c.Id)
        .Select(ShopForges.ToCustomerDtoExpression)
        .ToListAsync());

// Flat projection with flattening (Customer.Name -> CustomerName).
app.MapGet("/orders", async (ShopDbContext db) =>
    await db.Orders
        .OrderBy(o => o.PlacedAt)
        .Select(ShopForges.ToListItemExpression)
        .ToListAsync());

// Nested object + collection projection for a single order. The Where runs before
// the Select, so the filter and the mapping are one SQL statement.
app.MapGet("/orders/{id:int}", async (int id, ShopDbContext db) =>
    await db.Orders
        .Where(o => o.Id == id)
        .Select(ShopForges.ToDetailExpression)
        .FirstOrDefaultAsync()
    is { } order
        ? Results.Ok(order)
        : Results.NotFound());

// Projections compose with normal LINQ: filter on the entity, then project.
app.MapGet("/customers/{id:int}/orders", async (int id, ShopDbContext db) =>
    await db.Orders
        .Where(o => o.CustomerId == id)
        .OrderBy(o => o.PlacedAt)
        .Select(ShopForges.ToDetailExpression)
        .ToListAsync());

// ─── Show the SQL ───────────────────────────────────────────────────────────
// ToQueryString() returns the SQL EF would execute, without running it.
app.MapGet("/sql", (ShopDbContext db) => Results.Text(
    $"""
    -- GET /customers  (ShopForges.ToCustomerDtoExpression)
    {db.Customers.OrderBy(c => c.Id).Select(ShopForges.ToCustomerDtoExpression).ToQueryString()}

    -- GET /orders  (ShopForges.ToListItemExpression)
    {db.Orders.OrderBy(o => o.PlacedAt).Select(ShopForges.ToListItemExpression).ToQueryString()}

    -- GET /orders/{"{id}"}  (ShopForges.ToDetailExpression)
    {db.Orders.Where(o => o.Id == 1).Select(ShopForges.ToDetailExpression).ToQueryString()}

    -- GET /orders/imperative  (Include + in-memory ShopForges.ToDetail, for contrast)
    {db.Orders.Include(o => o.Customer).Include(o => o.Lines).OrderBy(o => o.PlacedAt).ToQueryString()}
    """));

// ─── For contrast: the imperative path ──────────────────────────────────────
// Same DTO, built with the generated ToDetail method after loading full entities.
// It works, but it needs Include() for every navigation (forget one and you get
// nulls, or N+1 queries with lazy loading), and it reads every column of every
// included table, including PasswordHash and InternalNotes, only to discard them.
app.MapGet("/orders/imperative", async (ShopDbContext db) =>
{
    var orders = await db.Orders
        .Include(o => o.Customer)
        .Include(o => o.Lines)
        .OrderBy(o => o.PlacedAt)
        .AsNoTracking()
        .ToListAsync();

    return orders.Select(ShopForges.ToDetail).ToList();
});

app.MapGet("/", () => Results.Text(
    """
    Forge + EF Core projection sample

      GET /customers               CustomerDto with nested AddressDto
      GET /orders                  flat OrderListItemDto (flattening across Customer)
      GET /orders/{id}             OrderDetailDto (nested customer + list of lines)
      GET /customers/{id}/orders   OrderDetailDto filtered by customer
      GET /orders/imperative       same DTO via Include() + imperative mapping
      GET /sql                     the SQL each query above produces
    """));

app.Run();
