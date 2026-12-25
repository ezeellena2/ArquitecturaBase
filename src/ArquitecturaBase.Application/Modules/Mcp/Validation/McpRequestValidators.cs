using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Modules.Mcp.Models;
using ArquitecturaBase.Application.Resources;
using ArquitecturaBase.Domain.Modules.Mcp;
using FluentValidation;

namespace ArquitecturaBase.Application.Modules.Mcp.Validation;

internal sealed class ListMcpConnectionsRequestValidator : PagedRequestValidator<ListMcpConnectionsRequest>
{
    public ListMcpConnectionsRequestValidator() : base(ListMcpConnectionsRequest.SortableFields) =>
        RuleFor(request => request.Status).Must(status => status is null or "active" or "paused")
            .WithMessage(_ => McpTexts.Get("StatusInvalid"));
}

internal sealed class SaveMcpConnectionRequestValidator : AbstractValidator<SaveMcpConnectionRequest>
{
    private static readonly HashSet<string> ReservedHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Host", "Authorization", "Cookie", "Set-Cookie", "Connection", "Upgrade", "Proxy-Authorization",
        "Content-Length", "Content-Type", "Transfer-Encoding", "TE", "Expect", "Trailer", "Keep-Alive",
        "Accept", "Accept-Encoding", "MCP-Session-Id", "MCP-Protocol-Version", "Last-Event-ID", "Origin",
    };

    public SaveMcpConnectionRequestValidator()
    {
        RuleFor(request => request.Name).NotEmpty().WithMessage(_ => ValidationMessages.Required)
            .MaximumLength(120).WithMessage(_ => ValidationMessages.MaxLength)
            .Must(name => name is not null && !name.Any(char.IsControl)).WithMessage(_ => McpTexts.Get("NameInvalid"));
        RuleFor(request => request.Url).NotEmpty().WithMessage(_ => ValidationMessages.Required)
            .MaximumLength(2048).WithMessage(_ => ValidationMessages.MaxLength)
            .Must(url => url is not null && McpConnection.TryHttpsEndpoint(url.Trim(), out _)).WithMessage(_ => McpTexts.Get("UrlInvalid"));
        RuleFor(request => request.AuthMode).IsInEnum().WithMessage(_ => McpTexts.Get("AuthModeInvalid"));
        RuleFor(request => request.HeaderName).Must(ValidHeader).WithMessage(_ => McpTexts.Get("HeaderInvalid"))
            .When(request => request.AuthMode == McpAuthMode.CustomHeader);
        RuleFor(request => request.Secret).NotEmpty().WithMessage(_ => ValidationMessages.Required)
            .When(request => request.Id is null && request.AuthMode != McpAuthMode.None);
        RuleFor(request => request.Secret).MaximumLength(1024).WithMessage(_ => ValidationMessages.MaxLength)
            .Must(secret => secret is null || secret.Trim().All(character => character is >= ' ' and <= '~'))
            .WithMessage(_ => McpTexts.Get("SecretInvalid"));
        // The application writes the word: a pasted «Bearer …» would travel twice and the server would reject the key (AB-386).
        RuleFor(request => request.Secret).Must(secret => !StartsWithBearer(secret)).WithMessage(_ => McpTexts.Get("SecretWithBearer"))
            .When(request => request.AuthMode == McpAuthMode.Bearer);
        RuleFor(request => request.ExpectedRevision).NotNull().WithMessage(_ => ValidationMessages.Required)
            .GreaterThan(0L).WithMessage(_ => ValidationMessages.SettingsRevisionInvalid).When(request => request.Id.HasValue);
    }

    private static bool StartsWithBearer(string? secret) =>
        secret?.Trim().Split(' ', 2)[0].Equals("Bearer", StringComparison.OrdinalIgnoreCase) == true;

    private static bool ValidHeader(string? header) => header is { Length: >= 1 and <= 64 } &&
        !ReservedHeaders.Contains(header) && !header.StartsWith("Proxy-", StringComparison.OrdinalIgnoreCase) &&
        !header.StartsWith("Sec-", StringComparison.OrdinalIgnoreCase) &&
        !header.StartsWith("Content-", StringComparison.OrdinalIgnoreCase) &&
        header.All(character => char.IsAsciiLetterOrDigit(character) || "!#$%&'*+-.^_|~".Contains(character, StringComparison.Ordinal));
}

internal sealed class SaveMcpToolRequestValidator : AbstractValidator<SaveMcpToolRequest>
{
    public SaveMcpToolRequestValidator()
    {
        RuleFor(request => request.ExpectedRevision).GreaterThan(0L).WithMessage(_ => ValidationMessages.SettingsRevisionInvalid);
        When(request => request.IsEnabled, () =>
        {
            RuleFor(request => request.RequiredPermissionCode).NotEmpty().WithMessage(_ => ValidationMessages.Required)
                .MaximumLength(128).WithMessage(_ => ValidationMessages.MaxLength);
            RuleFor(request => request.AdminDescription)
                .Must(description => description?.Trim() is { Length: >= 10 and <= 300 } && !description.Any(c => char.IsControl(c) && c != '\n' && c != '\r'))
                .WithMessage(_ => McpTexts.Get("DescriptionInvalid"));
            RuleFor(request => request.SchemaSha256).Must(hash => hash is { Length: 64 } && hash.All(char.IsAsciiHexDigitLower))
                .WithMessage(_ => McpTexts.Get("SchemaInvalid"));
        });
    }
}
