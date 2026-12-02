namespace KitchenSink.Generator.Templates;

/// <summary>The service operations, rendered either as interface members or as in-memory implementations.</summary>
public partial class ServiceMethodFragment(string entity, bool readOnly, bool implementation)
{
    private string Entity { get; } = entity;

    private bool ReadOnly { get; } = readOnly;

    private bool Implementation { get; } = implementation;
}
