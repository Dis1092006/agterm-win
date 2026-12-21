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

    [Theory]
    [InlineData("public string IconData => PathMarkup.OrEmpty(SidebarSessionIcon.PathData(a, b));")]
    [InlineData("public string ShapeData\n    {\n        get => PathMarkup.OrEmpty((string?)GetValue(ShapeDataProperty));")]
    [InlineData("public string MarkData => PathMarkup.OrEmpty(Mark switch\n    {\n        PaletteMark.Flag => FlagData,\n        _ => null,\n    });")]
    public void A_getter_wrapped_whole_in_the_helper_passes(string declaration) =>
        Assert.True(WrappedInHelper(declaration));

    [Theory]
    [InlineData("public string MarkData => HasMark ? PathMarkup.OrEmpty(GetMarkData()) : \"\";")]
    [InlineData("public string MarkData => PathMarkup.OrEmpty(a) + b;")]
    [InlineData("public string IconData => SidebarSessionIcon.PathData(a, b);")]
    public void A_getter_with_a_branch_outside_the_helper_fails(string declaration) =>
        Assert.False(WrappedInHelper(declaration));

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
        foreach (var declaration in declarations.Where(declaration => !WrappedInHelper(declaration)))
        {
            yield return $"{property}: does not go through PathMarkup.OrEmpty: {declaration.ReplaceLineEndings(" ")}";
        }
    }

    private static bool WrappedInHelper(string declaration)
    {
        const string helper = "PathMarkup.OrEmpty(";
        var arrow = declaration.IndexOf("=>", StringComparison.Ordinal);
        if (arrow < 0) return false;
        var expression = declaration[(arrow + 2)..].Trim().TrimEnd(';').TrimEnd();
        if (!expression.StartsWith(helper, StringComparison.Ordinal)) return false;
        var depth = 0;
        for (var i = helper.Length - 1; i < expression.Length; i++)
        {
            if (expression[i] == '(') depth++;
            else if (expression[i] == ')' && --depth == 0) return i == expression.Length - 1;
        }
        return false;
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
