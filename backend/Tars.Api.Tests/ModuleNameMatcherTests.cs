using Tars.Api.Models;
using Tars.Api.Services;

namespace Tars.Api.Tests;

/// Spec docs/sdd/specs/targeted-reproduction.md AC-1.
public class ModuleNameMatcherTests
{
    private static readonly List<ProjectModule> Modules =
    [
        new() { ModuleId = 4, ModuleName = "Territory Requisition", RoutePattern = "/territory/requisition/territory-requisition" },
        new() { ModuleId = 15, ModuleName = "Cluster Master", RoutePattern = "/masters/business/cluster" },
        new() { ModuleId = 20, ModuleName = "Head Count Requisition", RoutePattern = "/requisition/head-count" },
    ];

    [Theory]
    [InlineData("unable to raise territory requisition", 4)]
    [InlineData("Unable to raise territory requisiton", 4)]
    [InlineData("territory screen shows an error", 4)]
    [InlineData("cannot add stores to my clusters", 15)]
    [InlineData("Head count requisition approval not loading", 20)]
    public void The_module_named_in_the_description_is_found(string text, int expected) =>
        Assert.Equal(expected, ModuleNameMatcher.NamedIn(text, Modules)?.ModuleId);

    [Theory]
    [InlineData("the app is not working")]
    [InlineData("dashboard tiles are empty")]
    [InlineData("requisition not saving")]          // fits two requisition modules equally: don't guess
    [InlineData("master data missing")]             // "master" alone names no module
    public void No_or_ambiguous_names_give_no_target(string text) => Assert.Null(ModuleNameMatcher.NamedIn(text, Modules));
}
