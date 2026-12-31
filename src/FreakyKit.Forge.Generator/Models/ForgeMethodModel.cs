using System;
using System.Collections.Generic;
using System.Linq;

namespace FreakyKit.Forge.Generator.Models;

/// <summary>
/// Extracted, equatable model for a single forge method.
/// Carries all information needed to generate the method body.
/// </summary>
internal sealed class ForgeMethodModel : IEquatable<ForgeMethodModel>
{
    public string MethodName { get; }
    public string Accessibility { get; }
    public string SourceTypeFqn { get; }
    public string SourceTypeShortName { get; }
    public string SourceParameterName { get; }
    public string DestTypeFqn { get; }
    public string DestTypeShortName { get; }
    public ConstructionModel Construction { get; }
    public IReadOnlyList<MemberAssignmentModel> Assignments { get; }
    public IReadOnlyList<ForgeMethodModel> NestedMethods { get; }
    public ForgeMethodKind MethodKind { get; }
    public string DestParameterName { get; }
    public string? BeforeHookName { get; }
    public string? AfterHookName { get; }
    public string? SourceFilePath { get; }
    public int SourceLineNumber { get; }
    /// <summary>
    /// For CollectionProject methods: the full LINQ projection expression (everything after "return").
    /// Null for Create and Update methods.
    /// </summary>
    public string? CollectionProjectExpression { get; }

    /// <summary>
    /// For DictionaryProject methods: the concrete Dictionary&lt;K,V&gt; type name to use in "new" expressions.
    /// Differs from DestTypeShortName when the return type is an interface (IDictionary, IReadOnlyDictionary).
    /// </summary>
    public string? ConcreteDictInstantiationName { get; }

    /// <summary>
    /// When true, the generator emits an additional static <c>Expression&lt;Func&lt;TSrc, TDest&gt;&gt;</c>
    /// property alongside the imperative method body. Default false.
    /// </summary>
    public bool GenerateExpression { get; }

    /// <summary>
    /// Name of the emitted expression property. Conventionally <c>{MethodName}Expression</c>.
    /// </summary>
    public string ExpressionPropertyName { get; }

    /// <summary>
    /// For DictionaryToObject/ObjectToDictionary: Key casing policy (0=Exact, 1=IgnoreCase, 2=CamelCase, 3=SnakeCase).
    /// </summary>
    public int DictKeyCasingPolicy { get; }

    /// <summary>
    /// For DictionaryToObject: Missing key policy (0=Throw, 1=UseDefault, 2=Skip, 3=ReturnNull).
    /// </summary>
    public int DictMissingKeyPolicy { get; }

    /// <summary>
    /// For ObjectToDictionary: Null value policy (0=Include, 1=Skip).
    /// </summary>
    public int DictNullValuePolicy { get; }

    /// <summary>
    /// For DictionaryToObject: The value type of the source dictionary ("string" or "object"). Null if not a dict mapping.
    /// </summary>
    public string? DictValueType { get; }

    /// <summary>
    /// For PolymorphicDispatch methods: the ordered list of derived-type-to-method mappings.
    /// Empty for all other method kinds.
    /// </summary>
    public IReadOnlyList<PolymorphicMappingModel> PolymorphicMappings { get; }

    /// <summary>
    /// For generic forge methods: the type parameter list (<c>&lt;TIn, TOut&gt;</c>). Empty otherwise.
    /// </summary>
    public string TypeParameterList { get; }

    /// <summary>
    /// For generic forge methods: the parameters after the source, with a leading comma
    /// (<c>, global::System.Func&lt;TIn, TOut&gt; map</c>). Empty otherwise.
    /// </summary>
    public string ExtraParameters { get; }

    /// <summary>
    /// For generic forge methods: the names of the parameters after the source, with a leading comma
    /// (<c>, map</c>), for the extension forwarder's call. Empty otherwise.
    /// </summary>
    public string ExtraArguments { get; }

    /// <summary>
    /// For generic forge methods: the type parameter constraint clauses, each with a leading space
    /// (<c> where TIn : class</c>). A partial method's implementation repeats its declaration's constraints.
    /// </summary>
    public string ConstraintClauses { get; }

    public ForgeMethodModel(
        string methodName,
        string accessibility,
        string sourceTypeFqn,
        string sourceTypeShortName,
        string sourceParameterName,
        string destTypeFqn,
        string destTypeShortName,
        ConstructionModel construction,
        IReadOnlyList<MemberAssignmentModel> assignments,
        IReadOnlyList<ForgeMethodModel> nestedMethods,
        ForgeMethodKind methodKind = ForgeMethodKind.Create,
        string destParameterName = "",
        string? beforeHookName = null,
        string? afterHookName = null,
        string? sourceFilePath = null,
        int sourceLineNumber = 0,
        string? collectionProjectExpression = null,
        string? concreteDictInstantiationName = null,
        bool generateExpression = false,
        string? expressionPropertyName = null,
        int dictKeyCasingPolicy = 0,
        int dictMissingKeyPolicy = 0,
        int dictNullValuePolicy = 0,
        string? dictValueType = null,
        IReadOnlyList<PolymorphicMappingModel>? polymorphicMappings = null,
        string typeParameterList = "",
        string extraParameters = "",
        string extraArguments = "",
        string constraintClauses = "")
    {
        MethodName = methodName;
        Accessibility = accessibility;
        SourceTypeFqn = sourceTypeFqn;
        SourceTypeShortName = sourceTypeShortName;
        SourceParameterName = sourceParameterName;
        DestTypeFqn = destTypeFqn;
        DestTypeShortName = destTypeShortName;
        Construction = construction;
        Assignments = assignments;
        NestedMethods = nestedMethods;
        MethodKind = methodKind;
        DestParameterName = destParameterName;
        BeforeHookName = beforeHookName;
        AfterHookName = afterHookName;
        SourceFilePath = sourceFilePath;
        SourceLineNumber = sourceLineNumber;
        CollectionProjectExpression = collectionProjectExpression;
        ConcreteDictInstantiationName = concreteDictInstantiationName;
        GenerateExpression = generateExpression;
        ExpressionPropertyName = expressionPropertyName ?? $"{methodName}Expression";
        DictKeyCasingPolicy = dictKeyCasingPolicy;
        DictMissingKeyPolicy = dictMissingKeyPolicy;
        DictNullValuePolicy = dictNullValuePolicy;
        DictValueType = dictValueType;
        PolymorphicMappings = polymorphicMappings ?? Array.Empty<PolymorphicMappingModel>();
        TypeParameterList = typeParameterList;
        ExtraParameters = extraParameters;
        ExtraArguments = extraArguments;
        ConstraintClauses = constraintClauses;
    }

    /// <summary>A copy carrying a generic forge method's signature parts.</summary>
    public ForgeMethodModel WithGenericSignature(string typeParameterList, string extraParameters, string extraArguments, string constraintClauses) =>
        new(
            methodName: MethodName,
            accessibility: Accessibility,
            sourceTypeFqn: SourceTypeFqn,
            sourceTypeShortName: SourceTypeShortName,
            sourceParameterName: SourceParameterName,
            destTypeFqn: DestTypeFqn,
            destTypeShortName: DestTypeShortName,
            construction: Construction,
            assignments: Assignments,
            nestedMethods: NestedMethods,
            methodKind: MethodKind,
            destParameterName: DestParameterName,
            beforeHookName: BeforeHookName,
            afterHookName: AfterHookName,
            sourceFilePath: SourceFilePath,
            sourceLineNumber: SourceLineNumber,
            collectionProjectExpression: CollectionProjectExpression,
            concreteDictInstantiationName: ConcreteDictInstantiationName,
            generateExpression: GenerateExpression,
            expressionPropertyName: ExpressionPropertyName,
            dictKeyCasingPolicy: DictKeyCasingPolicy,
            dictMissingKeyPolicy: DictMissingKeyPolicy,
            dictNullValuePolicy: DictNullValuePolicy,
            dictValueType: DictValueType,
            polymorphicMappings: PolymorphicMappings,
            typeParameterList: typeParameterList,
            extraParameters: extraParameters,
            extraArguments: extraArguments,
            constraintClauses: constraintClauses);

    /// <summary>A copy with different assignments (used when merging <c>[ForgeIncludes]</c> profile assignments).</summary>
    public ForgeMethodModel WithAssignments(IReadOnlyList<MemberAssignmentModel> assignments) =>
        new(
            methodName: MethodName,
            accessibility: Accessibility,
            sourceTypeFqn: SourceTypeFqn,
            sourceTypeShortName: SourceTypeShortName,
            sourceParameterName: SourceParameterName,
            destTypeFqn: DestTypeFqn,
            destTypeShortName: DestTypeShortName,
            construction: Construction,
            assignments: assignments,
            nestedMethods: NestedMethods,
            methodKind: MethodKind,
            destParameterName: DestParameterName,
            beforeHookName: BeforeHookName,
            afterHookName: AfterHookName,
            sourceFilePath: SourceFilePath,
            sourceLineNumber: SourceLineNumber,
            collectionProjectExpression: CollectionProjectExpression,
            concreteDictInstantiationName: ConcreteDictInstantiationName,
            generateExpression: GenerateExpression,
            expressionPropertyName: ExpressionPropertyName,
            dictKeyCasingPolicy: DictKeyCasingPolicy,
            dictMissingKeyPolicy: DictMissingKeyPolicy,
            dictNullValuePolicy: DictNullValuePolicy,
            dictValueType: DictValueType,
            polymorphicMappings: PolymorphicMappings,
            typeParameterList: TypeParameterList,
            extraParameters: ExtraParameters,
            extraArguments: ExtraArguments,
            constraintClauses: ConstraintClauses);

    public bool Equals(ForgeMethodModel other)
    {
        if (other is null) return false;
        return MethodName == other.MethodName
            && Accessibility == other.Accessibility
            && SourceTypeFqn == other.SourceTypeFqn
            && SourceTypeShortName == other.SourceTypeShortName
            && SourceParameterName == other.SourceParameterName
            && DestTypeFqn == other.DestTypeFqn
            && DestTypeShortName == other.DestTypeShortName
            && Equals(Construction, other.Construction)
            && Assignments.SequenceEqual(other.Assignments)
            && NestedMethods.SequenceEqual(other.NestedMethods)
            && MethodKind == other.MethodKind
            && DestParameterName == other.DestParameterName
            && BeforeHookName == other.BeforeHookName
            && AfterHookName == other.AfterHookName
            && SourceFilePath == other.SourceFilePath
            && SourceLineNumber == other.SourceLineNumber
            && CollectionProjectExpression == other.CollectionProjectExpression
            && ConcreteDictInstantiationName == other.ConcreteDictInstantiationName
            && GenerateExpression == other.GenerateExpression
            && ExpressionPropertyName == other.ExpressionPropertyName
            && DictKeyCasingPolicy == other.DictKeyCasingPolicy
            && DictMissingKeyPolicy == other.DictMissingKeyPolicy
            && DictNullValuePolicy == other.DictNullValuePolicy
            && DictValueType == other.DictValueType
            && PolymorphicMappings.SequenceEqual(other.PolymorphicMappings)
            && TypeParameterList == other.TypeParameterList
            && ExtraParameters == other.ExtraParameters
            && ExtraArguments == other.ExtraArguments
            && ConstraintClauses == other.ConstraintClauses;
    }

    public override bool Equals(object obj) => Equals(obj as ForgeMethodModel);

    public override int GetHashCode()
    {
        unchecked
        {
            int hash = 17;
            hash = hash * 31 + (MethodName?.GetHashCode() ?? 0);
            hash = hash * 31 + (Accessibility?.GetHashCode() ?? 0);
            hash = hash * 31 + (SourceTypeFqn?.GetHashCode() ?? 0);
            hash = hash * 31 + (SourceTypeShortName?.GetHashCode() ?? 0);
            hash = hash * 31 + (SourceParameterName?.GetHashCode() ?? 0);
            hash = hash * 31 + (DestTypeFqn?.GetHashCode() ?? 0);
            hash = hash * 31 + (DestTypeShortName?.GetHashCode() ?? 0);
            hash = hash * 31 + (Construction?.GetHashCode() ?? 0);
            hash = hash * 31 + Assignments.Count;
            hash = hash * 31 + NestedMethods.Count;
            hash = hash * 31 + MethodKind.GetHashCode();
            hash = hash * 31 + (DestParameterName?.GetHashCode() ?? 0);
            hash = hash * 31 + (BeforeHookName?.GetHashCode() ?? 0);
            hash = hash * 31 + (AfterHookName?.GetHashCode() ?? 0);
            hash = hash * 31 + (CollectionProjectExpression?.GetHashCode() ?? 0);
            hash = hash * 31 + (ConcreteDictInstantiationName?.GetHashCode() ?? 0);
            hash = hash * 31 + GenerateExpression.GetHashCode();
            hash = hash * 31 + (ExpressionPropertyName?.GetHashCode() ?? 0);
            hash = hash * 31 + DictKeyCasingPolicy.GetHashCode();
            hash = hash * 31 + DictMissingKeyPolicy.GetHashCode();
            hash = hash * 31 + DictNullValuePolicy.GetHashCode();
            hash = hash * 31 + (DictValueType?.GetHashCode() ?? 0);
            hash = hash * 31 + PolymorphicMappings.Count;
            hash = hash * 31 + (TypeParameterList?.GetHashCode() ?? 0);
            hash = hash * 31 + (ExtraParameters?.GetHashCode() ?? 0);
            hash = hash * 31 + (ConstraintClauses?.GetHashCode() ?? 0);
            return hash;
        }
    }
}
