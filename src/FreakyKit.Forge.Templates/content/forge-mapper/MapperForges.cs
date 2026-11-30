using System.Collections.Generic;
using FreakyKit.Forge;

namespace TemplateNamespace;

/// <summary>
/// Forge mappings for <see cref="TemplateSource"/> → <see cref="TemplateDestination"/>.
/// The FreakyKit.Forge.Generator package writes the method bodies at compile time;
/// build diagnostics (FKF…) tell you about members that don't line up.
/// </summary>
[Forge]
public static partial class MapperForges
{
#if (expression)
    /// <summary>Creates a new <see cref="TemplateDestination"/>. Also generates <c>ToTemplateDestinationExpression</c> for IQueryable.Select.</summary>
    [ForgeMethod(GenerateExpression = true)]
#else
    /// <summary>Creates a new <see cref="TemplateDestination"/> from <paramref name="source"/>.</summary>
#endif
    public static partial TemplateDestination ToTemplateDestination(TemplateSource source);
#if (update)

    /// <summary>Copies matching members from <paramref name="source"/> onto <paramref name="destination"/>.</summary>
    public static partial void UpdateTemplateDestination(TemplateSource source, TemplateDestination destination);
#endif
#if (collection)

    /// <summary>Maps each element with <see cref="ToTemplateDestination"/>.</summary>
    public static partial List<TemplateDestination> ToTemplateDestinationList(List<TemplateSource> source);
#endif
}
