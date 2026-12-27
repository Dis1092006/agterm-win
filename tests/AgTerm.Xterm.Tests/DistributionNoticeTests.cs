namespace AgTerm.Xterm.Tests;

// MIT asks for the copyright notices in every copy, and a publish directory or a CI artifact is a
// copy that travels without the repository. publish.proj and the workflow are not compiled by this
// project, so their wiring is pinned in source.
public sealed class DistributionNoticeTests
{
    [Fact]
    public void Publish_copies_the_license_and_the_third_party_notices_beside_the_exes()
    {
        var publish = Source("publish.proj");

        Assert.Contains(
            "<Copy SourceFiles=\"$(MSBuildThisFileDirectory)LICENSE;$(MSBuildThisFileDirectory)THIRD-PARTY-NOTICES.md\" DestinationFolder=\"$(_OutDir)\" />",
            publish, StringComparison.Ordinal);
    }

    [Fact]
    public void Ci_puts_the_license_and_the_third_party_notices_into_the_published_cli_artifact()
    {
        var workflow = Source(".github", "workflows", "tests.yml");

        Assert.Contains(
            "Copy-Item LICENSE, THIRD-PARTY-NOTICES.md \"artifacts\\publish\\agtermctl\\${{ matrix.rid }}\"",
            workflow, StringComparison.Ordinal);
        // the notices point to licenses\ for the libraries compiled into agtermctl.exe
        Assert.Contains(
            "Copy-Item licenses -Recurse \"artifacts\\publish\\agtermctl\\${{ matrix.rid }}\\licenses\"",
            workflow, StringComparison.Ordinal);
    }

    [Fact]
    public void Third_party_notices_carry_the_theme_pack_license_text_themselves()
    {
        // the publish directory has no Themes\LICENSE, so a pointer to it would lead nowhere
        var notices = Source("THIRD-PARTY-NOTICES.md");

        Assert.Equal(3, notices.Split("Permission is hereby granted, free of charge").Length - 1);
        Assert.DoesNotContain("src/AgTerm.Xterm/Themes/LICENSE", notices, StringComparison.Ordinal);
    }

    [Fact]
    public void Publish_copies_the_licenses_and_the_microsoft_terms()
    {
        var publish = Source("publish.proj");

        Assert.Contains(
            "<Copy SourceFiles=\"@(_LicenseFile)\" DestinationFolder=\"$(_OutDir)\\licenses\" />",
            publish, StringComparison.Ordinal);
        Assert.Contains("<_LicenseFile Include=\"$(MSBuildThisFileDirectory)licenses\\*\" />", publish, StringComparison.Ordinal);
        Assert.Contains(
            "<Copy SourceFiles=\"$(MSBuildThisFileDirectory)MICROSOFT-TERMS.txt\" DestinationFolder=\"$(_OutDir)\" />",
            publish, StringComparison.Ordinal);
    }

    [Fact]
    public void Third_party_notices_point_to_every_license_file()
    {
        var notices = Source("THIRD-PARTY-NOTICES.md");
        string[] sections =
        [
            "## .NET runtime", "## Windows App SDK", "## Windows SDK projections", "## WebView2", "## Markdig", "## System.CommandLine",
        ];

        Assert.All(sections, section => Assert.Contains(section, notices, StringComparison.Ordinal));
        var files = Directory.GetFiles(Path.Combine(FindRepoRoot(), "licenses")).Select(Path.GetFileName).ToArray();
        Assert.Equal(12, files.Length);
        Assert.All(files, file => Assert.Contains($"`licenses\\{file}`", notices, StringComparison.Ordinal));
    }

    [Fact]
    public void Microsoft_terms_name_both_sdk_licenses()
    {
        var terms = Source("MICROSOFT-TERMS.txt");

        foreach (var license in new[] { "windows-app-sdk-license.txt", "windows-sdk-license.txt" })
        {
            Assert.Contains($"licenses\\{license}", terms, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(FindRepoRoot(), "licenses", license)), license);
        }
    }

    [Fact]
    public void Release_notes_have_known_issues_and_no_terms_notice()
    {
        // the release workflow appends the terms notice, so a notes file that has it would print it twice
        var notes = Directory.GetFiles(Path.Combine(FindRepoRoot(), "docs", "release-notes"), "v*.md");

        Assert.NotEmpty(notes);
        Assert.All(notes, file =>
        {
            var text = File.ReadAllText(file);
            Assert.Contains("\n## Known issues", text.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);
            Assert.DoesNotContain("the Microsoft component terms", text, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void The_executables_carry_the_copyright()
    {
        Assert.Contains("<Copyright>Copyright (c) 2026 Dmitry Samsonov</Copyright>", Source("Directory.Build.props"), StringComparison.Ordinal);
    }

    private static string Source(params string[] parts) =>
        File.ReadAllText(Path.Combine([FindRepoRoot(), .. parts]));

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
