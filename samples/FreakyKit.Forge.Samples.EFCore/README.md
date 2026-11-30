# Forge + EF Core projection sample

A small ASP.NET Core Minimal API backed by EF Core 8 and Sqlite (in-memory) that shows
Forge's expression projections. With `[ForgeMethod(GenerateExpression = true)]`, Forge
generates a `{Method}Expression` property next to each mapping method. Passing it to
`IQueryable.Select(...)` turns the mapping into the SQL `SELECT` list, so each endpoint runs
one query that reads only the columns its DTO needs. No `Include()` and no N+1 queries, and
columns like `PasswordHash` never leave the database.

## Run it

```bash
dotnet run --project samples/FreakyKit.Forge.Samples.EFCore --urls http://127.0.0.1:5199
```

Then:

```bash
curl http://127.0.0.1:5199/customers            # nested object projection
curl http://127.0.0.1:5199/orders               # flat projection + flattening
curl http://127.0.0.1:5199/orders/3             # nested object + collection projection
curl http://127.0.0.1:5199/customers/2/orders   # Where(...) composed with a projection
curl http://127.0.0.1:5199/orders/imperative    # same DTO via Include() + imperative mapping
curl http://127.0.0.1:5199/sql                  # the SQL behind each query above
```

The console logs every SQL command EF executes. The database is created and seeded at
startup and disappears when the app stops.

## Where to look

| File | What it shows |
|---|---|
| `Forges/ShopForges.cs` | The forge class: three methods with `GenerateExpression = true` |
| `Program.cs` | The endpoints. Each projected query is `.Select(ShopForges.XxxExpression)` |
| `Dtos/Dtos.cs` | The DTOs. Only these members end up in the `SELECT` |
| `Data/` | Entities, `DbContext` (owned `Address`), seed data |

The project sets `EmitCompilerGeneratedFiles`, so after a build you can read the generated
methods and expressions under
`obj/Debug/net8.0/generated/FreakyKit.Forge.Generator/`.

## What the generated SQL looks like

`GET /orders` uses `ShopForges.ToListItemExpression`. `CustomerName` and `CustomerEmail` are
flattened from `Order.Customer`, which becomes a join, and the `OrderStatus` enum is mapped to a
string:

```sql
SELECT "o"."Id", "o"."PlacedAt", "o"."Status",
       COALESCE("c"."Name", NULL) AS "CustomerName", COALESCE("c"."Email", NULL) AS "CustomerEmail"
FROM "Orders" AS "o"
INNER JOIN "Customers" AS "c" ON "o"."CustomerId" = "c"."Id"
ORDER BY "o"."PlacedAt"
```

Compare with `GET /orders/imperative`, which loads full entities with `Include()` and maps
them in memory. Its query reads every column of every included table, including
`PasswordHash` and `InternalNotes`, only to throw them away.

## Notes

- Nested mappings (`ToAddressDto`, `ToOrderLineDto`) are inlined into the parent expression,
  because EF Core cannot translate a call to a C# method. Inlining only works for methods in
  the same forge class.
- `GET /orders/{id}` projects a collection (`Lines`). The expression has no null check on the
  collection, so EF joins `OrderLines` once — a null check there can't be translated and would
  make EF fetch every child column and join the table twice.
- Entities, DTOs, and the forge class each live in their own namespace — the generated code
  picks up the forge file's usings, so nothing extra is needed.
- The DTOs use nullable annotations the normal way (`AddressDto?`, `string? CustomerName`) and
  a `string` for the `OrderStatus` enum; Forge matches across both.
- In your own project, replace the `ProjectReference`s in the `.csproj` with the
  `FreakyKit.Forge.Generator` NuGet package (it brings the analyzer with it).
