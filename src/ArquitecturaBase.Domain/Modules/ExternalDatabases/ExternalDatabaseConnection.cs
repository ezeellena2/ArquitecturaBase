using System.Net;
using ArquitecturaBase.Domain.Common;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Modules.ExternalDatabases;

public sealed class ExternalDatabaseConnection : Entity, IAuditable
{
    /// <summary>How long a successful test proves that the account only reads. A later grant shows up in the next test.</summary>
    public static readonly TimeSpan ReadOnlyVerificationLifetime = TimeSpan.FromHours(24);

    private ExternalDatabaseConnection() { }

    public ExternalDatabaseConnection(Guid id, string code, string name, ExternalDatabaseTarget target,
        ExternalDatabaseServerCertificate? serverCertificate, ExternalDatabasePassword password, bool isEnabled) : base(id)
    {
        if (IsPinned(target) != serverCertificate is not null)
        {
            throw new ArgumentException("Only a pinned connection has a server certificate, and it always has one.", nameof(serverCertificate));
        }

        Code = code;
        Name = name;
        Target = target;
        ServerCertificate = serverCertificate;
        Password = password;
        IsEnabled = isEnabled;
    }

    public string Code { get; private set; } = null!;
    public string Name { get; private set; } = null!;
    public ExternalDatabaseTarget Target { get; private set; } = null!;
    /// <summary>The only certificate a pinned connection accepts from its SQL Server (AB-353).</summary>
    public ExternalDatabaseServerCertificate? ServerCertificate { get; private set; }
    public ExternalDatabasePassword Password { get; private set; } = null!;
    public bool IsEnabled { get; private set; }
    public DateTime? LastTestedAtUtc { get; private set; }
    public ExternalDatabaseTestStatus LastTestStatus { get; private set; }
    public int? LastTestLatencyMs { get; private set; }
    public string? LastTestErrorCode { get; private set; }
    public long Revision { get; private set; } = 1;
    public DateTime CreatedAtUtc { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public DateTime? ModifiedAtUtc { get; private set; }
    public Guid? ModifiedBy { get; private set; }

    /// <summary>
    /// <paramref name="newCertificate"/> and <paramref name="password"/> keep the saved ones when null. Another certificate
    /// is another destination: the stored password never goes to a server chosen without knowing it.
    /// </summary>
    public Result Update(string code, string name, ExternalDatabaseTarget target, ExternalDatabaseServerCertificate? newCertificate,
        ExternalDatabasePassword? password, bool isEnabled)
    {
        var certificate = IsPinned(target) ? newCertificate ?? ServerCertificate : null;
        if (IsPinned(target) && certificate is null)
        {
            return ExternalDatabaseErrors.ServerCertificateRequired;
        }

        if (password is null && (!Target.HasSameIdentity(target) || certificate != ServerCertificate))
        {
            return ExternalDatabaseErrors.PasswordRequiredForDestination;
        }

        if (Code == code && Name == name && Target == target && certificate == ServerCertificate && IsEnabled == isEnabled &&
            password is null)
        {
            return Result.Success();
        }

        if (Target != target || certificate != ServerCertificate || password is not null)
        {
            LastTestedAtUtc = null;
            LastTestStatus = ExternalDatabaseTestStatus.Untested;
            LastTestLatencyMs = null;
            LastTestErrorCode = null;
        }

        Code = code;
        Name = name;
        if (Target != target)
        {
            Target = target;
        }
        if (certificate != ServerCertificate)
        {
            ServerCertificate = certificate;
        }
        Password = password ?? Password;
        IsEnabled = isEnabled;
        Revision++;
        return Result.Success();
    }

    public void RecordTest(DateTime testedAtUtc, int latencyMs, string? errorCode)
    {
        LastTestedAtUtc = testedAtUtc;
        LastTestLatencyMs = latencyMs;
        LastTestErrorCode = errorCode;
        LastTestStatus = errorCode is null ? ExternalDatabaseTestStatus.Succeeded : ExternalDatabaseTestStatus.Failed;
        Revision++;
    }

    /// <summary>A reader uses the connection only while it is enabled and its last successful test has not expired.</summary>
    public bool IsReadableAt(DateTime nowUtc) => IsReadable(IsEnabled, LastTestStatus, LastTestedAtUtc, nowUtc);

    public static bool IsReadable(bool isEnabled, ExternalDatabaseTestStatus lastTestStatus, DateTime? lastTestedAtUtc, DateTime nowUtc) =>
        isEnabled && lastTestStatus == ExternalDatabaseTestStatus.Succeeded && lastTestedAtUtc is { } testedAtUtc &&
        nowUtc < testedAtUtc + ReadOnlyVerificationLifetime;

    public static bool IsValidCode(string code) =>
        code.Length is > 0 and <= 80 &&
        code.Split('-').All(part => part.Length > 0 && part.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c)));

    public static bool IsValidHost(string host)
    {
        if (IPAddress.TryParse(host, out var address))
        {
            return address.ToString().Equals(host, StringComparison.OrdinalIgnoreCase);
        }

        return host.Length is > 0 and <= 253 &&
            host.Split('.').All(label => label.Length is > 0 and <= 63 &&
                char.IsAsciiLetterOrDigit(label[0]) && char.IsAsciiLetterOrDigit(label[^1]) &&
                label.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')) &&
            host.Any(char.IsAsciiLetter);
    }

    private static bool IsPinned(ExternalDatabaseTarget target) => target.TlsMode == ExternalDatabaseTlsMode.PinnedServerCertificate;

    public static bool CanUseTls(string host, ExternalDatabaseTlsMode mode, string? certificateName) =>
        mode switch
        {
            ExternalDatabaseTlsMode.PinnedServerCertificate => host == "127.0.0.1" && certificateName is null,
            ExternalDatabaseTlsMode.Mandatory or ExternalDatabaseTlsMode.Strict => certificateName is null || IsValidHost(certificateName),
            _ => false
        };
}
