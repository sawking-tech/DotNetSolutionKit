namespace NamespaceRoot.ProductName.Common.Exceptions;

/// <summary>
/// Thrown when a downstream service is temporarily unavailable.
/// </summary>
public class ServiceUnavailableException : Exception
{
    public string? ErrorCode { get; }

    /// <summary>Optional delay in seconds for the HTTP <c>Retry-After</c> response header.</summary>
    public int? RetryAfterSeconds { get; }

    public ServiceUnavailableException(string? message, string? errorCode = null, int? retryAfterSeconds = null)
        : base(message)
    {
        ErrorCode = errorCode;
        RetryAfterSeconds = retryAfterSeconds;
    }

    public ServiceUnavailableException(
        string? message,
        Exception innerException,
        string? errorCode = null,
        int? retryAfterSeconds = null)
        : base(message, innerException)
    {
        ErrorCode = errorCode;
        RetryAfterSeconds = retryAfterSeconds;
    }
}
