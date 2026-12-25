using System.Reflection;
using GestaoPro.Application.Services;
using GestaoPro.Contracts.Dashboard;
using GestaoPro.Core.Entities;
using GestaoPro.Infrastructure.Persistence;

namespace GestaoPro.UnitTests;

public sealed class ArchitectureBoundaryTests
{
    [Fact]
    public void Core_ShouldNotDependOnOtherApplicationLayers()
    {
        AssertDoesNotReference(
            typeof(Product).Assembly,
            "GestaoPro.Application",
            "GestaoPro.Contracts",
            "GestaoPro.Infrastructure",
            "GestaoPro.Desktop",
            "GestaoPro.Api");
    }

    [Fact]
    public void Contracts_ShouldNotDependOnDomainOrInfrastructure()
    {
        AssertDoesNotReference(
            typeof(DashboardSnapshotDto).Assembly,
            "GestaoPro.Core",
            "GestaoPro.Application",
            "GestaoPro.Infrastructure",
            "Microsoft.EntityFrameworkCore");
    }

    [Fact]
    public void Application_ShouldNotDependOnInfrastructureOrEntryPoints()
    {
        AssertDoesNotReference(
            typeof(StoreOperationsService).Assembly,
            "GestaoPro.Infrastructure",
            "GestaoPro.Desktop",
            "GestaoPro.Api",
            "Microsoft.EntityFrameworkCore");
    }

    [Fact]
    public void Infrastructure_ShouldNotDependOnEntryPoints()
    {
        AssertDoesNotReference(
            typeof(SqliteStoreDataStore).Assembly,
            "GestaoPro.Desktop",
            "GestaoPro.Api");
    }

    private static void AssertDoesNotReference(Assembly assembly, params string[] prohibitedReferences)
    {
        var references = assembly.GetReferencedAssemblies().Select(reference => reference.Name);
        foreach (var prohibitedReference in prohibitedReferences)
        {
            Assert.DoesNotContain(prohibitedReference, references);
        }
    }
}
