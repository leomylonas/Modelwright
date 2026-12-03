using KitchenSink.Generator.Metamodel;
using KitchenSink.Generator.Shared;
using KitchenSink.Generator.Templates;
using Modelwright.Core;
using Modelwright.Generation;

namespace KitchenSink.Generator.Transformations;

/// <summary>Emits the C# entity, enum, DTO and service files. All are fully generated, so each is written in Overwrite mode.</summary>
public static class CSharpTransformation
{
    /// <summary>Plans overwrite-mode C# output for the workspace's enums, entities, DTOs, and services.</summary>
    public static void Emit(WorkspaceSnapshot workspace, GenerationEmissionContext context)
    {
        var application = workspace.GetRoots<Application>().Single();
        var output = KitchenSinkGenerator.OutputDirectory;

        foreach (var enumeration in workspace.GetRoots<Enumeration>())
            context.Emit(
                $"{output}/Enums/{enumeration.Name}.g.cs",
                () => TemplateText.Normalize(new EnumTemplate(enumeration, application.Namespace).TransformText()),
                OutputMode.Overwrite,
                "EnumTemplate.tt"
            );

        foreach (var entity in workspace.GetRoots<Entity>())
        {
            context.Emit(
                $"{output}/Entities/{entity.Name}.g.cs",
                () => TemplateText.Normalize(new EntityTemplate(entity, application.Namespace).TransformText()),
                OutputMode.Overwrite,
                "EntityTemplate.tt"
            );
            context.Emit(
                $"{output}/Dtos/{entity.Name}Dto.g.cs",
                () => TemplateText.Normalize(new DtoTemplate(entity, application.Namespace).TransformText()),
                OutputMode.Overwrite,
                "DtoTemplate.tt"
            );
        }

        foreach (var service in application.Services)
            context.Emit(
                $"{output}/Services/{service.Name}.g.cs",
                () => TemplateText.Normalize(new ServiceTemplate(service, application.Namespace).TransformText()),
                OutputMode.Overwrite,
                "ServiceTemplate.tt"
            );
    }
}
