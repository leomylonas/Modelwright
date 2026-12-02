using System.Reflection;
using System.Runtime.Versioning;
using Xunit;

namespace Modelwright.Generation.Tests;

public class PackageSmokeTests
{
    [Fact]
    public void PackageTargetsNet10()
    {
        var assembly = Assembly.Load("Modelwright.Generation");
        var target = assembly.GetCustomAttribute<TargetFrameworkAttribute>();

        Assert.Equal(".NETCoreApp,Version=v10.0", target?.FrameworkName);
    }
}
