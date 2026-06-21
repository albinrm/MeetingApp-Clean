using Azure.Storage.Blobs;
using ExchangeTest.Data;
using ExchangeTest.Models;
using Microsoft.EntityFrameworkCore;

namespace ExchangeTest.Services
{
    public class AudioRecordingService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<AudioRecordingService> _logger;
        private readonly IConfiguration _configuration;
        private readonly BlobServiceClient _blobServiceClient;
        private readonly SpeechService _speechService;

        public AudioRecordingService(
            IServiceScopeFactory scopeFactory,
            ILogger<AudioRecordingService> logger,
            IConfiguration configuration,
            BlobServiceClient blobServiceClient,
            SpeechService speechService)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
            _configuration = configuration;
            _blobServiceClient = blobServiceClient;
            _speechService = speechService;
        }

        public async Task<int> StartRecordingAsync(int completedMeetingId)
        {
            using var scope = _scopeFactory.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var recording = new MeetingRecording
            {
                CompletedMeetingId = completedMeetingId,
                Status = ProcessingStatus.Processing,
                CreatedAt = DateTime.UtcNow
            };

            context.MeetingRecordings.Add(recording);
            await context.SaveChangesAsync();

            _logger.LogInformation("Started recording for CompletedMeeting {CompletedMeetingId}", completedMeetingId);
            return recording.Id;
        }

        public async Task<bool> UploadAudioAsync(int recordingId, Stream audioStream, string fileName, string language = "sv-SE")
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                var recording = await context.MeetingRecordings.FindAsync(recordingId);
                if (recording == null) return false;

                // Generate unique blob name
                var blobName = $"recordings/{recordingId}/{DateTime.UtcNow:yyyyMMddHHmmss}_{fileName}";

                var containerClient = _blobServiceClient.GetBlobContainerClient("meeting-recordings");
                await containerClient.CreateIfNotExistsAsync();

                var blobClient = containerClient.GetBlobClient(blobName);
                await blobClient.UploadAsync(audioStream, overwrite: true);

                // Update recording with blob URL
                recording.AudioBlobUrl = blobClient.Uri.ToString();
                await context.SaveChangesAsync();

                // Start background processing with language
                _ = Task.Run(async () => await ProcessRecordingAsync(recordingId, language));

                _logger.LogInformation("Audio uploaded for recording {RecordingId}, Language: {Language}", recordingId, language);
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to upload audio for recording {RecordingId}", recordingId);
                return false;
            }
        }

        private async Task ProcessRecordingAsync(int recordingId, string language = "sv-SE")
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                var recording = await context.MeetingRecordings.FindAsync(recordingId);
                if (recording == null) return;

                _logger.LogInformation("Starting AI processing for recording {RecordingId}, Language: {Language}", recordingId, language);

                // Download audio from blob
                var audioStream = await DownloadAudioFromBlobAsync(recording.AudioBlobUrl);
                if (audioStream == null)
                {
                    throw new Exception("Failed to download audio from blob storage");
                }

                // Transcribe audio with specified language
                var transcription = await _speechService.TranscribeAudioStreamAsync(audioStream, "recording.webm", language);

                // Append transcription to existing notes
                await AppendTranscriptionToNotesAsync(context, recording.CompletedMeetingId, transcription);

                // Delete audio file
                await DeleteAudioFileAsync(recording.AudioBlobUrl);

                // Mark as completed and clean up
                context.MeetingRecordings.Remove(recording);
                await context.SaveChangesAsync();

                _logger.LogInformation("Successfully processed recording {RecordingId}", recordingId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to process recording {RecordingId}: {Error}", recordingId, ex.Message);

                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                    var recording = await context.MeetingRecordings.FindAsync(recordingId);
                    if (recording != null)
                    {
                        recording.Status = ProcessingStatus.Failed;
                        recording.ErrorMessage = ex.Message;
                        await context.SaveChangesAsync();
                    }
                }
                catch (Exception updateEx)
                {
                    _logger.LogError(updateEx, "Failed to update recording status for {RecordingId}", recordingId);
                }
            }
        }

        private async Task<Stream?> DownloadAudioFromBlobAsync(string blobUrl)
        {
            try
            {
                var blobName = blobUrl.Split("/meeting-recordings/")[1];
                var containerClient = _blobServiceClient.GetBlobContainerClient("meeting-recordings");
                var blobClient = containerClient.GetBlobClient(blobName);

                var response = await blobClient.DownloadStreamingAsync();

                var memoryStream = new MemoryStream();
                await response.Value.Content.CopyToAsync(memoryStream);
                memoryStream.Position = 0;

                return memoryStream;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to download audio from blob: {BlobUrl}", blobUrl);
                return null;
            }
        }

        private async Task AppendTranscriptionToNotesAsync(AppDbContext context, int completedMeetingId, string transcription)
        {
            var completedMeeting = await context.CompletedMeetings.FindAsync(completedMeetingId);
            if (completedMeeting == null) return;

            // Append transcription to existing notes
            if (string.IsNullOrEmpty(completedMeeting.Notes))
            {
                completedMeeting.Notes = $"--- Transkribering ---\n{transcription}";
            }
            else
            {
                completedMeeting.Notes += $"\n\n--- Transkribering ---\n{transcription}";
            }

            await context.SaveChangesAsync();

            _logger.LogInformation("Appended transcription to CompletedMeeting {CompletedMeetingId}", completedMeetingId);
        }

        private async Task DeleteAudioFileAsync(string blobUrl)
        {
            try
            {
                var blobName = blobUrl.Split("/meeting-recordings/")[1];
                var containerClient = _blobServiceClient.GetBlobContainerClient("meeting-recordings");
                var blobClient = containerClient.GetBlobClient(blobName);
                await blobClient.DeleteIfExistsAsync();
                _logger.LogInformation("Deleted audio file: {BlobUrl}", blobUrl);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to delete audio file: {BlobUrl}", blobUrl);
            }
        }

        public async Task<ProcessingStatus?> GetRecordingStatusAsync(int completedMeetingId)
        {
            using var scope = _scopeFactory.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var recording = await context.MeetingRecordings
                .FirstOrDefaultAsync(r => r.CompletedMeetingId == completedMeetingId);

            return recording?.Status;
        }
    }
}