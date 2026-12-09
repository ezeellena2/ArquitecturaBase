using System.Reflection;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.ArchitectureTests.Support;

namespace ArquitecturaBase.ArchitectureTests.Modules.BusinessForms;

/// <summary>
/// EC-3 y ADR 0044: las operaciones de escritura sobre un formulario individual toman el candado particionado
/// <c>forms:definition:{id:N}</c> en lugar del candado global <c>forms:definitions</c>, que queda reservado exclusivamente
/// para altas, cambios de nombre/prefijo (<c>FormDraftService</c>) y purga de tombstones (<c>FormDraftRetentionService</c>),
/// más las operaciones de catálogos/atributos que migran en EC-6.
/// </summary>
public sealed class AdvisoryLockKeysTests
{
    private const string LockKeysTypeName = "ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.FormAdvisoryLockKeys";
    private const string ServicesNamespace = "ArquitecturaBase.Application.Modules.BusinessForms.Services.";

    private static readonly Assembly Application = Assembly.Load("ArquitecturaBase.Application");
    private static readonly Assembly Infrastructure = Assembly.Load("ArquitecturaBase.Infrastructure");

    private static readonly string[] SingleDefinitionWriters =
    [
        ServicesNamespace + "BusinessFormRecordRecorder",
        ServicesNamespace + "FormRecordVoidService",
        ServicesNamespace + "FormApprovalService",
        ServicesNamespace + "FormRuleService",
        ServicesNamespace + "FormPdfDesignService",
        ServicesNamespace + "FormSuggestionService",
        ServicesNamespace + "FormPublicationAcceptanceService",
        ServicesNamespace + "FormPublicationDispatchService",
        ServicesNamespace + "FormPublicationDiscardService",
        ServicesNamespace + "FormLifecycleService",
        ServicesNamespace + "FormActionDispatchService",
        ServicesNamespace + "FormIssueDecisionRecorder",
        ServicesNamespace + "FormWorkflowService",
    ];

    [Fact]
    public void Definition_lock_key_uses_compact_hex_guid_and_registered_prefix()
    {
        var lockKeysType = Infrastructure.GetType(LockKeysTypeName, throwOnError: true)!;
        var method = lockKeysType.GetMethod("Definition", BindingFlags.Public | BindingFlags.Static)!;
        var id = Guid.Parse("0193a5e0-1234-7000-8000-abcdef012345");

        var key = (string)method.Invoke(null, [id])!;

        Assert.Equal("forms:definition:0193a5e0123470008000abcdef012345", key);
        Assert.Contains("forms:definition:", new FormsTransactionContribution().LockPrefixes);
    }

    [Fact]
    public void Single_definition_write_services_lock_by_definition_and_never_take_the_global_definitions_lock()
    {
        Assert.All(SingleDefinitionWriters, writer => Assert.NotNull(Application.GetType(writer)));

        var calls = CallSites.Calls(Application);

        // Control: el detector ve una llamada global cuando existe (p. ej. FormDraftRetentionService y el control local).
        Assert.Contains(ServicesNamespace + "FormDraftRetentionService", GlobalLockCallers(calls));
        Assert.Equal(
            [typeof(GlobalLockControl).FullName!],
            GlobalLockCallers(CallSites.Calls(typeof(AdvisoryLockKeysTests).Assembly)));

        var globalViolations = SingleDefinitionWriters.Intersect(GlobalLockCallers(calls), StringComparer.Ordinal).ToArray();
        Assert.Empty(globalViolations);

        var perDefinitionCallers = PerDefinitionLockCallers(calls);
        var missingPerDefinition = SingleDefinitionWriters.Except(perDefinitionCallers, StringComparer.Ordinal).ToArray();
        Assert.Empty(missingPerDefinition);

        // FormDraftService usa ambos según si crea/renombra/cambia prefijo o si sólo edita el esquema.
        Assert.Contains(ServicesNamespace + "FormDraftService", GlobalLockCallers(calls));
        Assert.Contains(ServicesNamespace + "FormDraftService", perDefinitionCallers);
    }

    private static string[] GlobalLockCallers(IEnumerable<CallSites.Call> calls) =>
    [
        .. calls
            .Where(call => call.Method == nameof(IFormDraftRepository.LockDefinitionsAsync)
                || (call.DeclaringType == typeof(IFormApprovalRepository).FullName
                    && call.Method == nameof(IFormApprovalRepository.LockAsync)))
            .Select(call => call.Owner)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal),
    ];

    private static string[] PerDefinitionLockCallers(IEnumerable<CallSites.Call> calls) =>
    [
        .. calls
            .Where(call => call.Method == nameof(IFormDraftRepository.LockDefinitionAsync))
            .Select(call => call.Owner)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal),
    ];
}

file static class GlobalLockControl
{
    public static Task TakeGlobal(IFormDraftRepository drafts, CancellationToken ct) =>
        drafts.LockDefinitionsAsync(ct);
}
