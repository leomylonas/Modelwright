using System.Reflection;

namespace Modelwright.Core;

internal sealed class ReferenceConfiguration
{
    private readonly Dictionary<Type, ModelOverrides> overrides = new();
    private ReferencePolicy? defaultPolicy;

    internal ReferencePolicy DefaultPolicy => defaultPolicy ?? ReferencePolicy.Global;
    internal Func<ModelRegistry, ReferenceQuery, IEnumerable<ModelSymbol>>? CustomResolver
    {
        get;
        private set;
    }
    internal List<(
        Type Type,
        Func<object, ModelIndexContext, IEnumerable<ModelIndexEntry>> Select
    )> IndexStrategies { get; } = [];

    internal void SetDefaultPolicy(ReferencePolicy policy)
    {
        if (defaultPolicy is { } existing && existing != policy)
            throw new InvalidOperationException(
                "The workspace already has a different default reference policy."
            );
        defaultPolicy = policy;
    }

    internal void SetCustomResolver(
        Func<ModelRegistry, ReferenceQuery, IEnumerable<ModelSymbol>> resolver
    )
    {
        if (CustomResolver is not null && CustomResolver != resolver)
            throw new InvalidOperationException(
                "The workspace already has a custom reference resolver."
            );
        CustomResolver = resolver;
    }

    internal void SetIdentifier<T>(Func<T, string?> selector)
        where T : class
    {
        var model = GetOrAdd(typeof(T));
        if (model.Identifier is not null)
            throw new InvalidOperationException(
                $"'{typeof(T)}' already has an explicit identifier selector."
            );
        model.Identifier = element => selector((T)element);
    }

    internal void SetScope(Type type, bool opensScope)
    {
        var model = GetOrAdd(type);
        if (model.OpensScope is { } existing && existing != opensScope)
            throw new InvalidOperationException(
                $"'{type}' already has a contradictory scope override."
            );
        model.OpensScope = opensScope;
    }

    internal void SetPolicy(Type type, PropertyInfo property, ReferencePolicy policy)
    {
        var model = GetOrAdd(type);
        if (model.Policies.TryGetValue(property.Name, out var existing) && existing.Value != policy)
            throw new InvalidOperationException(
                $"'{type}.{property.Name}' already has a different reference policy override."
            );
        model.Policies[property.Name] = (property.GetMethod!.GetBaseDefinition(), policy);
    }

    internal Func<object, string?>? GetIdentifier(Type type)
    {
        foreach (var model in Chain(type))
            if (model.Identifier is { } selector)
                return selector;
        return null;
    }

    internal bool OpensScope(Type type, MetamodelDescriptor descriptor)
    {
        foreach (var model in Chain(type))
            if (model.OpensScope is { } opensScope)
                return opensScope;
        return descriptor.OpensScope;
    }

    internal ReferencePolicy GetPolicy(Type type, ModelMember member) =>
        FindRule(type, member, static model => model.Policies, out var policy)
            ? policy
            : member.DeclaredReferencePolicy ?? DefaultPolicy;

    internal bool HasContainmentOverrides { get; private set; }

    internal void SetContainment(Type type, PropertyInfo property, bool isContainment)
    {
        var model = GetOrAdd(type);
        if (
            model.Containment.TryGetValue(property.Name, out var existing)
            && existing.Value != isContainment
        )
            throw new InvalidOperationException(
                $"'{type}.{property.Name}' already has a contradictory containment override."
            );
        model.Containment[property.Name] = (property.GetMethod!.GetBaseDefinition(), isContainment);
        HasContainmentOverrides = true;
    }

    // Override, then attribute, then whether the property's type holds model elements.
    internal bool IsContainment(Type type, ModelMember member) =>
        member.CanContain
        && (
            FindRule(type, member, static model => model.Containment, out var isContainment)
                ? isContainment
                : member.IsContainment
        );

    // The most derived override of a member's property slot; a same-named property of another slot is not matched.
    private bool FindRule<T>(
        Type type,
        ModelMember member,
        Func<ModelOverrides, Dictionary<string, (MethodInfo Slot, T Value)>> rules,
        out T value
    )
    {
        MethodInfo? slot = null;
        foreach (var model in Chain(type))
            if (rules(model).TryGetValue(member.Property.Name, out var rule))
            {
                slot ??= member.Property.GetMethod!.GetBaseDefinition();
                if (
                    rule.Slot.DeclaringType == slot.DeclaringType
                    && rule.Slot.HasSameMetadataDefinitionAs(slot)
                )
                {
                    value = rule.Value;
                    return true;
                }
            }
        value = default!;
        return false;
    }

    // The overrides registered for a type and then each base type, most derived first.
    private IEnumerable<ModelOverrides> Chain(Type type)
    {
        if (overrides.Count == 0)
            yield break;
        for (Type? current = type; current is not null; current = current.BaseType)
            if (overrides.TryGetValue(current, out var model))
                yield return model;
    }

    private ModelOverrides GetOrAdd(Type type)
    {
        if (!type.IsClass)
            throw new ArgumentException(
                "Modelling overrides must specify a CLR class.",
                nameof(type)
            );
        if (!overrides.TryGetValue(type, out var model))
            overrides.Add(type, model = new());
        return model;
    }

    private sealed class ModelOverrides
    {
        internal Func<object, string?>? Identifier { get; set; }
        internal bool? OpensScope { get; set; }
        internal Dictionary<string, (MethodInfo Slot, ReferencePolicy Value)> Policies { get; } =
            new(StringComparer.Ordinal);
        internal Dictionary<string, (MethodInfo Slot, bool Value)> Containment { get; } =
            new(StringComparer.Ordinal);
    }
}
