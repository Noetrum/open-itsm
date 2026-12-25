namespace Noetrum.Expressions;

public sealed class JsonLogicException : Exception
{
    public JsonLogicException()
    {
    }

    public JsonLogicException(string message)
        : base(message)
    {
    }

    public JsonLogicException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
