using Modelwright.Core;

namespace Modelwright.Generation;

/// <summary>The state shared by the steps of one planning run.</summary>
internal sealed class PlanState(GenerationPathPolicy policy, string canonicalRoot, bool useCrLf, List<Diagnostic> diagnostics)
{
    internal GenerationPathPolicy Policy { get; } = policy;
    internal string CanonicalRoot { get; } = canonicalRoot;
    internal bool UseCrLf { get; } = useCrLf;
    internal List<Diagnostic> Diagnostics { get; } = diagnostics;

    /// <summary>
    /// The owned outputs by root-relative path, matched ignoring case so an emitted path that differs from an owned path only by case
    /// finds it and is rejected as an alias. <see cref="OutputIdentities"/> compares paths and stable IDs exactly: by then aliases
    /// are rejected, and a stable ID is an opaque string.
    /// </summary>
    internal Dictionary<string, OwnedOutput> Owned { get; } = new(GenerationPathPolicy.PathAliasComparer);
    internal List<PlannedFile> Files { get; } = [];
    internal List<ManifestEntry> Entries { get; } = [];

    /// <summary>The root-relative path being planned, reported if an I/O failure interrupts planning.</summary>
    internal string? CurrentPath { get; set; }

    /// <summary>Applies the run's output line endings without changing the canonical bytes used for hashing.</summary>
    internal byte[] WithOutputLineEndings(byte[] canonical)
    {
        ReadOnlySpan<byte> bytes = canonical;
        var lineEndings = UseCrLf ? bytes.Count((byte)'\n') : 0;
        if (lineEndings == 0)
            return canonical;

        var output = new byte[canonical.Length + lineEndings];
        var offset = 0;
        foreach (var value in bytes)
        {
            if (value == '\n')
                output[offset++] = (byte)'\r';
            output[offset++] = value;
        }
        return output;
    }
}
