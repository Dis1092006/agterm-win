using AgTerm.Core.Model;

namespace AgTerm.Core.Tests.Ported;

/// <summary>Ported from agtermCore DashboardTargetTests.swift (c63c4bf0, aliases from eb29d556).</summary>
public sealed class DashboardTargetTests
{
    private const string Uuid = "9F3CAAAA-0000-0000-0000-000000000001";

    [Fact]
    public void BareTargetHasNoPane() =>
        Assert.Equal(new DashboardTarget(Uuid, null), DashboardTarget.Parse(Uuid));

    [Fact]
    public void BareActiveHasNoPane() =>
        Assert.Equal(new DashboardTarget("active", null), DashboardTarget.Parse("active"));

    [Fact]
    public void BarePrefixHasNoPane() =>
        Assert.Equal(new DashboardTarget("9F3C", null), DashboardTarget.Parse("9F3C"));

    [Fact]
    public void LeftSuffixSelectsPrimary() =>
        Assert.Equal(new DashboardTarget(Uuid, TerminalZoomSurface.Primary), DashboardTarget.Parse($"{Uuid}:left"));

    [Fact]
    public void RightSuffixSelectsSplit() =>
        Assert.Equal(new DashboardTarget(Uuid, TerminalZoomSurface.Split), DashboardTarget.Parse($"{Uuid}:right"));

    [Fact]
    public void ActiveCarriesASuffix() =>
        Assert.Equal(new DashboardTarget("active", TerminalZoomSurface.Primary), DashboardTarget.Parse("active:left"));

    [Fact]
    public void PrefixCarriesASuffix() =>
        Assert.Equal(new DashboardTarget("9F3C", TerminalZoomSurface.Split), DashboardTarget.Parse("9F3C:right"));

    [Theory]
    [InlineData("LEFT")]
    [InlineData("Left")]
    [InlineData("lEfT")]
    public void PaneSuffixIsCaseInsensitive(string suffix) =>
        Assert.Equal(TerminalZoomSurface.Primary, DashboardTarget.Parse($"{Uuid}:{suffix}")?.Pane);

    [Fact]
    public void HeadCaseIsPreservedForTheResolver() =>
        Assert.Equal(Uuid, DashboardTarget.Parse($"{Uuid}:left")?.Head);

    [Fact]
    public void EmptyTargetIsRejected() => Assert.Null(DashboardTarget.Parse(""));

    [Fact]
    public void EmptyHeadIsRejected() => Assert.Null(DashboardTarget.Parse(":left"));

    [Fact]
    public void EmptyPaneIsRejected() => Assert.Null(DashboardTarget.Parse($"{Uuid}:"));

    [Fact]
    public void TypoedPaneIsRejectedRatherThanTreatedAsAHead() => Assert.Null(DashboardTarget.Parse($"{Uuid}:lft"));

    [Fact]
    public void RoleAndAxisAliasesResolveWithoutChangingReadbackRoles()
    {
        foreach (var suffix in new[] { "primary", "left", "top" })
            Assert.Equal(TerminalZoomSurface.Primary, DashboardTarget.Parse($"{Uuid}:{suffix}")?.Pane);
        foreach (var suffix in new[] { "split", "right", "bottom" })
            Assert.Equal(TerminalZoomSurface.Split, DashboardTarget.Parse($"{Uuid}:{suffix}")?.Pane);
    }

    [Theory]
    [InlineData("scratch")]
    [InlineData("overlay")]
    public void NonMemberSurfacesAreRejected(string suffix) => Assert.Null(DashboardTarget.Parse($"{Uuid}:{suffix}"));

    // the surface.zoom form must fail outright, not resolve to a head of "surface"
    [Fact]
    public void SurfaceZoomFormIsRejected() => Assert.Null(DashboardTarget.Parse($"surface:{Uuid}:left"));
}
