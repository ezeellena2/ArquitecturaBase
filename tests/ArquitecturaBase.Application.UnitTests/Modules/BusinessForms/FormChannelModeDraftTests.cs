using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Modules.BusinessForms.Channels;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;
using ArquitecturaBase.Application.Modules.BusinessForms.Validation;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Files;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Application.UnitTests.Modules.BusinessForms;

// CC1-A (AB-338): «Por WhatsApp, se completa» belongs to the draft. The channel form alone is omitted, so the drafts, responses and
// fingerprints of every form that existed keep their bytes.
public sealed class FormChannelModeDraftTests
{
    private static readonly IReadOnlyDictionary<string, string> Name = new Dictionary<string, string> { ["es"] = "Remito" };
    private static readonly IReadOnlyDictionary<string, string> Submit = new Dictionary<string, string> { ["es"] = "Enviar" };

    [Theory]
    [InlineData(null, null)]
    [InlineData("channelForm", null)]
    [InlineData("conversation", "conversation")]
    [InlineData("conversation,channelForm", "channelForm,conversation")]
    public void The_modes_are_kept_in_their_order_and_the_channel_form_alone_is_omitted(string? sent, string? kept)
    {
        var normalized = FormDraftPolicy.Normalize(Request(sent?.Split(',')));

        Assert.Equal(kept?.Split(','), normalized.Draft.ChannelModes);
        Assert.Equal(kept is not null, FormDraftPolicy.Serialize(normalized.Draft).Contains("\"channelModes\"", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("flow", null)]
    [InlineData("conversation,conversation", null)]
    [InlineData("conversation", true)]
    public void Invalid_modes_and_modes_only_in_the_app_are_refused(string sent, bool? appOnly)
    {
        var request = Request(sent.Length == 0 ? [] : sent.Split(','), appOnly);

        var result = new SaveFormDraftRequestValidator().Validate(request);

        Assert.Contains(result.Errors, failure => failure.PropertyName == "draft.channelModes");
    }

    [Fact]
    public void The_saved_draft_keeps_its_modes_and_only_in_the_app_has_none()
    {
        var definition = BusinessFormDefinition.Create();
        Assert.True(Save(definition, FormChannelModes.ChannelForm | FormChannelModes.Conversation, creating: true).IsSuccess);
        Assert.Equal(["channelForm", "conversation"], FormDraftPolicy.Definition(definition).Draft.ChannelModes);

        Assert.True(Save(definition, FormChannelModes.ChannelForm).IsSuccess);
        Assert.Null(definition.ChannelModes);
        Assert.DoesNotContain("channelModes", FormDraftPolicy.Serialize(FormDraftPolicy.Definition(definition)), StringComparison.Ordinal);

        Assert.Throws<InvalidOperationException>(() => definition.SetDraft(definition.Revision, "Remito", FormDraftPolicy.Serialize(Name), "REM", "es",
            FormDraftPolicy.Serialize(Submit), definition.SchemaJson, 0, false, appOnly: true, channelModes: FormChannelModes.Conversation));
    }

    [Fact]
    public void A_check_or_acceptance_matches_only_a_draft_with_the_same_modes()
    {
        var stored = new FormDefinitionResponse(Guid.CreateVersion7(), Name, "REM", false, 1,
            new FormDraftResponse(1, "es", Submit, [], ChannelModes: ["conversation"]));

        Assert.True(FormPublicationSnapshotPolicy.Matches(FormDraftPolicy.Normalize(Request(["conversation"])), stored));
        Assert.False(FormPublicationSnapshotPolicy.Matches(FormDraftPolicy.Normalize(Request(null)), stored));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_front_learns_that_a_channel_carries_the_conversation(bool registered)
    {
        var services = new ServiceCollection();
        if (registered) services.AddScoped<IStructuredConversationChannel, SilentConversation>();
        using var provider = services.BuildServiceProvider();

        var features = new FormClientCapabilitySource(new MemoryPrivateFileStore(), provider.GetRequiredService<IServiceProviderIsService>()).InstalledFeatures;

        Assert.Equal(registered, features.Contains("form-conversation"));
    }

    private static ArquitecturaBase.Domain.Results.Result Save(BusinessFormDefinition definition, FormChannelModes modes, bool creating = false) =>
        definition.SetDraft(definition.Revision, "Remito", FormDraftPolicy.Serialize(Name), "REM", "es", FormDraftPolicy.Serialize(Submit),
            FormDraftPolicy.Serialize(new FormQuestionSchema(1, [])), 0, creating, channelModes: modes);

    private static SaveFormDraftRequest Request(IReadOnlyList<string>? modes, bool? appOnly = null) =>
        new(Guid.CreateVersion7(), Name, "REM", new FormDraftInput(1, "es", Submit, [], null, appOnly, ChannelModes: modes));

    private sealed class SilentConversation : IStructuredConversationChannel
    {
        public string ChannelId => "silent";
    }
}
