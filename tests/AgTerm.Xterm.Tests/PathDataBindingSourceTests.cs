using System.Text.RegularExpressions;

namespace AgTerm.Xterm.Tests;

/// <summary>
/// x:Bind parses a bound string into a Path's Geometry even while the Path is collapsed. A null or empty
/// string there fails XAML with E_INVALIDARG when the rows are torn down, and that ends the process. Every
/// property bound to a Path's data goes through one helper that turns null and empty into an empty figure.
/// </summary>
public sealed partial class PathDataBindingSourceTests
{
    [Fact]
    public void Every_property_bound_to_path_data_goes_through_the_helper()
    {
        var app = Path.Combine(FindRepoRoot(), "src", "AgTerm.App");
        var code = Directory.EnumerateFiles(app, "*.cs").Select(File.ReadAllText).ToList();
        var bound = Directory.EnumerateFiles(app, "*.xaml")
            .SelectMany(file => PathDataBinding().Matches(File.ReadAllText(file)).Select(match => match.Groups["property"].Value))
            .Distinct()
            .ToList();
        Assert.NotEmpty(bound);

        var problems = bound.SelectMany(property => Problems(property, code)).ToList();

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    private static IEnumerable<string> Problems(string property, IReadOnlyList<string> code)
    {
        var declarations = code
            .SelectMany(source => Regex.Matches(source, $@"public string\?? {Regex.Escape(property)}\b[^;]*;").Select(match => match.Value))
            .ToList();
        if (declarations.Count == 0)
        {
            yield return $"{property}: bound to path data, but no 'public string {property}' found in src/AgTerm.App";
            yield break;
        }
        foreach (var declaration in declarations.Where(declaration => !declaration.Contains("PathMarkup.OrEmpty(", StringComparison.Ordinal)))
        {
            yield return $"{property}: does not go through PathMarkup.OrEmpty: {declaration.ReplaceLineEndings(" ")}";
        }
    }

    [GeneratedRegex(@"\b(Data|ShapeData)=""\{x:Bind (?<property>[\w.]+)")]
    private static partial Regex PathDataBinding();

    private static string FindRepoRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AgTerm.slnx")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("Could not find the repository root.");
    }
}
