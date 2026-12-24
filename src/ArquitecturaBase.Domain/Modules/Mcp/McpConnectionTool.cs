using ArquitecturaBase.Domain.Common;

namespace ArquitecturaBase.Domain.Modules.Mcp;

public sealed class McpConnectionTool : Entity, IAuditable
{
    private McpConnectionTool() { }

    public McpConnectionTool(Guid connectionId, string name, string? title, string? description,
        McpCompatibility compatibility, McpToolSchema? schema)
    {
        ConnectionId = connectionId;
        Name = name;
        Title = title;
        ServerDescription = description;
        Compatibility = compatibility;
        SchemaJson = schema?.InputSchemaJson;
        SchemaSha256 = schema?.Sha256;
    }

    public Guid ConnectionId { get; private set; }
    public string Name { get; private set; } = null!;
    public string? Title { get; private set; }
    public string? ServerDescription { get; private set; }
    public McpCompatibility Compatibility { get; private set; }
    public McpToolState State { get; private set; }
    public string? SchemaJson { get; private set; }
    public string? SchemaSha256 { get; private set; }
    public string? ApprovedSchemaJson { get; private set; }
    public string? ApprovedSchemaSha256 { get; private set; }
    public string? RequiredPermissionCode { get; private set; }
    public string? AdminDescription { get; private set; }
    public long Revision { get; private set; } = 1;
    public DateTime CreatedAtUtc { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public DateTime? ModifiedAtUtc { get; private set; }
    public Guid? ModifiedBy { get; private set; }

    // A review can start with the approved schema, as after a change of key: only another schema says that it changed.
    public McpCompatibility DisplayCompatibility => State == McpToolState.RequiresReview && Compatibility == McpCompatibility.Compatible
        && SchemaSha256 != ApprovedSchemaSha256
        ? McpCompatibility.SchemaChanged : Compatibility;

    public void Refresh(string? title, string? description, McpCompatibility compatibility, McpToolSchema? schema)
    {
        if (title == Title && description == ServerDescription && compatibility == Compatibility && schema?.Sha256 == SchemaSha256)
        {
            return;
        }

        if (State == McpToolState.Enabled && (compatibility != McpCompatibility.Compatible || schema?.Sha256 != ApprovedSchemaSha256))
        {
            State = McpToolState.RequiresReview;
        }

        Title = title;
        ServerDescription = description;
        Compatibility = compatibility;
        SchemaJson = schema?.InputSchemaJson;
        SchemaSha256 = schema?.Sha256;
        Revision++;
    }

    public void RequireReview()
    {
        if (State == McpToolState.Enabled)
        {
            State = McpToolState.RequiresReview;
            Revision++;
        }
    }

    public bool Configure(string permission, string description, string? expectedSha256)
    {
        if (Compatibility != McpCompatibility.Compatible || SchemaJson is null || SchemaSha256 != expectedSha256)
        {
            return false;
        }

        if (State != McpToolState.Enabled || RequiredPermissionCode != permission || AdminDescription != description)
        {
            State = McpToolState.Enabled;
            RequiredPermissionCode = permission;
            AdminDescription = description;
            ApprovedSchemaJson = SchemaJson;
            ApprovedSchemaSha256 = SchemaSha256;
            Revision++;
        }

        return true;
    }

    public void Disable()
    {
        if (State != McpToolState.Disabled)
        {
            State = McpToolState.Disabled;
            Revision++;
        }
    }
}
