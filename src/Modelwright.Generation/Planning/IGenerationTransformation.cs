using Modelwright.Core;

namespace Modelwright.Generation;

/// <summary>Emits generation candidates from a validated workspace snapshot.</summary>
public interface IGenerationTransformation
{
    /// <summary>Emits candidate text outputs without writing them to disk.</summary>
    void Emit(WorkspaceSnapshot workspace, GenerationEmissionContext context);
}
