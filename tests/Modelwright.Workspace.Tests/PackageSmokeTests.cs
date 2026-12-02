using System.Reflection;
using System.Runtime.Versioning;
using Xunit;

namespace Modelwright.Workspace.Tests;

public class PackageSmokeTests
{
    [Theory]
    [InlineData("Modelwright.Core")]
    [InlineData("Modelwright.Yaml")]
    public void PackageTargetsNet10(string packageName)
    {
        var assembly = Assembly.Load(packageName);
        var target = assembly.GetCustomAttribute<TargetFrameworkAttribute>();

        Assert.Equal(".NETCoreApp,Version=v10.0", target?.FrameworkName);
    }
}
