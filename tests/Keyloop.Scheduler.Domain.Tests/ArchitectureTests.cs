using System.Reflection;
using System.Text.Json;
using Xunit;

namespace Keyloop.Scheduler.Domain.Tests;

// Enforces the first two rows of the code-layout section 2 reference table, with no extra package.
//
// Two views are combined, because each misses what the other sees:
// - Assembly.GetReferencedAssemblies() lists what the compiled code uses. The compiler leaves out
//   a reference that no code uses, so an unused PackageReference would pass unnoticed.
// - The test project's deps.json lists what each project declares (PackageReference and
//   ProjectReference), used or not.
[Trait("Category", "Unit")]
public class ArchitectureTests
{
    [Fact]
    // T1-01
    public void DomainAssembly__ReferencesAndDeclaredDependencies__ContainNoForbiddenName()
    {
        AssertNoForbiddenReferences(
            typeof(ServiceInterval).Assembly,
            "Npgsql",
            "Dapper",
            "Microsoft.AspNetCore",
            "Keyloop.Scheduler.Application",
            "Keyloop.Scheduler.Persistence",
            "Keyloop.Scheduler.Api",
            "Keyloop.Scheduler.Migrator");
    }

    [Fact]
    // T1-02
    public void ApplicationAssembly__ReferencesAndDeclaredDependencies__ContainNoForbiddenName()
    {
        AssertNoForbiddenReferences(
            typeof(Application.BookingService).Assembly,
            "Npgsql",
            "Dapper",
            "Microsoft.AspNetCore",
            // No logging or DI package: booking outcomes go through IBookingOutcomeSink, and the
            // Api registers the Application services (code-layout sections 2 and 5).
            "Microsoft.Extensions",
            "Keyloop.Scheduler.Persistence",
            "Keyloop.Scheduler.Api",
            "Keyloop.Scheduler.Migrator");
    }

    private static void AssertNoForbiddenReferences(Assembly assembly, params string[] forbiddenPrefixes)
    {
        var usedByCode = assembly.GetReferencedAssemblies()
            .Select(reference => reference.Name ?? string.Empty);

        var declaredInProject = DeclaredDependencies(assembly.GetName().Name!);

        var offending = usedByCode
            .Concat(declaredInProject)
            .Where(name => forbiddenPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal)))
            .Distinct()
            .Order()
            .ToList();

        Assert.Empty(offending);
    }

    private static List<string> DeclaredDependencies(string projectName)
    {
        var testAssemblyName = typeof(ArchitectureTests).Assembly.GetName().Name;
        var depsFile = Path.Combine(AppContext.BaseDirectory, $"{testAssemblyName}.deps.json");
        using var document = JsonDocument.Parse(File.ReadAllText(depsFile));

        var dependencies = new List<string>();
        foreach (var target in document.RootElement.GetProperty("targets").EnumerateObject())
        {
            foreach (var library in target.Value.EnumerateObject())
            {
                var isProject = library.Name.StartsWith(projectName + "/", StringComparison.Ordinal);
                if (isProject && library.Value.TryGetProperty("dependencies", out var declared))
                {
                    dependencies.AddRange(declared.EnumerateObject().Select(dependency => dependency.Name));
                }
            }
        }

        return dependencies;
    }
}
