namespace Cayeshni.Application.Common.Exceptions;

public class TooManyRequestsException : Exception
{
    public TooManyRequestsException(TimeSpan retryAfter)
        : base("Too many attempts. Please wait a few minutes and try again.")
    {
        RetryAfter = retryAfter;
    }

    public TimeSpan RetryAfter { get; }
}
