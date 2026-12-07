using System;
using System.Collections.Generic;
using System.Text.Json;

namespace OnlineProxy.Api;

/// <summary>Base class of every exception thrown by the SDK.</summary>
public class OnlineProxyException : Exception
{
    /// <summary>Creates the exception.</summary>
    public OnlineProxyException(string message) : base(message) { }

    /// <summary>Creates the exception with an inner exception.</summary>
    public OnlineProxyException(string message, Exception? innerException) : base(message, innerException) { }
}

/// <summary>
/// The API answered with an error: a non-2xx status with a JSON body, or a 2xx body that is only
/// <c>{"error": "..."}</c> (billing errors of <c>sale/order</c>, <c>sale/batchOrder</c>, <c>user/payment/check-balance</c>).
/// Branch on the type or <see cref="Status"/>, never on <see cref="Exception.Message"/> (it is localized).
/// </summary>
public class ApiException : OnlineProxyException
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> NoErrors = new Dictionary<string, IReadOnlyList<string>>();

    /// <summary>Creates the exception.</summary>
    public ApiException(int status, string message, IReadOnlyDictionary<string, IReadOnlyList<string>>? errors = null, JsonElement? body = null)
        : base(message)
    {
        Status = status;
        Errors = errors ?? NoErrors;
        Body = body;
    }

    /// <summary>HTTP status (<c>200</c> for the billing quirk).</summary>
    public int Status { get; }

    /// <summary>Field path (dot notation, e.g. <c>filters.type</c>) → messages; empty unless the server sent <c>errors</c>.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Errors { get; }

    /// <summary>The parsed response body.</summary>
    public JsonElement? Body { get; }
}

/// <summary>401 or 403: missing or wrong token, API access disabled, IP not allowed, or someone else's resource.</summary>
public sealed class AuthException : ApiException
{
    /// <summary>Creates the exception.</summary>
    public AuthException(int status, string message, IReadOnlyDictionary<string, IReadOnlyList<string>>? errors = null, JsonElement? body = null)
        : base(status, message, errors, body) { }
}

/// <summary>456: the account is banned.</summary>
public sealed class BannedException : ApiException
{
    /// <summary>Creates the exception.</summary>
    public BannedException(int status, string message, IReadOnlyDictionary<string, IReadOnlyList<string>>? errors = null, JsonElement? body = null)
        : base(status, message, errors, body) { }
}

/// <summary>404: the id in the path does not exist.</summary>
public sealed class NotFoundException : ApiException
{
    /// <summary>Creates the exception.</summary>
    public NotFoundException(int status, string message, IReadOnlyDictionary<string, IReadOnlyList<string>>? errors = null, JsonElement? body = null)
        : base(status, message, errors, body) { }
}

/// <summary>422: validation failed; see <see cref="ApiException.Errors"/>.</summary>
public sealed class ValidationException : ApiException
{
    /// <summary>Creates the exception.</summary>
    public ValidationException(int status, string message, IReadOnlyDictionary<string, IReadOnlyList<string>>? errors = null, JsonElement? body = null)
        : base(status, message, errors, body) { }
}

/// <summary>429: rate limit or a per-proxy cooldown.</summary>
public sealed class RateLimitException : ApiException
{
    /// <summary>Creates the exception.</summary>
    public RateLimitException(int status, string message, IReadOnlyDictionary<string, IReadOnlyList<string>>? errors = null, JsonElement? body = null, int? retryAfter = null)
        : base(status, message, errors, body)
    {
        RetryAfter = retryAfter;
    }

    /// <summary>Seconds from the <c>Retry-After</c> header; <c>null</c> when the server sent none (e.g. the subscription limit).</summary>
    public int? RetryAfter { get; }
}

/// <summary>Network failure, request timeout, or a response that is not JSON where JSON was expected.</summary>
public sealed class TransportException : OnlineProxyException
{
    /// <summary>Creates the exception.</summary>
    public TransportException(string message, int? status = null, string body = "", Exception? innerException = null)
        : base(message, innerException)
    {
        Status = status;
        Body = body;
    }

    /// <summary>HTTP status, or <c>null</c> when no response arrived (network error, timeout).</summary>
    public int? Status { get; }

    /// <summary>Start of the response body (up to 500 chars), empty when none.</summary>
    public string Body { get; }
}
