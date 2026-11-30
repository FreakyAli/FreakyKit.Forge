using System.Collections.Generic;
using FreakyKit.Forge;

namespace TemplateNamespace;

/// <summary>
/// Forge mappings for <see cref="TemplateSource"/> → <see cref="TemplateDestinationType"/>.
/// The FreakyKit.Forge.Generator package writes the method bodies at compile time;
/// build diagnostics (FKF…) tell you about members that don't line up.
/// </summary>
[Forge]
public static partial class MapperForges
{
#if (expression)
    /// <summary>Creates a new <see cref="TemplateDestinationType"/>. Also generates <c>ToTemplateDestinationNameExpression</c> for IQueryable.Select.</summary>
    [ForgeMethod(GenerateExpression = true)]
#else
    /// <summary>Creates a new <see cref="TemplateDestinationType"/> from <paramref name="source"/>.</summary>
#endif
    public static partial TemplateDestinationType ToTemplateDestinationName(TemplateSource source);
#if (update)

    /// <summary>Copies matching members from <paramref name="source"/> onto <paramref name="destination"/>.</summary>
    public static partial void UpdateTemplateDestinationName(TemplateSource source, TemplateDestinationType destination);
#endif
#if (collection)

    /// <summary>Maps each element with <see cref="ToTemplateDestinationName"/>.</summary>
    public static partial List<TemplateDestinationType> ToTemplateDestinationNameList(List<TemplateSource> source);
#endif
}
