using Modelwright.Core;
using Xunit;

namespace Modelwright.Generation.Tests;

public class ModelDataTypesTests
{
    [Fact]
    public void Registers_referenceable_defaults_in_the_callers_metamodel_without_target_mappings()
    {
        var workspace = new WorkspaceBuilder()
            .AddDefaultModelDataTypes(name => new PrimitiveType(name))
            .AddProgrammaticModel(() => new PrimitiveType("money"))
            .AddProgrammaticModel(() =>
                new PrimitiveReferences([
                    new("string"),
                    new("int"),
                    new("long"),
                    new("decimal"),
                    new("bool"),
                    new("date"),
                    new("datetime"),
                    new("guid"),
                    new("money"),
                ])
            );

        var snapshot = workspace.Build();

        Assert.Empty(snapshot.Diagnostics);
        var references = Assert.Single(snapshot.GetRoots<PrimitiveReferences>());
        Assert.Equal(
            ["string", "int", "long", "decimal", "bool", "date", "datetime", "guid", "money"],
            references.Types.Select(reference => reference.Value.Name)
        );
    }

    [Fact]
    public void Creates_fresh_defaults_for_each_snapshot()
    {
        var workspace = new WorkspaceBuilder().AddDefaultModelDataTypes(name => new PrimitiveType(name));

        var first = workspace.Build().GetRoots<PrimitiveType>().Single(type => type.Name == "date");
        var second = workspace.Build().GetRoots<PrimitiveType>().Single(type => type.Name == "date");

        Assert.NotSame(first, second);
    }

    [Theory]
    [InlineData(ModelDataTypes.String, "string", typeof(string), "string")]
    [InlineData(ModelDataTypes.Int, "int", typeof(int), "number")]
    [InlineData(ModelDataTypes.Long, "long", typeof(long), "number")]
    [InlineData(ModelDataTypes.Decimal, "decimal", typeof(decimal), "number")]
    [InlineData(ModelDataTypes.Bool, "bool", typeof(bool), "boolean")]
    [InlineData(ModelDataTypes.Date, "DateOnly", typeof(DateOnly), "Date")]
    [InlineData(ModelDataTypes.DateTime, "DateTime", typeof(DateTime), "Date")]
    [InlineData(ModelDataTypes.Guid, "Guid", typeof(Guid), "string")]
    public void Maps_standard_types_to_both_targets_without_a_workspace(string name, string csharp, Type clrType, string typescript)
    {
        Assert.Equal((csharp, clrType), ModelDataTypes.ToCSharp(name));
        Assert.Equal(typescript, ModelDataTypes.ToTypeScript(name));
    }

    [Theory]
    [InlineData("money")]
    [InlineData("number")]
    [InlineData("boolean")]
    [InlineData("Date")]
    public void Rejects_unknown_identifiers_instead_of_emitting_them_as_target_types(string name)
    {
        var csharp = Assert.Throws<NotSupportedException>(() => ModelDataTypes.ToCSharp(name));
        var typescript = Assert.Throws<NotSupportedException>(() => ModelDataTypes.ToTypeScript(name));

        Assert.Contains($"'{name}'", csharp.Message, StringComparison.Ordinal);
        Assert.Contains($"'{name}'", typescript.Message, StringComparison.Ordinal);
    }

    private sealed record PrimitiveType([property: ModelIdentifier] string Name);

    private sealed record PrimitiveReferences(IReadOnlyList<ModelReference<PrimitiveType>> Types);
}
