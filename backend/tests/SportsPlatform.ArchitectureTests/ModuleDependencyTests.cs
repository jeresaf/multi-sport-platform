using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace SportsPlatform.ArchitectureTests;

// docs/architecture/modules.md, Dependency order: a module (and its Contracts) may reference the Contracts of the
// modules its arrow names, and Platform's ("Platform ◄── everything"); nothing downstream. ModuleBoundaryTests checks
// that modules reference Contracts only; this checks which (S07 slice review, before S08's Team Operations).
public sealed partial class ModuleDependencyTests
{
    private const string _platform = "Platform";

    [Fact]
    public void Modules_reference_only_the_Contracts_their_arrow_in_modules_md_names()
    {
        var arrows = Arrows();
        var violations = ProjectFiles()
            .SelectMany(project =>
            {
                var module = ModuleOf(Path.GetFileNameWithoutExtension(project));
                var allowed = arrows.TryGetValue(module, out var upstream) ? upstream : [];
                return ContractsReferences(project)
                    .Where(reference => reference != module && reference != _platform && !allowed.Contains(reference))
                    .Select(reference => $"{Path.GetFileNameWithoutExtension(project)} -> {reference}.Contracts");
            })
            .ToList();

        violations.ShouldBeEmpty("add the arrow to docs/architecture/modules.md first, if the dependency is intended");
    }

    [Fact]
    public void Every_module_in_the_source_tree_has_an_arrow_in_modules_md()
    {
        var arrows = Arrows();
        var missing = ProjectFiles()
            .Select(project => ModuleOf(Path.GetFileNameWithoutExtension(project)))
            .Distinct()
            .Where(module => module != _platform && !arrows.ContainsKey(module))
            .ToList();

        missing.ShouldBeEmpty();
    }

    [Fact]
    public void Arrows_are_read_from_modules_md()
    {
        var arrows = Arrows();

        arrows["TeamOperations"].ShouldBe(["Registry", "SportsConfiguration", "Tenancy"], ignoreOrder: true);
        arrows["Tenancy"].ShouldBe([_platform, "SportsConfiguration"], ignoreOrder: true);
        arrows["Competitions"].ShouldContain("TeamOperations");
    }

    // "Team Operations ──► Registry, Sports Configuration (read: …)" → TeamOperations: Registry, SportsConfiguration.
    private static Dictionary<string, HashSet<string>> Arrows()
    {
        var path = Path.Combine(SolutionAssemblies.BackendDirectory, "..", "docs", "architecture", "modules.md");
        var lines = File.ReadAllLines(path)
            .SkipWhile(line => line != "## Dependency order")
            .SkipWhile(line => line != "```text")
            .Skip(1)
            .TakeWhile(line => line != "```");
        var arrows = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var line in lines.Where(line => line.Contains("──►", StringComparison.Ordinal)))
        {
            var parts = line.Split("──►", 2);
            arrows[NameOf(parts[0])] = [.. Parenthetical().Replace(parts[1], string.Empty)
                .Split(',')
                .Select(NameOf)
                .Where(name => name.Length > 0)];
        }

        return arrows;
    }

    // "Tenancy & Commercial" → Tenancy, "Sports Configuration" → SportsConfiguration: the project's name.
    private static string NameOf(string text) =>
        string.Concat(text.Split('&')[0].Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static string ModuleOf(string projectName)
    {
        var name = projectName[SolutionAssemblies.ModulePrefix.Length..];
        return name.EndsWith(".Contracts", StringComparison.Ordinal) ? name[..^".Contracts".Length] : name;
    }

    private static IEnumerable<string> ContractsReferences(string project) => XDocument.Load(project)
        .Descendants("ProjectReference")
        .Select(reference => Path.GetFileNameWithoutExtension(
            reference.Attribute("Include")!.Value.Replace('\\', Path.DirectorySeparatorChar)))
        .Where(name => name.StartsWith(SolutionAssemblies.ModulePrefix, StringComparison.Ordinal)
            && name.EndsWith(".Contracts", StringComparison.Ordinal))
        .Select(ModuleOf);

    private static string[] ProjectFiles() => Directory.GetFiles(
        Path.Combine(SolutionAssemblies.BackendDirectory, "src", "Modules"), "*.csproj", SearchOption.AllDirectories);

    [GeneratedRegex(@"\([^)]*\)")]
    private static partial Regex Parenthetical();
}
