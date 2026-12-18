namespace User.Api.Operation.Provider
{
    public class JustAnotherServiceProviderSettings
    {
        public string Url { get; set; }

        /// <summary>How long a call to the dependency may take, in milliseconds. Zero or absent: the HttpClient default.</summary>
        public int TimeoutMs { get; set; }
    }
}
