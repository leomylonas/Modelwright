using System.Reflection;
using System.Runtime.Versioning;
using Xunit;

namespace Modelwright.Cli.Tests;

public class PackageSmokeTests
{
    [Fact]
    public void PackageTargetsNet10()
    {
        var assembly = Assembly.Load("Modelwright.Cli");
        var target = assembly.GetCustomAttribute<TargetFrameworkAttribute>();

        Assert.Equal(".NETCoreApp,Version=v10.0", target?.FrameworkName);
    }
}
