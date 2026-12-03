using System.Reflection;

namespace Modelwright.Core;

internal sealed class ReferenceConfiguration
{
    private readonly Dictionary<Type, ModelOverrides> overrides = new();
    private ReferencePolicy? defaultPolicy;

    internal ReferencePolicy DefaultPolicy => defaultPolicy ?? ReferencePolicy.Global;
    internal Func<ModelRegistry, ReferenceQuery, IEnumerable<ModelSymbol>>? CustomResolver { get; private set; }
    internal List<(Type Type, Func<object, ModelIndexContext, IEnumerable<ModelIndexEntry>> Select)> IndexStrategies { get; } = [];

    /// <summary>Records the workspace fallback policy, rejecting an incompatible second registration.</summary>
    internal void SetDefaultPolicy(ReferencePolicy policy)
    {
        if (ShouldRegister(defaultPolicy.HasValue, defaultPolicy.GetValueOrDefault(), policy, "a different default reference policy"))
            defaultPolicy = policy;
    }

    /// <summary>Registers the workspace resolver for custom queries; a different resolver cannot replace it.</summary>
    internal void SetCustomResolver(Func<ModelRegistry, ReferenceQuery, IEnumerable<ModelSymbol>> resolver)
    {
        var existing = CustomResolver;
        if (ShouldRegister(existing is not null, existing, resolver, "a custom reference resolver"))
            CustomResolver = resolver;
    }

    /// <summary>Registers an identifier selector for the specified class, replacing its attribute-based lookup.</summary>
    /// <exception cref="InvalidOperationException">The class already has a registered selector, even if it is the same selector.</exception>
    internal void SetIdentifier<T>(Func<T, string?> selector)
        where T : class
    {
        var model = GetOrAdd(typeof(T));
        if (model.Identifier is not null)
            throw new InvalidOperationException($"'{typeof(T)}' already has an explicit identifier selector.");
        model.Identifier = element => selector((T)element);
    }

    /// <summary>Overrides whether a class opens a scope and rejects contradictory registrations for that class.</summary>
    internal void SetScope(Type type, bool opensScope)
    {
        var model = GetOrAdd(type);
        var existing = model.OpensScope;
        if (ShouldRegister(existing.HasValue, existing.GetValueOrDefault(), opensScope, "a contradictory scope override", type))
            model.OpensScope = opensScope;
    }

    /// <summary>Registers a resolution policy against a reference property slot so an override also applies to inherited implementations.</summary>
    /// <exception cref="ArgumentException">The type has no reference property of that name.</exception>
    internal void SetPolicy(Type type, string memberName, ReferencePolicy policy)
    {
        var member = MetamodelDescriptor.For(type).RequireMember(memberName, MemberRole.Reference);
        SetRule(GetOrAdd(type).Policies, type, member.Property, policy, "a different reference policy override");
    }

    /// <summary>Adds a strategy contributing extra index entries for elements assignable to <typeparamref name="T"/>.</summary>
    internal void AddIndexStrategy<T>(Func<T, ModelIndexContext, IEnumerable<ModelIndexEntry>> strategy)
        where T : class => IndexStrategies.Add((typeof(T), (element, context) => strategy((T)element, context)));

    /// <summary>Finds the most specific registered identifier selector, or null to use declared metadata.</summary>
    internal Func<object, string?>? GetIdentifier(Type type)
    {
        foreach (var model in Chain(type))
            if (model.Identifier is { } selector)
                return selector;
        return null;
    }

    /// <summary>Uses the most specific scope override, falling back to the type's declared scope metadata.</summary>
    internal bool OpensScope(Type type, MetamodelDescriptor descriptor)
    {
        foreach (var model in Chain(type))
            if (model.OpensScope is { } opensScope)
                return opensScope;
        return descriptor.OpensScope;
    }

    /// <summary>Chooses a member override, then its attribute, then the workspace fallback policy.</summary>
    internal ReferencePolicy GetPolicy(Type type, ModelMember member) =>
        FindRule(type, member, static model => model.Policies, out var policy) ? policy : member.DeclaredReferencePolicy ?? DefaultPolicy;

    internal bool HasContainmentOverrides { get; private set; }

    /// <summary>Overrides containment for a property slot that can hold model elements and enables override lookup during traversal.</summary>
    /// <exception cref="ArgumentException">The type has no such property of that name.</exception>
    internal void SetContainment(Type type, string memberName, bool isContainment)
    {
        var member = MetamodelDescriptor.For(type).RequireMember(memberName, MemberRole.Containable);
        SetRule(GetOrAdd(type).Containment, type, member.Property, isContainment, "a contradictory containment override");
        HasContainmentOverrides = true;
    }

    /// <summary>Checks containment eligibility before applying a workspace override or the member's default.</summary>
    internal bool IsContainment(Type type, ModelMember member) =>
        member.CanContain && (FindRule(type, member, static model => model.Containment, out var isContainment) ? isContainment : member.IsContainment);

    /// <summary>Records a rule against a property slot, rejecting a second registration with a different value.</summary>
    private static void SetRule<T>(Dictionary<string, (MethodInfo Slot, T Value)> rules, Type type, PropertyInfo property, T value, string conflict)
    {
        var name = property.Name;
        if (ShouldRegister(rules.TryGetValue(name, out var existing), existing.Value, value, conflict, type, name))
            rules[name] = (property.GetMethod!.GetBaseDefinition(), value);
    }

    /// <summary>Allows a first registration, ignores an equal repeat, and rejects a conflicting repeat.</summary>
    private static bool ShouldRegister<T>(bool registered, T existing, T value, string conflict, Type? type = null, string? memberName = null)
    {
        if (!registered)
            return true;
        if (EqualityComparer<T>.Default.Equals(existing, value))
            return false;

        var target =
            type is null ? "The workspace"
            : memberName is null ? $"'{type}'"
            : $"'{type}.{memberName}'";
        throw new InvalidOperationException($"{target} already has {conflict}.");
    }

    /// <summary>Finds the most derived rule for a property slot, ignoring same-named properties in different slots.</summary>
    private bool FindRule<T>(Type type, ModelMember member, Func<ModelOverrides, Dictionary<string, (MethodInfo Slot, T Value)>> rules, out T value)
    {
        MethodInfo? slot = null;
        foreach (var model in Chain(type))
            if (rules(model).TryGetValue(member.Property.Name, out var rule))
            {
                // Resolve the slot only after a name match; a hidden property must not inherit the original rule.
                slot ??= member.Property.GetMethod!.GetBaseDefinition();
                if (rule.Slot.DeclaringType == slot.DeclaringType && rule.Slot.HasSameMetadataDefinitionAs(slot))
                {
                    value = rule.Value;
                    return true;
                }
            }
        value = default!;
        return false;
    }

    /// <summary>Enumerates registered overrides for a class and its base classes, most derived first.</summary>
    private IEnumerable<ModelOverrides> Chain(Type type)
    {
        if (overrides.Count == 0)
            yield break;
        for (Type? current = type; current is not null; current = current.BaseType)
            if (overrides.TryGetValue(current, out var model))
                yield return model;
    }

    /// <summary>Gets the registration bucket for a class; interfaces do not participate in the override chain.</summary>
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
        internal Dictionary<string, (MethodInfo Slot, ReferencePolicy Value)> Policies { get; } = new(StringComparer.Ordinal);
        internal Dictionary<string, (MethodInfo Slot, bool Value)> Containment { get; } = new(StringComparer.Ordinal);
    }
}
