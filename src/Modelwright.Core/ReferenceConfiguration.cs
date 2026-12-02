using System.Reflection;

namespace Modelwright.Core;

internal sealed class ReferenceConfiguration
{
    private readonly Dictionary<Type, ModelOverrides> overrides = new();
    private ReferencePolicy? defaultPolicy;

    internal ReferencePolicy DefaultPolicy => defaultPolicy ?? ReferencePolicy.Global;
    internal Func<ModelRegistry, ReferenceQuery, IEnumerable<ModelSymbol>>? CustomResolver { get; private set; }
    internal List<(Type Type, Func<object, ModelIndexContext, IEnumerable<ModelIndexEntry>> Select)> IndexStrategies { get; } = [];

    internal void SetDefaultPolicy(ReferencePolicy policy)
    {
        if (defaultPolicy is { } existing && existing != policy)
            throw new InvalidOperationException("The workspace already has a different default reference policy.");
        defaultPolicy = policy;
    }

    internal void SetCustomResolver(Func<ModelRegistry, ReferenceQuery, IEnumerable<ModelSymbol>> resolver)
    {
        if (CustomResolver is not null && CustomResolver != resolver)
            throw new InvalidOperationException("The workspace already has a custom reference resolver.");
        CustomResolver = resolver;
    }

    internal void SetIdentifier<T>(Func<T, string?> selector) where T : class
    {
        var model = GetOrAdd(typeof(T));
        if (model.Identifier is not null)
            throw new InvalidOperationException($"'{typeof(T)}' already has an explicit identifier selector.");
        model.Identifier = element => selector((T)element);
    }

    internal void SetScope(Type type, bool opensScope)
    {
        var model = GetOrAdd(type);
        if (model.OpensScope is { } existing && existing != opensScope)
            throw new InvalidOperationException($"'{type}' already has a contradictory scope override.");
        model.OpensScope = opensScope;
    }

    internal void SetPolicy(Type type, PropertyInfo property, ReferencePolicy policy)
    {
        var model = GetOrAdd(type);
        if (model.Policies.TryGetValue(property.Name, out var existing) && existing.Policy != policy)
            throw new InvalidOperationException($"'{type}.{property.Name}' already has a different reference policy override.");
        model.Policies[property.Name] = (property.GetMethod!.GetBaseDefinition(), policy);
    }

    internal Func<object, string?>? GetIdentifier(Type type)
    {
        if (overrides.Count != 0)
            for (Type? current = type; current is not null; current = current.BaseType)
                if (overrides.GetValueOrDefault(current)?.Identifier is { } selector)
                    return selector;
        return null;
    }

    internal bool OpensScope(Type type, MetamodelDescriptor descriptor)
    {
        if (overrides.Count != 0)
            for (Type? current = type; current is not null; current = current.BaseType)
                if (overrides.GetValueOrDefault(current)?.OpensScope is { } opensScope)
                    return opensScope;
        return descriptor.OpensScope;
    }

    internal ReferencePolicy GetPolicy(Type type, ModelMember member)
    {
        if (overrides.Count != 0)
        {
            MethodInfo? slot = null;
            for (Type? current = type; current is not null; current = current.BaseType)
                if (overrides.TryGetValue(current, out var model)
                    && model.Policies.TryGetValue(member.Property.Name, out var rule))
                {
                    slot ??= member.Property.GetMethod!.GetBaseDefinition();
                    if (rule.Slot.DeclaringType == slot.DeclaringType && rule.Slot.HasSameMetadataDefinitionAs(slot))
                        return rule.Policy;
                }
        }
        return member.DeclaredReferencePolicy ?? DefaultPolicy;
    }

    private ModelOverrides GetOrAdd(Type type)
    {
        if (!type.IsClass)
            throw new ArgumentException("Modelling overrides must specify a CLR class.", nameof(type));
        if (!overrides.TryGetValue(type, out var model))
            overrides.Add(type, model = new());
        return model;
    }

    private sealed class ModelOverrides
    {
        internal Func<object, string?>? Identifier { get; set; }
        internal bool? OpensScope { get; set; }
        internal Dictionary<string, (MethodInfo Slot, ReferencePolicy Policy)> Policies { get; } = new(StringComparer.Ordinal);
    }
}
