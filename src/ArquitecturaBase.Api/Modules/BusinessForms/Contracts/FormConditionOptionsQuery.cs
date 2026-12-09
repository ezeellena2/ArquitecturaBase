namespace ArquitecturaBase.Api.Modules.BusinessForms.Contracts;

public sealed record FormConditionOptionsQuery(int Page = 1, int PageSize = 20, string? Search = null);
