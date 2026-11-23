using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace User.Api.Operation.Provider
{
    public class JustAnotherServiceProvider : IJustAnotherServiceProvider
    {
        private readonly JustAnotherServiceProviderSettings _settings;
        private readonly HttpClient _clinet;

        public JustAnotherServiceProvider(JustAnotherServiceProviderSettings settings)
        {
            _settings = settings;
            _clinet = new HttpClient();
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

        // The dependency may fail once and then answer: a 5xx is tried a second time. A request cannot be sent twice,
        // so each try builds its own. This is what lets a component test serve a 500 and then a 200 from one stub
        // (`responses:`) and verify that the service made both calls (`verify:`).
        private async Task<EmailResponse> Read(Func<HttpRequestMessage> request)
        {
            var response = await _clinet.SendAsync(request());
            if ((int)response.StatusCode >= 500)
            {
                response.Dispose();
                response = await _clinet.SendAsync(request());
            }

            return JsonConvert.DeserializeObject<EmailResponse>(await response.Content.ReadAsStringAsync());
        }
    }
}
