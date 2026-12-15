using Microsoft.Extensions.Logging.Testing;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures;

/// <summary>What a log record carries in its state, for the tests that search it for private data.</summary>
internal static class FakeLogRecordTexts
{
    // A library may log a plain text as its state, which StructuredState does not take (it throws): it is searched too.
    public static IEnumerable<string> StateTexts(this FakeLogRecord record) =>
        record.State is IReadOnlyList<KeyValuePair<string, string?>> pairs
            ? pairs.Select(pair => pair.Value ?? string.Empty)
            : [record.State?.ToString() ?? string.Empty];
}
