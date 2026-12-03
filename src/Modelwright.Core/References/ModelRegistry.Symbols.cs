namespace Modelwright.Core;

public sealed partial class ModelRegistry
{
    /// <summary>Builds scopes and symbols for every workspace element in containment preorder.</summary>
    private List<ModelSymbol> IndexSymbols(WorkspaceSnapshot workspace, ReferenceConfiguration configuration, List<Diagnostic> diagnostics)
    {
        var symbols = new List<ModelSymbol>();
        // Containment preorder guarantees a parent's effective scope exists before any child uses it.
        foreach (var element in workspace.Elements)
        {
            var type = element.GetType();
            var descriptor = MetamodelDescriptor.For(type);
            var enclosing = workspace.GetParent(element) is { } parent ? scopes[parent] : GlobalScope;
            var name = GetIdentifier(element, type, descriptor);

            // A named scope is indexed in its enclosing scope; only its contents use the new scope.
            var opensScope = configuration.OpensScope(type, descriptor);
            if (name is not null)
                Index(name, element, enclosing, opensScope, GetIdentifierLocation(element, type, descriptor));

            var scope = enclosing;
            if (opensScope)
            {
                scope = new ModelScope(enclosing, element, name);
                if (name is not null)
                    AddToBucket(enclosing.Children, name, scope);
            }
            scopes.Add(element, scope);

            foreach (var (targetType, select) in configuration.IndexStrategies)
                if (targetType.IsAssignableFrom(type))
                    foreach (var entry in select(element, new(descriptor, enclosing, scope)))
                    {
                        var indexScope = entry.Scope ?? enclosing;
                        if (!ReferenceEquals(indexScope.Root, GlobalScope))
                            throw new InvalidOperationException("A custom index strategy must use scopes from this workspace.");
                        if (IsSegment(entry.Identifier))
                            Index(entry.Identifier, element, indexScope);
                        else
                            diagnostics.Add(ModelDiagnostics.InvalidIndexAlias(entry.Identifier, type));
                    }
        }
        return symbols;

        string? GetIdentifier(object element, Type type, MetamodelDescriptor descriptor)
        {
            if (configuration.GetIdentifier(type) is { } select)
            {
                var selected = select(element);
                if (selected is null || IsSegment(selected))
                    return selected;
                diagnostics.Add(ModelDiagnostics.InvalidIdentifier(selected, type));
                return null;
            }

            if (descriptor.IdentifierMembers.Length > 1)
                throw new InvalidOperationException($"'{type}' declares more than one model identifier.");
            if (descriptor.IdentifierMembers.Length == 0)
                return null;
            var property = descriptor.IdentifierMembers[0].Property;
            var identifier = property.GetValue(element) as string;
            if (IsSegment(identifier))
                return identifier;
            diagnostics.Add(
                ModelDiagnostics.InvalidIdentifier(identifier, type, workspace.SourceMap.GetMemberLocation(element, property.Name)?.Value, property.Name)
            );
            return null;
        }

        // A custom selector need not read any particular member, so it has no attributable property location.
        SourceLocation? GetIdentifierLocation(object element, Type type, MetamodelDescriptor descriptor) =>
            configuration.GetIdentifier(type) is null && descriptor.IdentifierMembers.Length == 1
                ? workspace.SourceMap.GetMemberLocation(element, descriptor.IdentifierMembers[0].Property.Name)?.Value
                : null;

        void Index(string identifier, object element, ModelScope scope, bool opensScope = false, SourceLocation? location = null)
        {
            var type = element.GetType();
            // Unrelated types can share an identifier; overlapping target types or sibling named scopes cannot.
            var duplicate = opensScope && scope.Children.ContainsKey(identifier);
            if (scope.Symbols.TryGetValue(identifier, out var bucket))
                foreach (var other in bucket)
                {
                    if (ReferenceEquals(other.Target, element))
                        return;
                    duplicate |= other.TargetType.IsAssignableFrom(type) || type.IsAssignableFrom(other.TargetType);
                }
            if (duplicate)
                diagnostics.Add(ModelDiagnostics.DuplicateIdentifier(identifier, DescribeScope(scope), location));
            var symbol = new ModelSymbol(identifier, scope, element, location?.Range);
            AddToBucket(scope.Symbols, identifier, symbol);
            symbols.Add(symbol);
        }
    }

    /// <summary>Names a scope for diagnostics, distinguishing global, named and anonymous scopes.</summary>
    private static string DescribeScope(ModelScope scope) =>
        scope.Owner is null ? "global scope"
        : scope.Name is { } name ? $"scope '{name}'"
        : $"the anonymous scope of '{scope.Owner.GetType()}'";

    /// <summary>Appends a value without replacing other entries for the same name.</summary>
    private static void AddToBucket<T>(Dictionary<string, List<T>> index, string key, T value)
    {
        if (!index.TryGetValue(key, out var bucket))
            index.Add(key, bucket = []);
        bucket.Add(value);
    }
}
