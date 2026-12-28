namespace AgTerm.Xterm.Tests;

// The release job runs for the first time on a real tag, because pull requests skip it, so the parts of
// release.yml a pull request cannot exercise are pinned here.
public sealed class ReleaseWorkflowTests
{
    private static readonly string[] PullRequestPaths =
    [
        ".github/workflows/release.yml",
        "publish.proj",
        "tools/get-release-version.ps1",
        "tools/check-app-starts.ps1",
        "tools/check-runtime-notices.ps1",
        "tools/check-release-zip.ps1",
        "licenses/**",
        "THIRD-PARTY-NOTICES.md",
        "MICROSOFT-TERMS.txt",
        "docs/release-notes/**",
    ];

    [Fact]
    public void Every_workflow_uses_only_github_owned_actions()
    {
        // the repository allows GitHub-owned actions only, so any other action fails the run
        foreach (var file in Directory.GetFiles(Path.Combine(AppRestore.RepoRoot, ".github", "workflows"), "*.yml"))
        {
            var uses = File.ReadAllLines(file)
                .Select(line => line.Trim())
                .Where(line => line.StartsWith("- uses:", StringComparison.Ordinal) || line.StartsWith("uses:", StringComparison.Ordinal))
                .Select(line => line[(line.IndexOf("uses:", StringComparison.Ordinal) + "uses:".Length)..].Trim());
            Assert.All(uses, action => Assert.StartsWith("actions/", action, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void The_release_runs_on_tags_and_on_pull_requests_that_touch_it()
    {
        var workflow = ReadWorkflow();

        Assert.Contains("tags: ['v*']", workflow, StringComparison.Ordinal);
        var paths = workflow[workflow.IndexOf("  pull_request:\n    paths:\n", StringComparison.Ordinal)..];
        Assert.All(PullRequestPaths, path => Assert.Contains($"      - '{path}'\n", paths, StringComparison.Ordinal));
    }

    [Fact]
    public void The_workflow_grants_only_read_access_by_default()
    {
        Assert.Contains("\npermissions:\n  contents: read\n", ReadWorkflow(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_release_job_runs_only_for_a_tag_and_after_both_builds()
    {
        var workflow = ReadWorkflow();

        Assert.Contains("if: startsWith(github.ref, 'refs/tags/v')", workflow, StringComparison.Ordinal);
        Assert.Contains("needs: build", workflow, StringComparison.Ordinal);
        Assert.Contains("git merge-base --is-ancestor", workflow, StringComparison.Ordinal);
        Assert.Contains("get-release-version.ps1 -Tag", workflow, StringComparison.Ordinal);
    }

    [Fact]
    public void The_release_is_a_draft_with_attested_zips_and_sums()
    {
        var workflow = ReadWorkflow();

        Assert.Contains("actions/attest-build-provenance@", workflow, StringComparison.Ordinal);
        Assert.Contains("subject-path: agterm-win-*.zip", workflow, StringComparison.Ordinal);
        Assert.Contains("sha256sum agterm-win-*.zip > SHA256SUMS.txt", workflow, StringComparison.Ordinal);
        Assert.Contains("gh release create \"$GITHUB_REF_NAME\" --draft --verify-tag --notes-file notes.md", workflow, StringComparison.Ordinal);
        Assert.DoesNotContain("--generate-notes", workflow, StringComparison.Ordinal);
    }

    [Fact]
    public void The_release_job_checks_out_before_it_downloads_the_zips()
    {
        // a checkout empties a workspace that is not its repository yet, so the zips would be gone
        var release = ReleaseJob();

        Assert.True(
            release.IndexOf("actions/checkout@", StringComparison.Ordinal) < release.IndexOf("actions/download-artifact@", StringComparison.Ordinal),
            "the release job must check out before it downloads the zips");
    }

    [Fact]
    public void The_release_notes_are_the_written_file_and_then_the_terms_notice()
    {
        var release = ReleaseJob();

        Assert.Contains("docs/release-notes/${GITHUB_REF_NAME}.md", release, StringComparison.Ordinal);
        Assert.Contains("no release notes: docs/release-notes/", release, StringComparison.Ordinal);
        var notes = release.IndexOf("cat \"docs/release-notes/${GITHUB_REF_NAME}.md\" > notes.md", StringComparison.Ordinal);
        var terms = release.IndexOf("read and agree to [the Microsoft component terms]", StringComparison.Ordinal);
        Assert.True(notes >= 0 && terms > notes, "notes.md gets the written notes first, then the terms notice");
        Assert.Contains("/blob/${GITHUB_REF_NAME}/MICROSOFT-TERMS.txt", release, StringComparison.Ordinal);
    }

    [Fact]
    public void The_build_checks_the_runtime_notices_against_the_publish()
    {
        Assert.Contains("tools/check-runtime-notices.ps1 -AppDir", ReadWorkflow(), StringComparison.Ordinal);
    }

    [Fact]
    public void Both_architectures_are_built_on_native_runners_and_started()
    {
        var workflow = ReadWorkflow();

        Assert.Contains("windows-11-arm", workflow, StringComparison.Ordinal);
        Assert.Contains("-p:RunnablePlatform=", workflow, StringComparison.Ordinal);
        Assert.Contains("RunnableOutDir=$env:RUNNER_TEMP\\agterm-win", workflow, StringComparison.Ordinal);
        Assert.Contains("tools/check-app-starts.ps1", workflow, StringComparison.Ordinal);
    }

    [Fact]
    public void The_build_checks_each_zip_for_its_architecture()
    {
        Assert.Contains("./tools/check-release-zip.ps1 -Zip \"agterm-win-${{ steps.version.outputs.version }}-${{ matrix.arch }}.zip\" -Arch \"${{ matrix.arch }}\"", ReadWorkflow(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_release_builds_from_scratch_without_a_cache()
    {
        // setup-dotnet caches nothing unless asked, and a restored cache would put old files into a release
        var workflow = ReadWorkflow();

        Assert.DoesNotContain("actions/cache", workflow, StringComparison.Ordinal);
        Assert.DoesNotContain(workflow.Split('\n'), line => line.TrimStart().StartsWith("cache:", StringComparison.Ordinal));
    }

    private static string ReleaseJob()
    {
        var workflow = ReadWorkflow();
        return workflow[workflow.IndexOf("\n  release:\n", StringComparison.Ordinal)..];
    }

    private static string ReadWorkflow() =>
        File.ReadAllText(Path.Combine(AppRestore.RepoRoot, ".github", "workflows", "release.yml"))
            .Replace("\r\n", "\n", StringComparison.Ordinal);
}
