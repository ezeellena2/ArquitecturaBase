using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Auth;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;

namespace ArquitecturaBase.Application.UnitTests.Modules.ArtificialIntelligence;

public sealed class AiAssistantCapabilityCatalogTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static AssistantChannelContext Context(Guid actor, params AssistantCapabilityReference[] allowed) =>
        new("home", actor, null, "en", "UTC", new([ArtificialIntelligencePermissions.AssistantUse], []), allowed, [new("assistant_answer", 1)]);

    [Fact]
    public async Task A_channel_offers_only_exact_registered_versions_with_current_permissions()
    {
        var actor = Guid.NewGuid();
        var permissions = new FakePermissionService();
        permissions.Permissions[actor] = [ArtificialIntelligencePermissions.AssistantUse, "users.read"];
        var source = new PreparedAssistantCapabilitySource([
            PreparedAssistantCapabilitySource.Definition("users.summary", 1, AssistantCapabilityKind.Read, "users.read"),
            PreparedAssistantCapabilitySource.Definition("roles.list", 1, AssistantCapabilityKind.Read, "roles.read"),
            PreparedAssistantCapabilitySource.Definition("forms.offer", 1, AssistantCapabilityKind.Proposal, "forms.create")]);
        var catalog = new AiAssistantCapabilityCatalogPolicy([source], permissions);
        var context = Context(actor, new("users.summary", 1), new("roles.list", 1));
        var result = await catalog.BuildAsync(context, Ct);
        Assert.True(result.IsSuccess);
        Assert.Equal("users.summary", Assert.Single(result.Value.Capabilities).Id);
        Assert.Equal("assistant_answer", Assert.Single(result.Value.Terminals).Id);
        Assert.Equal(0, source.Calls);
        permissions.Permissions[actor] = [ArtificialIntelligencePermissions.AssistantUse];
        var revoked = await catalog.BuildAsync(context, Ct);
        Assert.True(revoked.IsSuccess);
        Assert.Empty(revoked.Value.Capabilities);
        Assert.Equal(0, source.Calls);
    }

    [Theory]
    [InlineData("proposal")]
    [InlineData("outsideHome")]
    [InlineData("subjectPermission")]
    public void A_badly_declared_external_source_does_not_start(string invalid)
    {
        var definition = PreparedAssistantCapabilitySource.Definition("external.family") with { ExternalToolFamily = true, OfferedInHome = true };
        definition = invalid switch
        {
            "proposal" => definition with { Kind = AssistantCapabilityKind.Proposal },
            "outsideHome" => definition with { OfferedInHome = false },
            _ => definition with { RequiredPermissions = new([], ["catalog.read"]) },
        };

        Assert.Throws<InvalidOperationException>(() => new AiAssistantCapabilityCatalogPolicy(
            [new PreparedAssistantCapabilitySource([definition])], new FakePermissionService()));
    }

    [Fact]
    public async Task External_offers_are_bounded_and_revalidated_against_the_approved_selection_and_actor_permission()
    {
        var actor = Guid.NewGuid();
        var permissions = new FakePermissionService();
        permissions.Permissions[actor] = [ArtificialIntelligencePermissions.AssistantUse, "catalog.read", "warehouse.read"];
        var definition = PreparedAssistantCapabilitySource.Definition("external.family") with { ExternalToolFamily = true, OfferedInHome = true };
        AssistantCapabilityReference family = new(definition.Id, definition.Version);
        AssistantExternalToolOffer Offer(int number, string permission) =>
            new(family, $"external_{number}", $"Read approved public catalog {number}", definition.InputSchemaJson, permission, $"selection_{number}");
        var source = new PreparedAssistantCapabilitySource([definition])
        {
            ExternalTools = [Offer(0, "denied.read"), .. Enumerable.Range(1, 5).Select(number => Offer(number, "catalog.read")),
                Offer(6, "warehouse.read")]
        };
        var catalog = new AiAssistantCapabilityCatalogPolicy([source], permissions);
        var context = Context(actor, family);
        var original = await catalog.BuildAsync(context, Ct);
        var offered = await catalog.ListExternalToolsAsync(context, original.Value, null, Ct);
        Assert.Equal(["external_1", "external_2", "external_3", "external_4"], offered.Select(tool => tool.Name));
        var reserved = offered.Select(AiAssistantCapabilityCatalogPolicy.Reserve).ToArray();
        context = context with { RequiredPermissions = new([ArtificialIntelligencePermissions.AssistantUse, "catalog.read"], []) };
        var current = await catalog.BuildAsync(context, Ct);
        source.ExternalTools =
        [
            Offer(1, "catalog.read") with { Selection = "changed-selection" },
            Offer(2, "warehouse.read"), Offer(3, "catalog.read"), Offer(5, "catalog.read"), Offer(6, "warehouse.read")
        ];

        var resolved = await catalog.ListExternalToolsAsync(context, current.Value, reserved, Ct);
        Assert.Equal("external_3", Assert.Single(resolved).Name);
        permissions.Permissions[actor] = [ArtificialIntelligencePermissions.AssistantUse];
        Assert.Empty(await catalog.ListExternalToolsAsync(context, current.Value, reserved, Ct));
        Assert.Equal(0, source.Calls);
    }

    [Theory]
    [InlineData("duplicateName")]
    [InlineData("blankDescription")]
    [InlineData("invalidSchema")]
    public async Task An_external_tool_repeated_undescribed_or_with_invalid_data_is_skipped(string invalid)
    {
        var actor = Guid.NewGuid();
        var permissions = new FakePermissionService();
        permissions.Permissions[actor] = [ArtificialIntelligencePermissions.AssistantUse, "catalog.read"];
        var definition = PreparedAssistantCapabilitySource.Definition("external.family") with { ExternalToolFamily = true, OfferedInHome = true };
        AssistantCapabilityReference family = new(definition.Id, definition.Version);
        AssistantExternalToolOffer Offer(int number) =>
            new(family, $"external_{number}", $"Read approved public catalog {number}", definition.InputSchemaJson, "catalog.read", $"selection_{number}");
        var skipped = invalid switch
        {
            "duplicateName" => Offer(2) with { Name = "external_1" },
            "blankDescription" => Offer(2) with { Description = " " },
            _ => Offer(2) with { InputSchemaJson = "[]" },
        };
        var source = new PreparedAssistantCapabilitySource([definition]) { ExternalTools = [Offer(1), skipped, Offer(3)] };
        var catalog = new AiAssistantCapabilityCatalogPolicy([source], permissions);
        var context = Context(actor, family);
        var built = await catalog.BuildAsync(context, Ct);

        var offered = await catalog.ListExternalToolsAsync(context, built.Value, null, Ct);

        Assert.Equal([("external_1", "selection_1"), ("external_3", "selection_3")], offered.Select(tool => (tool.Name, tool.Selection)));
    }

    [Fact]
    public async Task No_external_tool_is_offered_without_room()
    {
        var actor = Guid.NewGuid();
        var permissions = new FakePermissionService();
        permissions.Permissions[actor] = [ArtificialIntelligencePermissions.AssistantUse, "catalog.read"];
        var definition = PreparedAssistantCapabilitySource.Definition("external.family") with { ExternalToolFamily = true, OfferedInHome = true };
        AssistantCapabilityReference family = new(definition.Id, definition.Version);
        var reads = Enumerable.Range(0, 15).Select(index => PreparedAssistantCapabilitySource.Definition($"fictional.read-{index}")).ToArray();
        var source = new PreparedAssistantCapabilitySource([.. reads, definition])
        {
            ExternalTools = [new(family, "external_1", "Read approved public catalog", definition.InputSchemaJson, "catalog.read", "selection_1")]
        };
        var catalog = new AiAssistantCapabilityCatalogPolicy([source], permissions);
        var context = Context(actor, [.. reads.Select(read => new AssistantCapabilityReference(read.Id, read.Version)), family]);
        var built = await catalog.BuildAsync(context, Ct);
        Assert.Contains(definition, built.Value.Capabilities);

        Assert.Empty(await catalog.ListExternalToolsAsync(context, built.Value, null, Ct));
        Assert.Equal(0, source.ListCalls);
    }

    [Theory]
    [InlineData("home", true, AssistantAttachmentKind.None)]
    [InlineData("home", false, AssistantAttachmentKind.Spreadsheet)]
    [InlineData("home", false, AssistantAttachmentKind.Document)]
    [InlineData("some-channel", false, AssistantAttachmentKind.None)]
    public async Task Other_channels_subjects_and_private_files_never_enumerate_external_tools(string channel, bool hasSubject,
        AssistantAttachmentKind attachment)
    {
        var actor = Guid.NewGuid();
        var permissions = new FakePermissionService();
        permissions.Permissions[actor] = [ArtificialIntelligencePermissions.AssistantUse];
        var definition = PreparedAssistantCapabilitySource.Definition("external.family") with { ExternalToolFamily = true, OfferedInHome = true };
        var source = new PreparedAssistantCapabilitySource([definition]);
        var catalog = new AiAssistantCapabilityCatalogPolicy([source], permissions);
        var context = Context(actor, new AssistantCapabilityReference(definition.Id, definition.Version)) with
            { ChannelId = channel, SubjectUserId = hasSubject ? Guid.NewGuid() : null };

        var offered = await catalog.BuildAsync(context, attachment, Ct);
        Assert.Empty(offered.Value.Capabilities);
        Assert.Empty(await catalog.ListExternalToolsAsync(context, offered.Value, null, Ct));
        Assert.Equal(0, source.ListCalls);
    }

    [Fact]
    public async Task Personal_query_preserves_all_fifteen_channel_tools_and_the_terminal()
    {
        var actor = Guid.NewGuid();
        var permissions = new FakePermissionService();
        permissions.Permissions[actor] = [ArtificialIntelligencePermissions.AssistantUse];
        var channel = Enumerable.Range(0, 15).Select(index =>
            PreparedAssistantCapabilitySource.Definition($"channel.read-{index}", 1, AssistantCapabilityKind.Read, [])).ToArray();
        var references = channel.Select(d => new AssistantCapabilityReference(d.Id, d.Version));
        var context = Context(actor, [.. references, AssistantReadProposal.Reference]) with
        {
            ChannelId = "whatsapp-assistant", SubjectUserId = actor, InteractionMode = AssistantInteractionMode.Assistant,
            AllowedTerminals = [new("assistant_proposal", 2)],
        };
        var catalog = new AiAssistantCapabilityCatalogPolicy([new PreparedAssistantCapabilitySource(channel), new Personal()], permissions);
        var result = await catalog.BuildAsync(context, Ct);
        Assert.True(result.IsSuccess);
        Assert.Equal(16, result.Value.Capabilities.Count);
        Assert.Single(result.Value.Terminals);
    }

    // AB-352: the file is a spreadsheet because the read's own definition admits it: only the catalog leaves the read out.
    [Theory]
    [InlineData(true, AssistantAttachmentKind.None, true)]
    [InlineData(false, AssistantAttachmentKind.None, false)]
    [InlineData(true, AssistantAttachmentKind.Spreadsheet, false)]
    public async Task The_business_read_is_offered_only_with_a_verified_connection_and_without_a_file(bool verified,
        AssistantAttachmentKind file, bool offered)
    {
        var actor = Guid.NewGuid();
        var permissions = new FakePermissionService();
        permissions.Permissions[actor] = [ArtificialIntelligencePermissions.AssistantUse];
        var other = new PreparedAssistantCapabilitySource([PreparedAssistantCapabilitySource.Definition("fictional.read")]);
        var catalog = new AiAssistantCapabilityCatalogPolicy([other, new Personal { SourceCodes = verified ? ["test"] : [] }], permissions);

        var result = await catalog.BuildAsync(Context(actor, new("fictional.read", 1), AssistantReadProposal.Reference), file, Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(offered ? ["fictional.read", "business_query"] : ["fictional.read"],
            result.Value.Capabilities.Select(definition => definition.Id));
        Assert.Equal(0, other.Calls);
    }

    private sealed class Personal : IAssistantPersonalReadSource
    {
        public IReadOnlyList<string> SourceCodes { get; init; } = ["test"];
        public IReadOnlyList<AssistantCapabilityDefinition> Definitions { get; } =
            [PreparedAssistantCapabilitySource.Definition(AssistantReadProposal.Reference.Id, 1, AssistantCapabilityKind.Proposal, [])];
        public Task<IReadOnlyList<string>> ListSourceCodesAsync(CancellationToken cancellationToken) => Task.FromResult(SourceCodes);
        public Task<bool> CanDeliverAsync(AssistantChannelContext context, AssistantReadProposal proposal, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task<ArquitecturaBase.Domain.Results.Result<AssistantCapabilityResponse>> ExecuteAsync(AssistantCapabilityRequest request,
            CancellationToken cancellationToken) => throw new NotSupportedException();
        public ArquitecturaBase.Domain.Results.Result<AssistantCapabilityPayload> ParseOutput(AssistantCapabilityReference capability,
            string outputJson) => throw new NotSupportedException();
    }

    [Theory]
    [InlineData(15,false,true)]
    [InlineData(16,false,false)]
    [InlineData(16,true,true)]
    public async Task The_sixteen_tool_limit_includes_the_terminal_after_permission_filtering(int count,bool filterLast,bool accepted)
    {
        var actor=Guid.NewGuid();var permissions=new FakePermissionService();permissions.Permissions[actor]=[ArtificialIntelligencePermissions.AssistantUse];
        var definitions=Enumerable.Range(0,count).Select(index=>PreparedAssistantCapabilitySource.Definition($"fictional.read-{index}",1,AssistantCapabilityKind.Read,filterLast && index==count-1?["missing.permission"]:[])).ToArray();
        var context=Context(actor,definitions.Select(definition=>new AssistantCapabilityReference(definition.Id,definition.Version)).ToArray());
        var result=await new AiAssistantCapabilityCatalogPolicy([new PreparedAssistantCapabilitySource(definitions)],permissions).BuildAsync(context,Ct);
        Assert.Equal(accepted,result.IsSuccess);if(!accepted)Assert.Equal(AiAssistantErrors.ToolRejected,result.Error);
    }
    // Stage 2: what needs the turn's spreadsheet is left out of a turn without one, before counting the sixteen definitions.
    [Theory]
    [InlineData("home")]
    [InlineData("channel")]
    public async Task A_capability_that_requires_a_spreadsheet_is_offered_only_in_a_turn_with_one(string channel)
    {
        var actor = Guid.NewGuid();
        var permissions = new FakePermissionService();
        permissions.Permissions[actor] = [ArtificialIntelligencePermissions.AssistantUse, "fictional.channel.use", "fictional.catalogs.manage"];
        var source = new PreparedAssistantCapabilitySource([
            PreparedAssistantCapabilitySource.Definition("fictional.propose", 1, AssistantCapabilityKind.Proposal),
            PreparedAssistantCapabilitySource.Definition("fictional.import", 1, AssistantCapabilityKind.Proposal, "fictional.catalogs.manage")
                with { Attachment = AssistantCapabilityAttachment.Spreadsheet }]);
        var catalog = new AiAssistantCapabilityCatalogPolicy([source], permissions);
        AssistantCapabilityReference[] allowed = [new("fictional.propose", 1), new("fictional.import", 1)];
        var context = channel == "home" ? Context(actor, allowed)
            : new AssistantChannelContext("owner-channel", actor, null, "es", "UTC", new(["fictional.channel.use"], []), allowed, [new("assistant_proposal", 1)]);
        var without = await catalog.BuildAsync(context, AssistantAttachmentKind.None, Ct);
        Assert.Equal(["fictional.propose"], without.Value.Capabilities.Select(definition => definition.Id));
        Assert.DoesNotContain("fictional.catalogs.manage", without.Value.RequiredPermissions.Actor);
        Assert.Equal(["fictional.propose"], (await catalog.BuildAsync(context, Ct)).Value.Capabilities.Select(definition => definition.Id));
        Assert.Equal(["fictional.propose"], (await catalog.BuildAsync(context, AssistantAttachmentKind.Document, Ct)).Value.Capabilities
            .Select(definition => definition.Id));
        var with = await catalog.BuildAsync(context, AssistantAttachmentKind.Spreadsheet, Ct);
        Assert.Equal(["fictional.propose", "fictional.import"], with.Value.Capabilities.Select(definition => definition.Id));
        Assert.Contains("fictional.catalogs.manage", with.Value.RequiredPermissions.Actor);
        Assert.Equal(0, source.Calls);
    }

    [Theory]
    [InlineData(AssistantAttachmentKind.None, true)]
    [InlineData(AssistantAttachmentKind.Spreadsheet, false)]
    [InlineData(AssistantAttachmentKind.Document, true)]
    public async Task The_sixteen_tool_limit_counts_after_leaving_out_what_requires_a_spreadsheet(AssistantAttachmentKind file, bool accepted)
    {
        var actor = Guid.NewGuid();
        var permissions = new FakePermissionService();
        permissions.Permissions[actor] = [ArtificialIntelligencePermissions.AssistantUse];
        var definitions = Enumerable.Range(0, 15).Select(index => PreparedAssistantCapabilitySource.Definition($"fictional.read-{index}"))
            .Append(PreparedAssistantCapabilitySource.Definition("fictional.import", 1, AssistantCapabilityKind.Proposal)
                with { Attachment = AssistantCapabilityAttachment.Spreadsheet })
            .ToArray();
        var context = Context(actor, definitions.Select(definition => new AssistantCapabilityReference(definition.Id, definition.Version)).ToArray());
        var result = await new AiAssistantCapabilityCatalogPolicy([new PreparedAssistantCapabilitySource(definitions)], permissions)
            .BuildAsync(context, file, Ct);
        Assert.Equal(accepted, result.IsSuccess);
        if (!accepted) Assert.Equal(AiAssistantErrors.ToolRejected, result.Error);
    }

    // Documents (task 3): with a read document the catalog offers what needs one and leaves out what never goes with one, with the
    // permissions they would reserve, in Home and in a channel; without a document it is the other way around.
    [Theory]
    [InlineData("home")]
    [InlineData("channel")]
    public async Task A_document_turn_offers_what_needs_a_document_and_leaves_out_what_never_goes_with_one(string channel)
    {
        var actor = Guid.NewGuid();
        var permissions = new FakePermissionService();
        permissions.Permissions[actor] = [ArtificialIntelligencePermissions.AssistantUse, "fictional.channel.use", "fictional.entries.create", "fictional.records.create"];
        var source = new PreparedAssistantCapabilitySource([
            PreparedAssistantCapabilitySource.Definition("fictional.propose", 1, AssistantCapabilityKind.Proposal),
            PreparedAssistantCapabilitySource.Definition("fictional.document-entry", 1, AssistantCapabilityKind.Proposal, "fictional.entries.create")
                with { Attachment = AssistantCapabilityAttachment.Document },
            PreparedAssistantCapabilitySource.Definition("fictional.text-registration", 1, AssistantCapabilityKind.Proposal, "fictional.records.create")
                with { Attachment = AssistantCapabilityAttachment.NoDocument }]);
        var catalog = new AiAssistantCapabilityCatalogPolicy([source], permissions);
        AssistantCapabilityReference[] allowed = [new("fictional.propose", 1), new("fictional.document-entry", 1), new("fictional.text-registration", 1)];
        var context = channel == "home" ? Context(actor, allowed)
            : new AssistantChannelContext("owner-channel", actor, null, "es", "UTC", new(["fictional.channel.use"], []), allowed, [new("assistant_proposal", 1)]);
        var document = await catalog.BuildAsync(context, AssistantAttachmentKind.Document, Ct);
        Assert.Equal(["fictional.propose", "fictional.document-entry"], document.Value.Capabilities.Select(definition => definition.Id));
        Assert.Contains("fictional.entries.create", document.Value.RequiredPermissions.Actor);
        Assert.DoesNotContain("fictional.records.create", document.Value.RequiredPermissions.Actor);
        foreach (var file in new[] { AssistantAttachmentKind.None, AssistantAttachmentKind.Spreadsheet })
        {
            var other = await catalog.BuildAsync(context, file, Ct);
            Assert.Equal(["fictional.propose", "fictional.text-registration"], other.Value.Capabilities.Select(definition => definition.Id));
            Assert.DoesNotContain("fictional.entries.create", other.Value.RequiredPermissions.Actor);
        }
        Assert.Equal(0, source.Calls);
    }

    [Theory]
    [InlineData(AssistantAttachmentKind.None, false)]
    [InlineData(AssistantAttachmentKind.Spreadsheet, false)]
    [InlineData(AssistantAttachmentKind.Document, true)]
    public async Task The_sixteen_tool_limit_counts_after_leaving_out_what_never_goes_with_a_document(AssistantAttachmentKind file, bool accepted)
    {
        var actor = Guid.NewGuid();
        var permissions = new FakePermissionService();
        permissions.Permissions[actor] = [ArtificialIntelligencePermissions.AssistantUse];
        var definitions = Enumerable.Range(0, 15).Select(index => PreparedAssistantCapabilitySource.Definition($"fictional.read-{index}"))
            .Append(PreparedAssistantCapabilitySource.Definition("fictional.text-registration", 1, AssistantCapabilityKind.Proposal)
                with { Attachment = AssistantCapabilityAttachment.NoDocument })
            .ToArray();
        var context = Context(actor, definitions.Select(definition => new AssistantCapabilityReference(definition.Id, definition.Version)).ToArray());
        var result = await new AiAssistantCapabilityCatalogPolicy([new PreparedAssistantCapabilitySource(definitions)], permissions)
            .BuildAsync(context, file, Ct);
        Assert.Equal(accepted, result.IsSuccess);
        if (!accepted) Assert.Equal(AiAssistantErrors.ToolRejected, result.Error);
    }

    [Fact]
    public async Task An_unknown_kind_of_file_is_rejected_before_offering_tools()
    {
        var actor = Guid.NewGuid();
        var permissions = new FakePermissionService();
        permissions.Permissions[actor] = [ArtificialIntelligencePermissions.AssistantUse];
        var source = new PreparedAssistantCapabilitySource([PreparedAssistantCapabilitySource.Definition("fictional.read", 1)]);
        var result = await new AiAssistantCapabilityCatalogPolicy([source], permissions)
            .BuildAsync(Context(actor, new AssistantCapabilityReference("fictional.read", 1)), (AssistantAttachmentKind)9, Ct);
        Assert.Equal(AiAssistantErrors.ToolRejected, result.Error);
        Assert.Equal(0, source.Calls);
    }

    [Fact]
    public async Task An_unknown_version_is_not_silently_replaced_with_the_installed_version()
    {
        var actor = Guid.NewGuid();
        var permissions = new FakePermissionService();
        permissions.Permissions[actor] = [ArtificialIntelligencePermissions.AssistantUse];
        var source = new PreparedAssistantCapabilitySource([PreparedAssistantCapabilitySource.Definition("system.help", 2)]);
        var catalog = new AiAssistantCapabilityCatalogPolicy([source], permissions);
        var result = await catalog.BuildAsync(Context(actor, new AssistantCapabilityReference("system.help", 1)), Ct);
        Assert.Equal(AiAssistantErrors.ToolRejected, result.Error);
        Assert.Equal(0, source.Calls);
    }

    [Fact]
    public void Duplicate_capability_versions_fail_composition_before_an_operation_can_start()
    {
        var definition = PreparedAssistantCapabilitySource.Definition();
        Assert.Throws<InvalidOperationException>(() => new AiAssistantCapabilityCatalogPolicy(
            [new PreparedAssistantCapabilitySource([definition]), new PreparedAssistantCapabilitySource([definition])], new FakePermissionService()));
    }

    [Fact]
    public async Task A_nonhome_channel_does_not_inherit_the_home_permission()
    {
        var actor = Guid.NewGuid();
        var permissions = new FakePermissionService();
        permissions.Permissions[actor] = ["fictional.channel.use", "fictional.read"];
        var source = new PreparedAssistantCapabilitySource([PreparedAssistantCapabilitySource.Definition("fictional.read", 1, AssistantCapabilityKind.Read, "fictional.read")]);
        var context = new AssistantChannelContext("owner-supplied-channel", actor, null, "es", "America/Argentina/Buenos_Aires",
            new(["fictional.channel.use"], []), [new("fictional.read", 1)], [new("assistant_answer", 1)]);
        var result = await new AiAssistantCapabilityCatalogPolicy([source], permissions).BuildAsync(context, Ct);
        Assert.True(result.IsSuccess);
        Assert.Single(result.Value.Capabilities);
        Assert.DoesNotContain(ArtificialIntelligencePermissions.AssistantUse, context.RequiredPermissions.Actor);
    }

    [Fact]
    public async Task A_manual_operator_and_recipient_satisfy_their_own_requirements_without_home_permission()
    {
        var actor = Guid.NewGuid(); var subject = Guid.NewGuid(); var permissions = new FakePermissionService();
        permissions.Permissions[actor] = ["fictional.channel.read", "fictional.channel.send"];
        permissions.Permissions[subject] = ["fictional.records.create"];
        var definition = PreparedAssistantCapabilitySource.Definition("fictional.propose", 1, AssistantCapabilityKind.Proposal)
            with { RequiredPermissions = new([], ["fictional.records.create"]) };
        var source = new PreparedAssistantCapabilitySource([definition]);
        var context = new AssistantChannelContext("owner-channel", actor, subject, "es", "UTC",
            new(["fictional.channel.read", "fictional.channel.send"], []), [new("fictional.propose", 1)], [new("assistant_proposal", 1)]);
        var result = await new AiAssistantCapabilityCatalogPolicy([source], permissions).BuildAsync(context, Ct);
        Assert.True(result.IsSuccess); Assert.Single(result.Value.Capabilities); Assert.Equal(0, source.Calls);
        Assert.Equal(new[]{"fictional.channel.read", "fictional.channel.send"}, result.Value.RequiredPermissions.Actor.Order(StringComparer.Ordinal));
        Assert.Equal(new[]{"fictional.records.create"}, result.Value.RequiredPermissions.Subject);
        Assert.DoesNotContain(ArtificialIntelligencePermissions.AssistantUse, result.Value.RequiredPermissions.Actor);
    }

    [Fact]
    public async Task Actor_permissions_never_satisfy_a_subject_requirement()
    {
        var actor = Guid.NewGuid(); var subject = Guid.NewGuid(); var permissions = new FakePermissionService();
        permissions.Permissions[actor] = ["fictional.channel.read", "fictional.records.create"];
        permissions.Permissions[subject] = [];
        var definition = PreparedAssistantCapabilitySource.Definition("fictional.propose", 1, AssistantCapabilityKind.Proposal)
            with { RequiredPermissions = new([], ["fictional.records.create"]) };
        var context = new AssistantChannelContext("owner-channel", actor, subject, "es", "UTC",
            new(["fictional.channel.read"], []), [new("fictional.propose", 1)], [new("assistant_proposal", 1)]);
        var result = await new AiAssistantCapabilityCatalogPolicy([new PreparedAssistantCapabilitySource([definition])], permissions).BuildAsync(context, Ct);
        Assert.True(result.IsSuccess); Assert.Empty(result.Value.Capabilities);
    }

    [Fact]
    public async Task Subject_permissions_never_satisfy_an_actor_channel_requirement()
    {
        var actor = Guid.NewGuid(); var subject = Guid.NewGuid(); var permissions = new FakePermissionService();
        permissions.Permissions[actor] = []; permissions.Permissions[subject] = ["fictional.channel.read"];
        var context = new AssistantChannelContext("owner-channel", actor, subject, "es", "UTC",
            new(["fictional.channel.read"], []), [], [new("assistant_proposal", 1)]);
        var result = await new AiAssistantCapabilityCatalogPolicy([], permissions).BuildAsync(context, Ct);
        Assert.Equal(AiAssistantErrors.Forbidden, result.Error);
    }

    [Fact]
    public async Task Subject_permissions_are_rechecked_and_never_fall_back_to_the_actor()
    {
        var actor = Guid.NewGuid(); var subject = Guid.NewGuid(); var permissions = new FakePermissionService();
        permissions.Permissions[actor] = ["fictional.channel.read", "fictional.records.create"];
        permissions.Permissions[subject] = ["fictional.records.create"];
        var definition = PreparedAssistantCapabilitySource.Definition("fictional.propose", 1, AssistantCapabilityKind.Proposal)
            with { RequiredPermissions = new([], ["fictional.records.create"]) };
        var context = new AssistantChannelContext("owner-channel", actor, subject, "es", "UTC",
            new(["fictional.channel.read"], []), [new("fictional.propose", 1)], [new("assistant_proposal", 1)]);
        var catalog = new AiAssistantCapabilityCatalogPolicy([new PreparedAssistantCapabilitySource([definition])], permissions);
        Assert.Single((await catalog.BuildAsync(context, Ct)).Value.Capabilities);
        permissions.Permissions[subject] = [];
        Assert.Empty((await catalog.BuildAsync(context, Ct)).Value.Capabilities);
        Assert.Empty((await catalog.BuildAsync(context with { SubjectUserId = null }, Ct)).Value.Capabilities);
    }

    [Fact]
    public void Distinct_versions_share_the_registry_without_replacing_each_other()
    {
        var first = PreparedAssistantCapabilitySource.Definition("fictional.read", 1);
        var second = PreparedAssistantCapabilitySource.Definition("fictional.read", 2);
        var catalog = new AiAssistantCapabilityCatalogPolicy([new PreparedAssistantCapabilitySource([first, second])], new FakePermissionService());
        Assert.Equal(2, catalog.Definitions.Count);
        Assert.Same(first, catalog.Find(new("fictional.read", 1)));
        Assert.Same(second, catalog.Find(new("fictional.read", 2)));
        Assert.Null(catalog.Find(new("fictional.read", 3)));
        Assert.Equal(AiAssistantErrors.ToolRejected, catalog.ParseOutput(new("fictional.read", 3), "{}").Error);
    }

    [Theory]
    [InlineData("inputSchema")]
    [InlineData("outputSchema")]
    [InlineData("inputBudget")]
    [InlineData("outputBudget")]
    [InlineData("itemsBudget")]
    [InlineData("timeoutBudget")]
    [InlineData("kind")]
    [InlineData("attachment")]
    public void Invalid_capability_contracts_fail_composition(string invalid)
    {
        var definition = PreparedAssistantCapabilitySource.Definition();
        definition = invalid switch
        {
            "inputSchema" => definition with { InputSchemaJson = "[]" },
            "outputSchema" => definition with { OutputSchemaJson = "{\"type\":\"object\",\"additionalProperties\":true}" },
            "inputBudget" => definition with { Budget = definition.Budget with { InputBytes = 0 } },
            "outputBudget" => definition with { Budget = definition.Budget with { OutputBytes = 0 } },
            "itemsBudget" => definition with { Budget = definition.Budget with { MaximumItems = -1 } },
            "timeoutBudget" => definition with { Budget = definition.Budget with { TimeoutSeconds = 0 } },
            "attachment" => definition with { Attachment = (AssistantCapabilityAttachment)99 },
            _ => definition with { Kind = (AssistantCapabilityKind)99 },
        };
        Assert.Throws<InvalidOperationException>(() => new AiAssistantCapabilityCatalogPolicy([new PreparedAssistantCapabilitySource([definition])], new FakePermissionService()));
    }

    [Theory]
    [InlineData("emptyChannel")]
    [InlineData("emptyActor")]
    [InlineData("unknownTerminal")]
    [InlineData("unknownTerminalVersion")]
    [InlineData("duplicateTerminal")]
    [InlineData("duplicateReference")]
    [InlineData("ambiguousVersions")]
    [InlineData("invalidCulture")]
    [InlineData("invalidTimeZone")]
    public async Task Invalid_channels_are_rejected_before_offering_tools(string invalid)
    {
        var actor = Guid.NewGuid();
        var permissions = new FakePermissionService();
        permissions.Permissions[actor] = [ArtificialIntelligencePermissions.AssistantUse];
        var first = PreparedAssistantCapabilitySource.Definition("fictional.read", 1);
        var second = PreparedAssistantCapabilitySource.Definition("fictional.read", 2);
        var catalog = new AiAssistantCapabilityCatalogPolicy([new PreparedAssistantCapabilitySource([first, second])], permissions);
        var context = Context(actor, new AssistantCapabilityReference("fictional.read", 1));
        context = invalid switch
        {
            "emptyChannel" => context with { ChannelId = " " },
            "emptyActor" => context with { ActorUserId = Guid.Empty },
            "unknownTerminal" => context with { AllowedTerminals = [new("fictional_terminal", 1)] },
            "unknownTerminalVersion" => context with { AllowedTerminals = [new("assistant_answer", 3)] },
            "duplicateTerminal" => context with { AllowedTerminals = [new("assistant_answer", 1), new("assistant_answer", 1)] },
            "duplicateReference" => context with { AllowedCapabilities = [new("fictional.read", 1), new("fictional.read", 1)] },
            "ambiguousVersions" => context with { AllowedCapabilities = [new("fictional.read", 1), new("fictional.read", 2)] },
            "invalidCulture" => context with { Culture = "not a culture" },
            _ => context with { TimeZoneId = "fictional/time-zone" },
        };
        Assert.Equal(AiAssistantErrors.ToolRejected, (await catalog.BuildAsync(context, Ct)).Error);
    }

    [Theory]
    [InlineData("noTerminals")]
    [InlineData("blankPermission")]
    [InlineData("emptySubject")]
    public async Task A_context_without_closings_or_with_blank_identities_is_rejected(string invalid)
    {
        var actor = Guid.NewGuid();
        var permissions = new FakePermissionService();
        permissions.Permissions[actor] = [ArtificialIntelligencePermissions.AssistantUse];
        var catalog = new AiAssistantCapabilityCatalogPolicy([], permissions);
        var context = Context(actor);
        context = invalid switch
        {
            "noTerminals" => context with { AllowedTerminals = [] },
            "blankPermission" => context with { RequiredPermissions = new([" "], []) },
            _ => context with { SubjectUserId = Guid.Empty },
        };

        Assert.Equal(AiAssistantErrors.ToolRejected, (await catalog.BuildAsync(context, Ct)).Error);
    }

    [Fact]
    public async Task Global_subject_requirements_need_that_explicit_identity_and_its_current_permissions()
    {
        var actor = Guid.NewGuid();
        var subject = Guid.NewGuid();
        var permissions = new FakePermissionService();
        permissions.Permissions[actor] = [ArtificialIntelligencePermissions.AssistantUse, "fictional.subject.use"];
        permissions.Permissions[subject] = ["fictional.subject.use"];
        var catalog = new AiAssistantCapabilityCatalogPolicy([], permissions);
        var context = Context(actor) with { SubjectUserId = subject, RequiredPermissions = new([ArtificialIntelligencePermissions.AssistantUse], ["fictional.subject.use"]) };
        Assert.True((await catalog.BuildAsync(context, Ct)).IsSuccess);
        Assert.Equal(AiAssistantErrors.Forbidden, (await catalog.BuildAsync(context with { SubjectUserId = null }, Ct)).Error);
        permissions.Permissions[subject] = [];
        Assert.Equal(AiAssistantErrors.Forbidden, (await catalog.BuildAsync(context, Ct)).Error);
    }
}
