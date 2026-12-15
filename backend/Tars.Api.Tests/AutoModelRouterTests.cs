using Tars.Domain.Catalog;
using Xunit;
using static Tars.Domain.Catalog.AutoModelRouter;

namespace Tars.Api.Tests;

public sealed class AutoModelRouterTests
{
    [Theory]
    [InlineData("What is territory requisition?")] // regressed once: doc counts made every lookup Hard
    [InlineData("What is the leave approval status?")]
    public void Short_lookup_is_simple_fast_and_uses_lite(string question)
    {
        var tier = Classify(question, stepSeeking: false);
        Assert.Equal(Tier.Simple, tier);
        Assert.Equal(AnalysisModes.Fast, EffortFor(tier));
        Assert.Equal(Lite, Pick(tier, _ => true));
    }

    [Theory]
    [InlineData("How to link territories?", true)]
    [InlineData("Explain it in detail", false)]
    [InlineData("Tell me about the territory requisition flow for an HR SPOC on roll employee please", false)]
    public void Step_detail_or_long_question_is_normal_balanced_and_uses_flash(string question, bool stepSeeking)
    {
        var tier = Classify(question, stepSeeking);
        Assert.Equal(Tier.Normal, tier);
        Assert.Equal(AnalysisModes.Balanced, EffortFor(tier));
        Assert.Equal(Flash, Pick(tier, _ => true));
    }

    [Theory]
    [InlineData("What is the difference between primary and secondary depots?")]
    [InlineData("Compare requisition and linking")]
    [InlineData("Why was the request skipped?")]
    public void Hard_questions_are_deep_and_use_pro(string question)
    {
        var tier = Classify(question, stepSeeking: false);
        Assert.Equal(Tier.Hard, tier);
        Assert.Equal(AnalysisModes.Deep, EffortFor(tier));
        Assert.Equal(Pro, Pick(tier, _ => true));
    }

    [Fact]
    public void Skips_unavailable_models_and_falls_back_to_first_when_none_available()
    {
        Assert.Equal(Flash, Pick(Tier.Hard, m => m != Pro));
        Assert.Equal(Lite, Pick(Tier.Normal, m => m == Lite || m == Pro));
        Assert.Equal(Pro, Pick(Tier.Hard, _ => false));
    }

    [Fact]
    public void Auto_id_is_case_insensitive()
    {
        Assert.True(IsAuto(" Auto "));
        Assert.False(IsAuto("gemini-3.8-flash"));
        Assert.False(IsAuto(null));
    }
}
