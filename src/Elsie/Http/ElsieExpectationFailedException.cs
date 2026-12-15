namespace Elsie.Web.Http;

/// <summary>
/// Raised by the HTTP/1.1 request reader when the client sends an <c>Expect</c> value other than
/// <c>100-continue</c>; the connection answers 417 Expectation Failed (RFC 9110 §10.1.1).
/// </summary>
internal sealed class ElsieExpectationFailedException(string message) : Exception(message);
