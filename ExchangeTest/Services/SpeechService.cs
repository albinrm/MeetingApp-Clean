using Microsoft.CognitiveServices.Speech;
using Microsoft.CognitiveServices.Speech.Audio;
using Microsoft.CognitiveServices.Speech.Transcription;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System;
using System.IO;
using System.Threading.Tasks;

namespace ExchangeTest.Services
{
    public class SpeechService
    {
        private readonly IConfiguration _configuration;
        private readonly ILogger<SpeechService> _logger;
        private readonly string _speechKey;
        private readonly string _speechRegion;

        public SpeechService(IConfiguration configuration, ILogger<SpeechService> logger)
        {
            _configuration = configuration;
            _logger = logger;
            _speechKey = _configuration["AzureSpeech:Key"];
            _speechRegion = _configuration["AzureSpeech:Region"];

            if (IsConfigured())
            {
                _logger.LogInformation("Azure Speech Service configured. Region: {Region}, Key: {KeyMask}",
                    _speechRegion, MaskKey(_speechKey));
            }
            else
            {
                _logger.LogWarning("Azure Speech Service not configured");
            }
        }

        public bool IsConfigured()
        {
            return !string.IsNullOrEmpty(_speechKey) && !string.IsNullOrEmpty(_speechRegion);
        }

        public string GetMaskedKey()
        {
            return MaskKey(_speechKey);
        }

        private static string MaskKey(string key)
        {
            if (string.IsNullOrEmpty(key))
                return "Not set";

            if (key.Length <= 4)
                return "****";

            return $"{key[..4]}****{key[^4..]}";
        }

        public async Task<string> TestConnectionAsync()
        {
            try
            {
                if (!IsConfigured())
                {
                    return "❌ Speech service not configured. Please set AzureSpeech:Key and AzureSpeech:Region.";
                }

                var config = SpeechConfig.FromSubscription(_speechKey, _speechRegion);
                using var recognizer = new SpeechRecognizer(config);

                _logger.LogInformation("Testing Speech Service connection. Region: {Region}, Key: {KeyMask}",
                    _speechRegion, MaskKey(_speechKey));

                return $"✅ Speech service connection successful. Region: {_speechRegion}";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Speech service connection failed. Region: {Region}", _speechRegion);
                return $"❌ Speech service connection failed: {ex.Message}";
            }
        }

        public async Task<string> TranscribeAudioStreamAsync(Stream audioStream, string originalFileName = null, string language = "sv-SE")
        {
            if (!IsConfigured())
            {
                throw new InvalidOperationException("Azure Speech service not configured");
            }

            _logger.LogInformation("Starting transcription. File: {FileName}, Size: {Size} bytes, Language: {Language}",
                originalFileName, audioStream.Length, language);

            var config = SpeechConfig.FromSubscription(_speechKey, _speechRegion);
            config.SpeechRecognitionLanguage = language;
            config.OutputFormat = OutputFormat.Detailed;
            config.SetProperty("DiarizationEnabled", "true");
            config.SetProperty("DiarizationMaxSpeakers", "3");

            try
            {
                var result = await TranscribeStream(config, audioStream);

                _logger.LogInformation("Transcription completed. Result length: {Length} characters, Language: {Language}",
                    result?.Length ?? 0, language);

                return result;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Transcription failed for file: {FileName}, Language: {Language}", originalFileName, language);
                throw;
            }
        }

        private async Task<string> TranscribeStream(SpeechConfig config, Stream audioStream)
        {
            audioStream.Position = 0;
            var audioData = new byte[audioStream.Length];
            await audioStream.ReadAsync(audioData, 0, audioData.Length);

            using var pushStream = AudioInputStream.CreatePushStream(AudioStreamFormat.GetCompressedFormat(AudioStreamContainerFormat.ANY));
            using var audioConfig = AudioConfig.FromStreamInput(pushStream);
            using var transcriber = new ConversationTranscriber(config, audioConfig);

            var allText = new System.Text.StringBuilder();
            var completionSource = new TaskCompletionSource<string>();

            transcriber.Transcribed += (s, e) =>
            {
                if (e.Result.Reason == ResultReason.RecognizedSpeech)
                {
                    var speaker = string.IsNullOrEmpty(e.Result.SpeakerId) ? "Okänd" : e.Result.SpeakerId;
                    allText.AppendLine($"[{speaker}]: {e.Result.Text}");
                }
            };

            transcriber.Canceled += (s, e) =>
            {
                if (e.Reason == CancellationReason.EndOfStream)
                {
                    var result = allText.ToString().Trim();
                    completionSource.TrySetResult(string.IsNullOrEmpty(result) ? "No speech recognized in the audio file." : result);
                }
                else
                {
                    var details = e.Reason == CancellationReason.Error
                        ? $"{e.ErrorCode}: {e.ErrorDetails}"
                        : e.Reason.ToString();
                    _logger.LogError("Speech recognition canceled: {Details}", details);
                    completionSource.TrySetException(new Exception($"Recognition failed: {details}"));
                }
            };

            transcriber.SessionStopped += (s, e) =>
            {
                var result = allText.ToString().Trim();
                completionSource.TrySetResult(string.IsNullOrEmpty(result) ? "No speech recognized in the audio file." : result);
            };

            await transcriber.StartTranscribingAsync();
            pushStream.Write(audioData);
            pushStream.Close();

            var timeoutTask = Task.Delay(TimeSpan.FromMinutes(60));
            var completedTask = await Task.WhenAny(completionSource.Task, timeoutTask);

            await transcriber.StopTranscribingAsync();

            if (completedTask == timeoutTask)
                throw new TimeoutException("Speech recognition timed out");

            return await completionSource.Task;
        }

        public async Task<(bool IsValid, string ErrorMessage)> ValidateAudioFileAsync(Stream audioStream, string fileName)
        {
            var extension = Path.GetExtension(fileName).ToLowerInvariant();
            var supportedFormats = new[] { ".wav", ".mp3", ".m4a", ".webm", ".ogg", ".flac" };

            if (!supportedFormats.Contains(extension))
                return (false, $"Unsupported file format: {extension}. Use WAV, MP3, M4A, WebM, OGG, or FLAC");

            if (audioStream.Length > 100 * 1024 * 1024)
                return (false, "File too large. Use files smaller than 100MB");

            if (audioStream.Length < 1024)
                return (false, "File too small. Audio file appears to be empty");

            return (true, null);
        }
    }
}