namespace avgstef.Core.Results;

/// <summary>
/// The outcome of an operation. Services return a failure with the real reason
/// instead of reporting success they cannot verify.
/// </summary>
public sealed record OperationResult(bool Succeeded, string Message, Exception? Exception = null)
{
    public static OperationResult Success(string message) => new(true, message);

    public static OperationResult Failure(string message, Exception? exception = null) => new(false, message, exception);
}
