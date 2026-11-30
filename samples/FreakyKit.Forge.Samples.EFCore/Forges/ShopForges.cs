using FreakyKit.Forge.Samples.EFCore.Data;
using FreakyKit.Forge.Samples.EFCore.Dtos;

namespace FreakyKit.Forge.Samples.EFCore.Forges;

/// <summary>
/// All entity-to-DTO mappings for the API.
///
/// <c>GenerateExpression = true</c> makes Forge emit, next to each method, a static
/// <c>Expression&lt;Func&lt;TSource, TDest&gt;&gt;</c> property named <c>{Method}Expression</c>.
/// Passing that to <c>IQueryable.Select(...)</c> lets EF Core translate the mapping into the
/// SELECT list, so the database returns exactly the DTO columns in a single round trip.
///
/// Nested mappings (<c>ToAddressDto</c>, <c>ToCustomerDto</c>, <c>ToOrderLineDto</c>) are inlined
/// into the parent expression rather than called, because EF cannot translate a call to an
/// arbitrary C# method. Inlining only works for methods declared in the same forge class,
/// which is why everything lives here.
/// </summary>
[Forge]
public static partial class ShopForges
{
    // Helper used only as a nested mapping. It needs no expression of its own:
    // its body is inlined wherever a parent expression needs an AddressDto.
    public static partial AddressDto ToAddressDto(Address source);

    public static partial OrderLineDto ToOrderLineDto(OrderLine source);

    // Nested object: Customer.Address -> CustomerDto.Address.
    [ForgeMethod(GenerateExpression = true, AllowNestedForging = true)]
    public static partial CustomerDto ToCustomerDto(Customer source);

    // Flat projection. Status (enum) -> string, Customer.Name -> CustomerName.
    [ForgeMethod(GenerateExpression = true, AllowFlattening = true)]
    public static partial OrderListItemDto ToListItem(Order source);

    // Nested object + nested object inside it + a collection (.ToList()).
    [ForgeMethod(GenerateExpression = true, AllowNestedForging = true)]
    public static partial OrderDetailDto ToDetail(Order source);
}
