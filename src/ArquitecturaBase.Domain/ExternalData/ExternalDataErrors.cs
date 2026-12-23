using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.ExternalData;

/// <summary>Reading another database of the installation, for whoever asks without knowing which module has its connections.</summary>
public static class ExternalDataErrors
{
    public static readonly Error NotReady = Error.ServiceUnavailable("ExternalData.Source.NotReady", "There is no connection ready to read the external database.");
    public static readonly Error Unavailable = Error.ServiceUnavailable("ExternalData.Source.Unavailable", "The external database did not answer.");
    public static readonly Error TooManyRows = Error.Validation("ExternalData.Source.TooManyRows", "The read returned more rows than it takes.");
}
