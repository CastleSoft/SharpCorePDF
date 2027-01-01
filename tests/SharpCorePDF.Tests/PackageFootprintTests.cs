using SharpCorePDF.Facade;

namespace SharpCorePDF.Tests;

/// <summary>Guards the package/dependency claims recorded in <c>docs/footprint.md</c> and ADR-0014.</summary>
public sealed class PackageFootprintTests
{
    /// <summary>The infrastructure assembly, which carries the facade, has no Microsoft.Extensions reference.</summary>
    [Fact]
    public void Infrastructure_assembly_has_no_Microsoft_Extensions_reference()
    {
        var references = typeof(PdfTasks).Assembly
            .GetReferencedAssemblies()
            .Select(reference => reference.Name ?? string.Empty)
            .ToArray();

        Assert.DoesNotContain(references, name => name.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal));
        Assert.Contains("SharpCorePDF.Domain", references);
        Assert.Contains("SharpCorePDF.Application", references);
    }

    /// <summary>The facade lives in the existing infrastructure package, not in a new package or assembly.</summary>
    [Fact]
    public void Facade_lives_in_the_infrastructure_assembly()
    {
        Assert.Equal("SharpCorePDF.Infrastructure", typeof(PdfTasks).Assembly.GetName().Name);
        Assert.Equal("SharpCorePDF.Facade", typeof(PdfTasks).Namespace);
    }
}
