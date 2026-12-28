using MppTests.Api.BLL.Abstract;
using System.Text.Json;
using System.Text;

namespace MppTests.Api.BLL.Services
{
    public class ChatGptAiClient : IAiClient
    {
        private readonly HttpClient _httpClient;
        //private readonly string _apiKey;
        private readonly string _model;
        private readonly string _apiUrl;
        private readonly ILogger<ChatGptAiClient> _logger;

        private const int MaxAttempts = 4;

        public ChatGptAiClient(HttpClient httpClient,
                               ILogger<ChatGptAiClient>? logger = null,
                               string model = "gpt-4o-mini")
        {
            _httpClient = httpClient;
            _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<ChatGptAiClient>.Instance;
            //_apiKey = apiKey;
            _model = model;
            _apiUrl = "https://api.openai.com/v1/chat/completions";
            //_httpClient.DefaultRequestHeaders.Add("Authorization", $"Bearer {_apiKey}");
        }

        // Метод для текстовых запросов
        public async Task<string> GetTextResponseAsync(
            string userPrompt,
            string systemPrompt,
            CancellationToken cancellationToken = default)
        {
            return await GetResponseInternalAsync(
                messages: new[]
                {
                    new { role = "system", content = systemPrompt },
                    new { role = "user", content = userPrompt }
                },
                cancellationToken
            );
        }

        // Метод для запросов с изображением (по URL)
        public async Task<string> GetImageResponseAsync(string prompt, string systemPrompt, string imageUrl)
        {
            var messages = new List<object>
            {
                new
                {
                    role = "system",
                    content = systemPrompt
                },
                new
                {
                    role = "user",
                    content = new List<object>
                    {
                        new
                        {
                            type = "text",
                            text = prompt
                        },
                        new
                        {
                            type = "image_url",
                            image_url = new
                            {
                                url = imageUrl
                            }
                        }
                    }
                }
            };

            return await GetResponseInternalAsync(messages.ToArray());
        }

        // Метод для запросов с изображением (base64)
        public async Task<string> GetImageResponseAsync(string prompt, string systemPrompt, byte[] imageData, string mimeType = "image/jpeg")
        {
            var base64Image = Convert.ToBase64String(imageData);
            var imageDataUrl = $"data:{mimeType};base64,{base64Image}";

            return await GetImageResponseAsync(prompt, systemPrompt, imageDataUrl);
        }

        // Общий внутренний метод для отправки запроса
        private async Task<string> GetResponseInternalAsync(object[] messages, CancellationToken cancellationToken = default)
        {
            var requestBody = new
            {
                model = _model,
                messages,
                temperature = 0.7
            };

            var jsonRequestBody = JsonSerializer.Serialize(requestBody);

            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    using var content = new StringContent(jsonRequestBody, Encoding.UTF8, "application/json");
                    using var response = await _httpClient.PostAsync(_apiUrl, content, cancellationToken);

                    if (!response.IsSuccessStatusCode)
                    {
                        var errorContent = await response.Content.ReadAsStringAsync(cancellationToken);
                        throw new Exception($"API Error: {response.StatusCode} - {errorContent}");
                    }

                    var responseContent = await response.Content.ReadAsStringAsync(cancellationToken);
                    using var jsonDoc = JsonDocument.Parse(responseContent);
                    var choices = jsonDoc.RootElement.GetProperty("choices");
                    return choices[0].GetProperty("message").GetProperty("content").GetString();
                }
                catch (Exception ex) when (IsTransient(ex) && !cancellationToken.IsCancellationRequested && attempt < MaxAttempts)
                {
                    _logger.LogWarning(ex, "AI request attempt {Attempt} failed, retrying", attempt);
                    await Task.Delay(TimeSpan.FromMilliseconds(500 * attempt), cancellationToken);
                }
            }
        }

        private static bool IsTransient(Exception ex) =>
            ex is TaskCanceledException or HttpRequestException;
    }
}
