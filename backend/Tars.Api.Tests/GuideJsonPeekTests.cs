
using Tars.Application.DTOs.Chat;
using Tars.Application.DTOs.Documents;
using Tars.Application.DTOs.Settings;
using Tars.Application.DTOs.Vector;
using Tars.Application.Interfaces.Services;
using Tars.Application.Options;
using Tars.Application.Services;
using Tars.Domain.Catalog;
using Tars.Domain.Common;
using Tars.Domain.Entities;
using Tars.Domain.Enums;
using Tars.Domain.Exceptions;
using Tars.Infrastructure.DocumentProcessing.Brd;
using Tars.Infrastructure.External.Gemini;
using Tars.Infrastructure.External.Supabase;
using Tars.Infrastructure.Persistence;
using Tars.Infrastructure.Security;
namespace Tars.Api.Tests;

/// Spec docs/sdd/specs/assistant-streaming.md AC-1/AC-3: reading the answer JSON while the model is still writing it.
public class GuideJsonPeekTests
{
    private const string Full =
        "{\"intent\": \"how_to\", \"inScope\": true, \"answer\": \"Open \\\"Cluster Master\\\" first.\\nThen save.\", " +
        "\"steps\": [\"Click Add cluster.\", \"Enter the fields.\", \"Click Save.\"], \"usedSources\": [1, 2], \"documents\": []}";

    [Fact]
    public void Reads_a_complete_answer()
    {
        var r = GuideJsonPeek.Read(Full);
        Assert.Equal("how_to", r.Intent);
        Assert.True(r.InScope);
        Assert.Equal("Open \"Cluster Master\" first.\nThen save.", r.Answer);
        Assert.Equal(["Click Add cluster.", "Enter the fields.", "Click Save."], r.Steps);
    }

    [Fact]
    public void Every_prefix_grows_and_never_throws()
    {
        var lastAnswer = ""; var lastSteps = 0;
        for (var n = 0; n <= Full.Length; n++)
        {
            var r = GuideJsonPeek.Read(Full[..n]);
            Assert.StartsWith(lastAnswer, r.Answer);          // streamed text only ever grows: deltas are safe
            Assert.True(r.Steps.Count >= lastSteps);
            lastAnswer = r.Answer; lastSteps = r.Steps.Count;
        }
        Assert.Equal(3, lastSteps);
    }

    [Fact]
    public void Intent_and_scope_wait_for_complete_values()
    {
        Assert.Null(GuideJsonPeek.Read("{\"intent\": \"how_t").Intent);
        Assert.Null(GuideJsonPeek.Read("{\"intent\": \"how_to\", \"inScope\": tr").InScope);
        Assert.False(GuideJsonPeek.Read("{\"intent\": \"how_to\", \"inScope\": false,").InScope);
    }

    [Fact]
    public void Only_closed_steps_are_returned()
    {
        var r = GuideJsonPeek.Read("{\"intent\":\"how_to\",\"inScope\":true,\"answer\":\"A.\",\"steps\":[\"One.\",\"Tw");
        Assert.Equal(["One."], r.Steps);
        Assert.Equal("A.", r.Answer);
    }

    [Fact]
    public void A_cut_escape_is_dropped()
    {
        Assert.Equal("Line", GuideJsonPeek.Read("{\"answer\": \"Line\\").Answer);
        Assert.Equal("Caf", GuideJsonPeek.Read("{\"answer\": \"Caf\\u00").Answer);
        Assert.Equal("Café", GuideJsonPeek.Read("{\"answer\": \"Caf\\u00e9").Answer);
    }

    [Fact]
    public void Code_fences_and_garbage_are_tolerated()
    {
        Assert.Equal("Hi", GuideJsonPeek.Read("```json\n{\"intent\":\"information\",\"inScope\":true,\"answer\":\"Hi\"}\n```").Answer);
        Assert.Equal("", GuideJsonPeek.Read("not json").Answer);
        Assert.Equal("", GuideJsonPeek.Read("").Answer);
    }

    [Fact]
    public void Images_array_does_not_disrupt_streaming_steps()
    {
        const string json =
            "{\"intent\":\"how_to\",\"inScope\":true,\"answer\":\"Follow these steps.\",\"steps\":[\"Open Cluster Master.\",\"Click Add.\"]," +
            "\"images\":[{\"image\":1,\"step\":null,\"caption\":\"Cluster flow\"},{\"image\":2,\"step\":1,\"caption\":\"Add button\"}],\"usedSources\":[1]}";
        for (var n = 0; n <= json.Length; n++)
        {
            var r = GuideJsonPeek.Read(json[..n]);
            Assert.NotNull(r);
        }
        var done = GuideJsonPeek.Read(json);
        Assert.Equal("how_to", done.Intent);
        Assert.True(done.InScope);
        Assert.Equal("Follow these steps.", done.Answer);
        Assert.Equal(["Open Cluster Master.", "Click Add."], done.Steps);
    }
}
