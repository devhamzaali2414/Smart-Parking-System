using System;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SmartParkingUI.Models;

namespace SmartParkingUI.Services
{
    public sealed class BackendApiClient : IDisposable
    {
        private readonly HttpClient _http = new HttpClient();
        private bool _disposed;

        public async Task LoadDatasetAsync(string baseUrl, CancellationToken ct)
        {
            var url = $"{baseUrl.TrimEnd('/')}/load_dataset";
            var payload = JsonSerializer.Serialize(new { timestamp = DateTime.UtcNow.ToString("s") });
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");

            using var resp = await _http.PostAsync(url, content, ct);
            var txt = await resp.Content.ReadAsStringAsync(ct);

            if (!resp.IsSuccessStatusCode)
                throw new Exception($"Load dataset failed: {resp.StatusCode} {txt}");
        }

        public async Task TrainRlAsync(string baseUrl, int episodes, CancellationToken ct)
        {
            var url = $"{baseUrl.TrimEnd('/')}/train";
            var payload = JsonSerializer.Serialize(new { episodes, timestamp = DateTime.UtcNow.ToString("s") });
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");

            using var resp = await _http.PostAsync(url, content, ct);
            var txt = await resp.Content.ReadAsStringAsync(ct);

            if (!resp.IsSuccessStatusCode)
                throw new Exception($"Train RL failed: {resp.StatusCode} {txt}");
        }

        public async Task<SimulateArrivalResponse> SimulateArrivalAsync(string baseUrl, object requestObj, CancellationToken ct)
        {
            var url = $"{baseUrl.TrimEnd('/')}/simulate/arrival";
            var payload = JsonSerializer.Serialize(requestObj);
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");

            using var resp = await _http.PostAsync(url, content, ct);
            var txt = await resp.Content.ReadAsStringAsync(ct);

            if (!resp.IsSuccessStatusCode)
                throw new Exception($"Simulate failed: {resp.StatusCode} {txt}");

            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            return JsonSerializer.Deserialize<SimulateArrivalResponse>(txt, options) ?? new SimulateArrivalResponse();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _http.Dispose();
        }
    }
}
