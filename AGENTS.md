## Agent skills

### Issue tracker

Issues live in GitHub Issues (leomylonas/Modelwright) via the `gh` CLI. See `docs/agents/issue-tracker.md`.

### Domain docs

Single-context: one `GLOSSARY.md` and `docs/adr/` at the repo root. See `docs/agents/domain.md`.

## Conventions

### C# formatting

After editing any C# file, format it with CSharpier before finishing. The tool is pinned in `.config/dotnet-tools.json` (config in `.csharpierrc.json`, editor settings in `.editorconfig`); run `dotnet tool restore` first if `dotnet csharpier --version` fails:

```
dotnet csharpier format <changed .cs files>
```

Pass the files you changed, not the whole repository. `dotnet csharpier check .` must be clean; CI-style verification uses it. `examples/KitchenSink/.config/dotnet-tools.json` is a second manifest the example's formatter tests need; keep the CSharpier version in both in step.

### Line endings

Standardise on Linux line endings (LF) for every file. Never write CRLF, whatever the host OS. Do not convert existing files wholesale; fix line endings only in files you are already changing.
