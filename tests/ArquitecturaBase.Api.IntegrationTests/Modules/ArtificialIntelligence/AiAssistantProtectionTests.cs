using System.Text.Json;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Security;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ArtificialIntelligence;

public sealed class AiAssistantProtectionTests
{
    private static AiKeyRing Ring(string active = "one", string installation = "installation", bool includeOld = true) => new(Options.Create(new AiSecretProtectionOptions
    {
        InstallationId = installation, ActiveKeyId = active,
        Keys = includeOld ? new() { ["one"] = Convert.ToBase64String(new byte[32]), ["two"] = Convert.ToBase64String(Enumerable.Repeat((byte)2, 32).ToArray()) }
            : new() { ["two"] = Convert.ToBase64String(Enumerable.Repeat((byte)2, 32).ToArray()) },
    }));

    private static IAiConversationProtector Protector(AiKeyRing ring)
    {
        var type = typeof(AiKeyRing).Assembly.GetType("ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Security.AesGcmAiAssistantContentProtector");
        Assert.NotNull(type);
        return Assert.IsAssignableFrom<IAiConversationProtector>(Activator.CreateInstance(type, ring));
    }

    [Fact]
    public void Content_authenticates_owner_conversation_turn_purpose_revision_and_installation()
    {
        var owner = Guid.NewGuid(); var conversation = Guid.NewGuid(); var turn = Guid.NewGuid();
        var protector = Protector(Ring());
        var encrypted = protector.Protect(owner, conversation, turn, "question", 1, "private question");
        Assert.DoesNotContain("private question", encrypted, StringComparison.Ordinal);
        Assert.Equal("private question", protector.Unprotect(owner, conversation, turn, "question", 1, encrypted));
        Assert.Null(protector.Unprotect(Guid.NewGuid(), conversation, turn, "question", 1, encrypted));
        Assert.Null(protector.Unprotect(owner, Guid.NewGuid(), turn, "question", 1, encrypted));
        Assert.Null(protector.Unprotect(owner, conversation, Guid.NewGuid(), "question", 1, encrypted));
        Assert.Null(protector.Unprotect(owner, conversation, turn, "answer", 1, encrypted));
        Assert.Null(protector.Unprotect(owner, conversation, turn, "question", 2, encrypted));
        Assert.Null(Protector(Ring(installation: "other")).Unprotect(owner, conversation, turn, "question", 1, encrypted));
        Assert.Equal("private question", Protector(Ring("two")).Unprotect(owner, conversation, turn, "question", 1, encrypted));
        Assert.Null(Protector(Ring("two", includeOld: false)).Unprotect(owner, conversation, turn, "question", 1, encrypted));
    }

    // AB-352: texts sealed with the test key before the engine is reorganized. The production reader names each purpose, so changing one, the
    // key derivation or the format leaves what an installation already saved unreadable, and this fails.
    [Theory]
    [InlineData("question", "1.one.yV4HRU3gunxJwGxS.3EglWgTqekwzM8/1yQ4+RQ==.SaPza5k+vRHDFxS12bTP6D4xq+CiD83xtgbM")]
    [InlineData("transcript", "1.one.ZPiUxYGdm409ZYH5.hFRhd8fD6t/yVUoOxXntPQ==.+Lpf8qhRkbB21pS7Iy6RJhVn0Mzl79ooclrq")]
    [InlineData("answer", "1.one.dBlSdCaMAmoz7PmS.dZP9/K+S89tKIFyIQdxnAg==.rYPpELx+m1oFuFtMgpsnpUPeWxaDynziDs/TCbvFIpwa2TJst/FRVI1j67NNMyTe7gbFAKsXwJtkIlqCG8GPcmL1t4SDzIo=")]
    [InlineData("evidences", "1.one.Z+CI5ny0Y8VThcNC.efhNYSsUd6QqkzqedON1jw==.bnBs375UlrunvZ1vIZkbxnAnKg/U6VsGi/jPXGZXhTPJ3IJpkya6cD6rz/JifngY9PJoApbYnd+IQm1dPtwQzVjo5fNImHc/qTyDs6oG8X9q6ZLRQFVru3CaC+yfhDL4EUoKK5OOQ2fRhbrvdW7pjsRRowPHb7fkHmw9hWrUzQDjiOWN6o1vfgiOG5NRkAF4G8BZa4c6vfDOaNmAgx+FqK0WPzwqZlnboGcJ1WWBSE0/YDOjgSI5wgcl2Pj/xh4PJCWonujDvRMGDMX+o6kHFqGavFGF+weCd1pU")]
    [InlineData("attachment", "1.one.VOXsFjsV1UyEp9il.9p6m/XhuQWAsfV9F6rs5Mg==.cfftnV9fJxRpF6QwSWHUTmvx3Chd8QVo6MofRSlOxsX57nGPpRq+DfHAWalZx+yEMuhl2mFPVv09UEWPwuUZbTGnSChOWyoueExAF5iQEtbRpjBd06S1MdPbtkl3JkNxM9F4ZsNoV1jZ0Tx+4GlkW6toz6qJD5SAXPvwufr9uo1E/T+HHTh0z+AdKd5sa6uvVY+VTylfK34xzs0a6L3P4tBcdkUBdXQ0SUMmFP3szX4DrRSyAluW56wYRcIInYKCFKaoZL2LkNQa11NSTuOwb03mS/FoA4TpEdttCdp4IihxUInK0bpFmd4VHuUC3yfpISq1sfxuGolhwBjwlymBtsA1mdxHikWRB17Q5wrd2RInrytolXeMRlODuEkSb4sEUQF58UAt48LcNPc1weVG7LyEsvxYbNdgqkLeCF6XGvixjxsaKizAdBxw1xhBybossB1XkBSnRQS0/dZsmaZndJhoeksKBR2FPEPGYS457j63q2hPrnlM4/AxmoyFI0nwEuOGHAju56FzyPcXK4oTNNnO1mKZo57N4H3fI+FZYW3ZJjbA4QnBfJCBBIciga9i5qv6OxKfeJ/ns6XR1pXSY7CNQI6124jSmCL9izHq/qYJRGz6oZQuUSvTKV0G5CWh0cbJItYTc9l6RtSdvWP9en31W3uQlVK9w20/kTFxMjbdbkj9acWlSF/sZhhUdhbhdH4QcOFdEDG+6tWgF38rb1T3ibWOWyZbPJmW4ZhRyI1rWzOn/+QeFN7b+O0UWeBHsH7wetknWYDoOLgszI6e25+2OiCUP+23VTRw4at7n6HAiyk8837c9U3q2800VIzy1KwcSiW3M8mhBNeE4fY=")]
    [InlineData("tool:1", "1.one.klxFkxrAoFDDnWyB.E9t1IT1upRYlQ/Q3mHYytw==.7v9Z/naSwqiiQKN1PAR4SwGBkmwBDE2xvKSAfWq0q9hQjPxQ+ZalsfujUeQlxBO82vXdLRDo1wPsV8byY6z5uCJugTpFu1RDvvnjqrZWHsYcwWfBhaLjl62/6uysZGf8cMXUFWhJRmz4JdoqZu47NuIu/uNg9Dary0OvC+2xnQP+6lv2p+oKv7Xv/vNxXEFSQNlW6Cuq")]
    public void Content_sealed_before_still_opens(string purpose, string ciphertext)
    {
        var (owner, conversation, turn, request) = (Guid.Parse("10000000-0000-0000-0000-000000000001"), Guid.Parse("20000000-0000-0000-0000-000000000002"),
            Guid.Parse("30000000-0000-0000-0000-000000000003"), Guid.Parse("40000000-0000-0000-0000-000000000004"));
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 14, 13, 5, 0, TimeSpan.Zero));
        var now = clock.GetUtcNow().UtcDateTime;
        var protector = Protector(Ring());
        // What the case does not fix is sealed here: only its own text depends on the past.
        string Now(string name) => protector.Protect(owner, conversation, turn, name, 7, Sealed[name]);
        var row = new AiAssistantTurnRow(turn, owner, conversation, request, 1, AiAssistantTurnState.Completed, "completed", 2, 1, [],
            purpose == "question" ? ciphertext : Now("question"),
            purpose switch { "answer" => ciphertext, "tool:1" => protector.Protect(owner, conversation, turn, "answer", 7, """{"kind":"proposal","ordinal":1}"""), _ => null },
            purpose == "evidences" ? ciphertext : null, 7, "es", "UTC", AiProvider.OpenAI, "model", 1, null, 1, now, now.AddDays(30), null, null, 0, 0, 0, null, null, false, null)
        {
            AudioRequestId = purpose == "transcript" ? request : null, ProtectedTranscript = purpose == "transcript" ? ciphertext : null,
            AttachmentKey = purpose == "attachment" ? $"ai/assistant/attachments/{request:N}.xlsx" : null, ProtectedAttachment = purpose == "attachment" ? ciphertext : null,
            ToolResults = purpose == "tool:1" ? [new(1, "fixture.proposal", 1, ciphertext)] : [],
        };
        var policy = new AiAssistantResponsePolicy(protector, clock, new AiAssistantCapabilityCatalogPolicy([new SealedProposalSource()], null!),
            NullLogger<AiAssistantResponsePolicy>.Instance);

        var opened = policy.Map(row, true, 2);

        Assert.True(opened.IsSuccess);
        var read = purpose switch
        {
            "question" => opened.Value.Question,
            "transcript" => opened.Value.Audio?.Transcript,
            "answer" => opened.Value.Answer?.Text,
            "evidences" => Assert.Single(opened.Value.Evidences).SourceId,
            "attachment" => opened.Value.Attachment?.Name,
            _ => Assert.IsType<SealedProposal>(opened.Value.ObservedProposal?.Payload).Text,
        };
        Assert.Equal(purpose switch { "evidences" => "users.summary", "attachment" => "Clientes ficticios.xlsx", _ => "Contenido ficticio: ñandú" }, read);
    }

    private static readonly Dictionary<string, string> Sealed = new(StringComparer.Ordinal)
    {
        ["question"] = "Contenido ficticio: ñandú",
        ["transcript"] = "Contenido ficticio: ñandú",
        ["answer"] = """{"kind":"answer","text":"Contenido ficticio: ñandú","evidenceIds":[]}""",
        ["evidences"] = """[{"id":"50000000-0000-0000-0000-000000000005","sourceId":"users.summary","sourceVersion":1,"observedAtUtc":"2026-11-14T13:05:00Z","revision":null,"destination":null,"requiredPermissions":[],"rows":[],"isComplete":true}]""",
        ["attachment"] = """{"storageKey":"ai/assistant/attachments/40000000000000000000000000000004.xlsx","name":"Clientes ficticios.xlsx","contentType":"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet","size":2048,"sha256":"cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc","expiresAtUtc":"2026-12-14T13:05:00Z","spreadsheet":{"fileName":"clientes.xlsx","kind":0,"mediaType":"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet","size":2048,"sha256":"cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc","sheetName":"Clientes","rowCount":12,"columnCount":3,"rows":[{"number":1,"cells":{"A":"Nombre"}}]}}""",
        ["tool:1"] = """{"output":{"state":"proposed","proposalId":"60000000-0000-0000-0000-000000000006","payload":{"text":"Contenido ficticio: ñandú"}},"readOrdinals":[]}""",
    };

    private sealed record SealedProposal(string Text) : AssistantCapabilityPayload;

    private sealed class SealedProposalSource : IAssistantCapabilitySource
    {
        private const string Schema = """{"type":"object","properties":{},"required":[],"additionalProperties":false}""";
        public IReadOnlyList<AssistantCapabilityDefinition> Definitions { get; } =
            [new("fixture.proposal", 1, AssistantCapabilityKind.Proposal, "Fictional proposal", Schema, Schema, new([], []), new(4096, 16384, 5, 5))];
        public Task<Result<AssistantCapabilityResponse>> ExecuteAsync(AssistantCapabilityRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Result<AssistantCapabilityPayload> ParseOutput(AssistantCapabilityReference capability, string outputJson) =>
            JsonSerializer.Deserialize<SealedProposal>(outputJson, JsonSerializerOptions.Web)!;
    }

    [Fact]
    public void Fingerprints_preserve_the_original_key_and_ignore_later_UI_language()
    {
        var type = typeof(AiKeyRing).Assembly.GetType("ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Security.HmacAiAssistantRequestFingerprint");
        Assert.NotNull(type);
        var original = Assert.IsAssignableFrom<IAiAssistantRequestFingerprint>(Activator.CreateInstance(type, Ring()));
        var rotated = Assert.IsAssignableFrom<IAiAssistantRequestFingerprint>(Activator.CreateInstance(type, Ring("two")));
        var owner = Guid.NewGuid();
        var request = new SubmitAiAssistantTurnRequest(Guid.NewGuid(), null, null, 7, "  question\r\nnext  ", "es");
        var fingerprint = original.Create(owner, request, "one");
        Assert.True(rotated.Matches(owner, request with { Question = "question\nnext", Culture = "en" }, "one", fingerprint));
        Assert.False(rotated.Matches(Guid.NewGuid(), request, "one", fingerprint));
        Assert.False(rotated.Matches(owner, request with { ExpectedConnectionRevision = 8 }, "one", fingerprint));
        Assert.False(rotated.Matches(owner, request with { Question = "changed" }, "one", fingerprint));
    }
}
