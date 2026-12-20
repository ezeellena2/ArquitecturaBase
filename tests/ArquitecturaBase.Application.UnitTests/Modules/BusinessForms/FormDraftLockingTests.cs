using System.Text;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;
using ArquitecturaBase.Application.Modules.BusinessForms.Validation;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Auth;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Users;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Application.UnitTests.Modules.BusinessForms;

/// <summary>
/// EC-3 y ADR 0044: <see cref="FormDraftService"/> toma <c>forms:definitions</c> seguido de <c>forms:definition:{id}</c>
/// cuando crea un formulario, cambia su identidad o la revisión observada no coincide con la esperada.
/// </summary>
public sealed class FormDraftLockingTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Creating_a_form_locks_global_definitions_then_the_new_definition_in_order()
    {
        var fixture = new Fixture();
        var created = await fixture.Service.CreateAsync(Fixture.Request("Inspecciones", "INSP"), Ct);

        Assert.True(created.IsSuccess);
        var id = created.Value.Definition.Id;
        Assert.Equal([$"request:{fixture.Actor:N}", "definitions", $"definition:{id:N}"], fixture.Locks);
    }

    [Fact]
    public async Task Updating_questions_without_changing_name_or_prefix_locks_only_that_definition()
    {
        var fixture = new Fixture();
        var created = (await fixture.Service.CreateAsync(Fixture.Request("Inspecciones", "INSP"), Ct)).Value;
        fixture.Locks.Clear();

        var fieldId = created.Definition.Draft.Fields[0].FieldId;
        var update = new SaveFormDraftRequest(
            Guid.NewGuid(),
            new Dictionary<string, string> { ["es"] = "Inspecciones" },
            "INSP",
            new(1, "es", new Dictionary<string, string> { ["es"] = "Guardar respuesta" },
                [new("q1", fieldId, null, "shortText", new Dictionary<string, string> { ["es"] = "Observación actualizada" }, null, true, 120, null)],
                AppOnly: true),
            ExpectedRevision: 1,
            OfferWhen: "Cuando piden inspección");

        var updated = await fixture.Service.UpdateAsync(created.Definition.Id, update, Ct);

        Assert.True(updated.IsSuccess);
        Assert.Equal([$"request:{fixture.Actor:N}", $"definition:{created.Definition.Id:N}"], fixture.Locks);
        Assert.Equal(created.Definition.Id, fixture.LastExpiredSweepDefinitionId);
    }

    [Theory]
    [InlineData("Inspecciones diarias", null, "INSP")]
    [InlineData("Inspecciones", "Daily inspections", "INSP")]
    [InlineData("Inspecciones", null, "INSD")]
    public async Task Updating_name_in_any_language_or_prefix_locks_global_definitions_before_the_definition(
        string nameEs, string? nameEn, string prefix)
    {
        var fixture = new Fixture();
        var created = (await fixture.Service.CreateAsync(Fixture.Request("Inspecciones", "INSP"), Ct)).Value;
        fixture.Locks.Clear();

        var names = new Dictionary<string, string> { ["es"] = nameEs };
        if (nameEn is not null) names["en"] = nameEn;

        var fieldId = created.Definition.Draft.Fields[0].FieldId;
        var update = new SaveFormDraftRequest(
            Guid.NewGuid(),
            names,
            prefix,
            new(1, "es", new Dictionary<string, string> { ["es"] = "Enviar" },
                [new("q1", fieldId, null, "shortText", new Dictionary<string, string> { ["es"] = "Observación" }, null, false, 80, null)]),
            ExpectedRevision: 1);

        var updated = await fixture.Service.UpdateAsync(created.Definition.Id, update, Ct);

        Assert.True(updated.IsSuccess);
        Assert.Equal([$"request:{fixture.Actor:N}", "definitions", $"definition:{created.Definition.Id:N}"], fixture.Locks);
    }

    [Fact]
    public async Task Concurrent_revision_change_between_identity_peek_and_definition_lock_conflicts_without_writing()
    {
        var fixture = new Fixture();
        var created = (await fixture.Service.CreateAsync(Fixture.Request("Inspecciones", "INSP"), Ct)).Value;
        var id = created.Definition.Id;
        var fieldId = created.Definition.Draft.Fields[0].FieldId;
        fixture.Locks.Clear();

        fixture.OnLockDefinition = lockedId =>
        {
            var stored = fixture.Definitions[lockedId];
            stored.SetDraft(1, "Inspecciones renombradas", FormDraftPolicy.Serialize(new Dictionary<string, string> { ["es"] = "Inspecciones renombradas" }),
                "INSR", "es", "{\"es\":\"Enviar\"}", stored.SchemaJson, 1, false);
        };

        var update = new SaveFormDraftRequest(
            Guid.NewGuid(),
            new Dictionary<string, string> { ["es"] = "Inspecciones" },
            "INSP",
            new(1, "es", new Dictionary<string, string> { ["es"] = "Enviar" },
                [new("q1", fieldId, null, "shortText", new Dictionary<string, string> { ["es"] = "Observación nueva" }, null, false, 80, null)]),
            ExpectedRevision: 1);

        var result = await fixture.Service.UpdateAsync(id, update, Ct);

        Assert.Equal(FormDraftErrors.RevisionConflict, result.Error);
        Assert.Equal("INSR", fixture.Definitions[id].Prefix);
        Assert.Equal(2, fixture.Definitions[id].Revision);
    }

    [Fact]
    public async Task A_future_revision_that_catches_up_after_peeking_still_locks_any_identity_change_globally()
    {
        var fixture = new Fixture();
        var request = Fixture.Request("Inspecciones", "INSP");
        var created = (await fixture.Service.CreateAsync(request, Ct)).Value;
        var id = created.Definition.Id;
        fixture.Locks.Clear();
        fixture.OnLockDefinition = lockedId =>
        {
            var stored = fixture.Definitions[lockedId];
            var names = new Dictionary<string, string> { ["es"] = "Inspecciones renombradas" };
            Assert.True(stored.SetDraft(1, names["es"], FormDraftPolicy.Serialize(names), "INSR", "es",
                stored.SubmitLabelJson, stored.SchemaJson, stored.QuestionCount, false).IsSuccess);
        };

        var result = await fixture.Service.UpdateAsync(id, request with { RequestId = Guid.NewGuid(), ExpectedRevision = 2 }, Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal("INSP", fixture.Definitions[id].Prefix);
        Assert.Equal(3, fixture.Definitions[id].Revision);
        Assert.Equal([$"request:{fixture.Actor:N}", "definitions", $"definition:{id:N}"], fixture.Locks);
    }

    private sealed class Fixture : IFormDraftRepository, IFormDefinitionReader, IFormLifecycleReader, IStructuredFormChannelStateSource, IFormChangeProtector
    {
        public Guid Actor { get; } = Guid.NewGuid();
        public FakeUnitOfWork UnitOfWork { get; } = new();
        public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero));
        public List<string> Locks { get; } = [];
        public Dictionary<Guid, BusinessFormDefinition> Definitions { get; } = [];
        public List<BusinessFormDraftChange> Changes { get; } = [];
        public Action<Guid>? OnLockDefinition { get; set; }
        public Guid? LastExpiredSweepDefinitionId { get; private set; }
        public FormDraftService Service { get; }

        public Fixture()
        {
            var user = new FakeCurrentUser { UserId = Actor };
            var permissions = new FakePermissionService();
            permissions.Permissions[Actor] = [BusinessFormsPermissions.Read, BusinessFormsPermissions.Manage];
            var accounts = new InMemoryUserAccounts { UnknownAccountsAreActive = true };
            var guard = new FormDraftAccessGuard(user, permissions, accounts);
            var readPolicy = new FormDefinitionReadPolicy(this, this, guard, this, Clock, new FormConversationGuard([]));
            Service = new FormDraftService(this, readPolicy, UnitOfWork,
                RequestValidators.For(new SaveFormDraftRequestValidator(), new ListFormDefinitionsRequestValidator()),
                guard, this, Clock, NullLogger<FormDraftService>.Instance);
        }

        public static SaveFormDraftRequest Request(string nameEs, string prefix) =>
            new(Guid.NewGuid(),
                new Dictionary<string, string> { ["es"] = nameEs },
                prefix,
                new(1, "es", new Dictionary<string, string> { ["es"] = "Enviar" },
                    [new("q1", null, null, "shortText", new Dictionary<string, string> { ["es"] = "Observación" }, null, false, 80, null)]));

        public Task LockRequestAsync(Guid actor, Guid requestId, CancellationToken ct)
        {
            Locks.Add($"request:{actor:N}");
            return Task.CompletedTask;
        }

        public Task LockDefinitionsAsync(CancellationToken ct)
        {
            Locks.Add("definitions");
            return Task.CompletedTask;
        }

        public Task LockDefinitionAsync(Guid definitionId, CancellationToken ct)
        {
            Locks.Add($"definition:{definitionId:N}");
            OnLockDefinition?.Invoke(definitionId);
            return Task.CompletedTask;
        }

        public Task LockCatalogsAsync(IReadOnlyCollection<Guid> catalogIds, CancellationToken ct)
        {
            foreach (var catalogId in catalogIds.Distinct().Order())
            {
                Locks.Add($"catalog:{catalogId:N}");
            }

            return Task.CompletedTask;
        }

        public Task LockPersonAttributesForReadingAsync(CancellationToken ct)
        {
            Locks.Add("person-attributes:shared");
            return Task.CompletedTask;
        }

        public Task LockDraftSourcesAsync(IReadOnlyCollection<Guid> catalogIds, IReadOnlyCollection<Guid> fixedItemIds,
            CancellationToken ct) => LockCatalogsAsync(catalogIds, ct);

        public Task<FormDefinitionIdentityRow?> FindIdentityAsync(Guid id, CancellationToken ct) =>
            Task.FromResult(Definitions.TryGetValue(id, out var definition)
                ? new FormDefinitionIdentityRow(definition.NameJson, definition.Prefix, definition.Revision)
                : null);

        public Task<BusinessFormDefinition?> GetAsync(Guid id, CancellationToken ct) =>
            Task.FromResult(Definitions.GetValueOrDefault(id));

        public Task<BusinessFormDraftChange?> GetChangeAsync(Guid actor, Guid requestId, CancellationToken ct) =>
            Task.FromResult(Changes.SingleOrDefault(x => x.OperatorUserId == actor && x.RequestId == requestId));

        public Task<bool> ExistsPrefixAsync(string prefix, Guid exceptId, CancellationToken ct) =>
            Task.FromResult(Definitions.Values.Any(x => x.Prefix == prefix && x.Id != exceptId));

        public Task<FormRetiredIdentities> FindRetiredIdentitiesAsync(Guid definitionId, IReadOnlyCollection<Guid> fieldIds,
            IReadOnlyCollection<Guid> choiceIds, CancellationToken ct) =>
            Task.FromResult(FormRetiredIdentities.Empty);

        public void AddRetiredIdentities(Guid definitionId, FormRetiredIdentities identities) { }
        public void Add(BusinessFormDefinition definition) => Definitions[definition.Id] = definition;
        public void Remove(BusinessFormDefinition definition) => Definitions.Remove(definition.Id);
        public void AddChange(BusinessFormDraftChange change) => Changes.Add(change);
        public void AddRetirementNotice() { }
        public Task UpdateExpiredResultsAsync(DateTime nowUtc, CancellationToken ct, Guid? definitionId = null)
        {
            LastExpiredSweepDefinitionId = definitionId;
            return Task.CompletedTask;
        }

        public byte[] Protect(FormChangeProtectionContext context, string canonicalRequest, FormDraftCommitResponse response) =>
            Encoding.UTF8.GetBytes(FormDraftPolicy.Serialize(new FormProtectedChange(Encoding.UTF8.GetBytes(canonicalRequest), response)));
        public FormProtectedChange Unprotect(FormChangeProtectionContext context, byte[] protectedResult) =>
            FormDraftPolicy.Read<FormProtectedChange>(Encoding.UTF8.GetString(protectedResult));
        public bool Matches(FormProtectedChange stored, string canonicalRequest) =>
            stored.Fingerprint.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(canonicalRequest));

        public Task<IReadOnlyDictionary<Guid, IReadOnlyDictionary<string, string>>> ListCatalogNamesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<FormDefinitionStoredRow?> FindAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
        public Task<FormPublicationOverviewResponse> FindPublicationAsync(Guid id, Guid? recoveryActor, CancellationToken ct) => throw new NotSupportedException();
        public Task<PagedResult<FormDefinitionListStoredRow>> ListAsync(ListFormDefinitionsRequest request, CancellationToken ct) => throw new NotSupportedException();
        public Task<int> CountDeactivatedPendingAsync(Guid decider, string culture, string? search, CancellationToken ct) => throw new NotSupportedException();
        public Task<FormDefinitionCounts> CountFacetsAsync(ListFormDefinitionsRequest request, CancellationToken ct) => throw new NotSupportedException();
        public Task<FormChangeStoredRow?> FindChangeAsync(Guid actor, Guid requestId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<FormLifecycleStoredRow>> ListFactsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<FormIncomingSuggestionResponse>> ListIncomingSuggestionsAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<StructuredFormChannelStateRow>> ListAsync(IReadOnlyCollection<Guid> ids, DateTime nowUtc, CancellationToken ct) => throw new NotSupportedException();
    }
}
