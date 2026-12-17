using System.Text.Json.Serialization;

namespace ArquitecturaBase.Domain.Modules.Mcp;

public enum McpAuthMode { None, Bearer, CustomHeader }

public enum McpDiscoveryStatus { Untested, Succeeded, Failed }

public enum McpCompatibility { Compatible, NonScalarSchema, WritesData, SchemaChanged }

public enum McpToolState { Disabled, Enabled, RequiresReview }

public enum McpParameterType
{
    [JsonStringEnumMemberName("String")]
    Text,
    Number,
    [JsonStringEnumMemberName("Integer")]
    WholeNumber,
    Boolean,
    [JsonStringEnumMemberName("Object")]
    Structure,
    [JsonStringEnumMemberName("Array")]
    Sequence,
}
