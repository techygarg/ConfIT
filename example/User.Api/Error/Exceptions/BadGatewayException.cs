namespace User.Api.Error.Exceptions
{
    /// <summary>A dependency could not be reached, dropped the connection or answered with something unusable.</summary>
    public class BadGatewayException : System.Exception
    {
        public BadGatewayException(string message, System.Exception ex = null) : base(message, ex)
        {
        }
    }
}
