using System.Text.Json.Serialization;

namespace ArquitecturaBase.Domain.Modules.Mcp;

public enum McpAuthMode { None, Bearer, CustomHeader }

public enum McpDiscoveryStatus { Untested, Succeeded, Failed }

/// <summary>
/// <c>ConnectionChanged</c>: its address or key changed and nobody discovered the tools again. <c>MissingOnServer</c>: the last
/// discovery did not bring it (AB-386). Neither says anything about the schema. The column takes up to 24 characters.
/// </summary>
public enum McpCompatibility { Compatible, NonScalarSchema, WritesData, SchemaChanged, ConnectionChanged, MissingOnServer }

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
