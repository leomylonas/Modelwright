namespace Modelwright.Core;

public sealed partial class ModelRegistry
{
    /// <summary>Applies the query's scope policy and records both compatible candidates and wrong-type matches.</summary>
    private CandidateMatch Lookup(ReferenceQuery query)
    {
        var match = new CandidateMatch();
        var name = query.Identifier;
        switch (query.Policy)
        {
            case ReferencePolicy.Global:
                if (IsSegment(name))
                    Visit(GlobalScope, name);
                break;
            case ReferencePolicy.Local:
                if (IsSegment(name))
                    Visit(query.Scope, name);
                break;
            case ReferencePolicy.Ancestors:
                // A wrong-type name in a nearer scope does not hide a compatible target farther out.
                if (IsSegment(name))
                    for (ModelScope? scope = query.Scope; scope is not null && match.First is null; scope = scope.Parent)
                        Visit(scope, name);
                break;
            case ReferencePolicy.Qualified:
                if (IsSegment(name))
                    Visit(GlobalScope, name);
                else if (!string.IsNullOrWhiteSpace(name))
                {
                    var segments = name.Split('.');
                    if (segments.All(static segment => !string.IsNullOrWhiteSpace(segment)))
                        VisitQualified(GlobalScope, segments, 0);
                }
                break;
            case ReferencePolicy.Custom:
                if (customResolver is null)
                    throw new InvalidOperationException("Custom reference policy requires a workspace reference resolver.");
                foreach (var symbol in customResolver(this, query))
                {
                    if (!ReferenceEquals(symbol.Scope.Root, GlobalScope))
                        throw new InvalidOperationException("A custom reference resolver must return symbols from this workspace.");
                    if (!match.ContainsTarget(symbol.Target))
                        Consider(symbol);
                }
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(query), query.Policy, "Unknown reference policy.");
        }
        return match;

        void Visit(ModelScope scope, string segment)
        {
            if (!scope.Symbols.TryGetValue(segment, out var bucket))
                return;
            foreach (var symbol in bucket)
                Consider(symbol);
        }

        void Consider(ModelSymbol symbol)
        {
            if (query.TargetType.IsAssignableFrom(symbol.TargetType))
                match.Add(symbol);
            else
                match.WrongType = true;
        }

        // A qualified path may cross multiple same-named scopes already reported as duplicates.
        void VisitQualified(ModelScope scope, string[] segments, int index)
        {
            var segment = segments[index];
            if (index == segments.Length - 1)
                Visit(scope, segment);
            else if (scope.Children.TryGetValue(segment, out var children))
                foreach (var child in children)
                    VisitQualified(child, segments, index + 1);
        }
    }

    /// <summary>Tests whether a name can be used as one segment of a qualified identifier.</summary>
    private static bool IsSegment([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? name) => !string.IsNullOrWhiteSpace(name) && !name.Contains('.');

    private struct CandidateMatch
    {
        internal ModelSymbol? First { get; private set; }
        internal List<ModelSymbol>? Multiple { get; private set; }
        internal bool WrongType { get; set; }

        /// <summary>Records a compatible symbol, allocating a list only once the match is ambiguous.</summary>
        internal void Add(ModelSymbol symbol)
        {
            if (First is null)
                First = symbol;
            else
                (Multiple ??= [First]).Add(symbol);
        }

        /// <summary>Checks target identity so custom resolution can collapse aliases for the same object.</summary>
        internal readonly bool ContainsTarget(object target)
        {
            if (ReferenceEquals(First?.Target, target))
                return true;
            if (Multiple is not null)
                foreach (var symbol in Multiple)
                    if (ReferenceEquals(symbol.Target, target))
                        return true;
            return false;
        }
    }
}
