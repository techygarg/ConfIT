namespace User.Api.Error.Exceptions
{
    /// <summary>A dependency did not answer within the configured time.</summary>
    public class GatewayTimeoutException : System.Exception
    {
        public GatewayTimeoutException(string message, System.Exception ex = null) : base(message, ex)
        {
        }
    }
}
