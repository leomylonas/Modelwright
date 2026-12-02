# Contributing to Modelwright

Install the .NET 10 SDK specified in [global.json](global.json). From the repository root, run:

```sh
dotnet restore
dotnet build --no-restore --configuration Release -warnaserror
dotnet test --no-build --configuration Release
```

To build the four NuGet packages locally, run `dotnet pack --configuration Release --output artifacts`.
