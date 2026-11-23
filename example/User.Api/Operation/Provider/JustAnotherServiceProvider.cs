using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Newtonsoft.Json;
using User.Api.Error.Exceptions;

namespace User.Api.Operation.Provider
{
    public class JustAnotherServiceProvider : IJustAnotherServiceProvider
    {
        private readonly JustAnotherServiceProviderSettings _settings;
        private readonly HttpClient _clinet;

        public JustAnotherServiceProvider(JustAnotherServiceProviderSettings settings)
        {
            _settings = settings;
            _clinet = settings.TimeoutMs > 0
                ? new HttpClient { Timeout = TimeSpan.FromMilliseconds(settings.TimeoutMs) }
                : new HttpClient();
        }

        public async Task<EmailResponse> VerifyByGet(string email) =>
            await Read(() => new HttpRequestMessage(HttpMethod.Get, $"{_settings.Url}/api/demo/{email}"));

        public async Task<EmailResponse> VerifyByPost(string email) =>
            await Read(() => new HttpRequestMessage(HttpMethod.Post, $"{_settings.Url}/api/demo")
            {
                Content = JsonContent.Create(new { email })
            });

        public async Task<EmailResponse> VerifyByGetQuery(string email) =>
            await Read(() => new HttpRequestMessage(HttpMethod.Get, $"{_settings.Url}/api/demo?email={email}"));

        // What the service does when its dependency misbehaves, so a component test can drive each path with a stub:
        // too slow is a 504, a dropped connection or an answer that is not JSON is a 502. An empty body is passed on
        // as null, as it always was.
        private async Task<EmailResponse> Read(Func<HttpRequestMessage> request)
        {
            try
            {
                return JsonConvert.DeserializeObject<EmailResponse>(await SendTryingTwice(request));
            }
            catch (TaskCanceledException exception)
            {
                throw new GatewayTimeoutException("The dependency did not answer in time", exception);
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException or JsonException)
            {
                throw new BadGatewayException("The dependency returned no usable answer", exception);
            }
        }

        // The dependency may fail once and then answer: a 5xx, or a connection that drops, is tried a second time (a
        // request cannot be sent twice, so each try builds its own). A timeout is not retried: it would double the wait.
        // This is what lets a component test serve a failure and then a success from one stub (`responses:`) and
        // verify that the service made both calls (`verify:`).
        private async Task<string> SendTryingTwice(Func<HttpRequestMessage> request)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    using var response = await _clinet.SendAsync(request());
                    var body = await response.Content.ReadAsStringAsync();
                    if ((int)response.StatusCode < 500 || attempt == 2) return body;
                }
                catch (Exception exception) when (attempt == 1 && exception is HttpRequestException or IOException)
                {
                    // dropped: try again
                }
            }
        }
    }
}
