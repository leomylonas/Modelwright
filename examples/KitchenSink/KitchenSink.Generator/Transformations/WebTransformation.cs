using KitchenSink.Generator.Metamodel;
using KitchenSink.Generator.Shared;
using KitchenSink.Generator.Templates;
using Modelwright.Core;
using Modelwright.Generation;

namespace KitchenSink.Generator.Transformations;

/// <summary>Emits the TypeScript types for entities and enums.</summary>
public static class WebTransformation
{
    public static void Emit(WorkspaceSnapshot workspace, GenerationEmissionContext context)
    {
        var types = $"{KitchenSinkGenerator.WebOutputDirectory}/types";

        foreach (var enumeration in workspace.GetRoots<Enumeration>())
            context.Emit(
                $"{types}/{enumeration.Name}.ts",
                () => TemplateRenderer.Normalize(new TsEnumTemplate(enumeration).TransformText()),
                GenerationMode.Overwrite,
                "TsEnumTemplate.tt"
            );

        foreach (var entity in workspace.GetRoots<Entity>())
            context.Emit(
                $"{types}/{entity.Name}.ts",
                () => TemplateRenderer.Normalize(new TsInterfaceTemplate(entity).TransformText()),
                GenerationMode.Overwrite,
                "TsInterfaceTemplate.tt",
                StableId(entity, "type")
            );

        foreach (var entity in workspace.GetRoots<Entity>())
        {
            context.Emit(
                $"{KitchenSinkGenerator.WebOutputDirectory}/components/{entity.Name}Form.tsx",
                () => TemplateRenderer.Normalize(new FormTemplate(entity).TransformText()),
                GenerationMode.PreserveRegions,
                "FormTemplate.tt",
                StableId(entity, "form")
            );

            context.Emit(
                $"{KitchenSinkGenerator.WebPagesDirectory}/{entity.Name}Page.tsx",
                () => TemplateRenderer.Normalize(new PageTemplate(entity).TransformText()),
                GenerationMode.CreateOnly,
                "PageTemplate.tt"
            );
        }
    }

    /// <summary>The identity of an entity's output that survives renames, or null to fall back to the path.</summary>
    private static string? StableId(Entity entity, string output) =>
        entity.Key is null ? null : $"{entity.Key}.{output}";
}
