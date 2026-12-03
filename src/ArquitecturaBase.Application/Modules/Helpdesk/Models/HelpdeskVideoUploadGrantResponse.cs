namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

/// <summary>
/// El permiso de un solo uso para subir un video al Storage antes del alta (<c>POST api/helpdesk/videos</c>).
/// La URL lleva el SAS firmado y no sale en <see cref="ToString"/>.
/// </summary>
public sealed record HelpdeskVideoUploadGrantResponse(string Key, string UploadUrl, DateTime ExpiresAtUtc)
{
    public override string ToString() =>
        $"HelpdeskVideoUploadGrantResponse {{ Key = {Key}, ExpiresAtUtc = {ExpiresAtUtc:O}, UploadUrl = [REDACTED] }}";
}
