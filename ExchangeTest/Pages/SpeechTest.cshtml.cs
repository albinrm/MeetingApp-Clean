using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Http.Features;
using ExchangeTest.Services;
using System.Collections.Concurrent;

namespace ExchangeTest.Pages
{
    // DISABLED: dev/test page, re-enable by removing the NotFound() returns below
    [RequestFormLimits(MultipartBodyLengthLimit = 104857600)]
    [RequestSizeLimit(104857600)]
    public class SpeechTestModel : PageModel
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly SpeechService _speechService;
        private static readonly ConcurrentDictionary<string, (string? Result, string? Error, bool Done)> _jobs = new();

        public SpeechTestModel(SpeechService speechService, IServiceScopeFactory scopeFactory)
        {
            _speechService = speechService;
            _scopeFactory = scopeFactory;
        }

        public bool IsConfigured { get; set; }
        public string MaskedKey { get; set; } = "";
        public string? JobId { get; set; }
        public bool IsProcessing { get; set; }

        public IActionResult OnGet() => NotFound();
        public IActionResult OnGetPollStatus(string jobId) => NotFound();
        public Task<IActionResult> OnPostTestConnectionAsync() => Task.FromResult<IActionResult>(NotFound());
        public Task<IActionResult> OnPostTestTranscriptionAsync(IFormFile testAudioFile, string language = "sv-SE") => Task.FromResult<IActionResult>(NotFound());

        /*
        public IActionResult OnGet()
        {
            if (!EnterpriseSecureExchangeHelper.IsAuthenticated(HttpContext.Session))
            {
                return RedirectToPage("/Login", new { returnUrl = "/SpeechTest" });
            }

            IsConfigured = _speechService.IsConfigured();
            MaskedKey = _speechService.GetMaskedKey();

            return Page();
        }

        public IActionResult OnGetPollStatus(string jobId)
        {
            if (_jobs.TryGetValue(jobId, out var job))
            {
                if (job.Done)
                {
                    _jobs.TryRemove(jobId, out _);
                    return new JsonResult(new { done = true, result = job.Result, error = job.Error });
                }
                return new JsonResult(new { done = false });
            }
            return new JsonResult(new { done = true, error = "Job not found" });
        }

        public async Task<IActionResult> OnPostTestConnectionAsync()
        {
            if (!EnterpriseSecureExchangeHelper.IsAuthenticated(HttpContext.Session))
            {
                return RedirectToPage("/Login");
            }

            var result = await _speechService.TestConnectionAsync();
            ViewData["TestResult"] = result;

            IsConfigured = _speechService.IsConfigured();
            MaskedKey = _speechService.GetMaskedKey();

            return Page();
        }

        public async Task<IActionResult> OnPostTestTranscriptionAsync(IFormFile testAudioFile, string language = "sv-SE")
        {
            if (!EnterpriseSecureExchangeHelper.IsAuthenticated(HttpContext.Session))
            {
                return RedirectToPage("/Login");
            }

            IsConfigured = _speechService.IsConfigured();
            MaskedKey = _speechService.GetMaskedKey();

            if (testAudioFile == null || testAudioFile.Length == 0)
            {
                ViewData["ErrorMessage"] = "Please select an audio file.";
                return Page();
            }

            // Validate file
            using var validationStream = testAudioFile.OpenReadStream();
            var (isValid, errorMessage) = await _speechService.ValidateAudioFileAsync(validationStream, testAudioFile.FileName);

            if (!isValid)
            {
                ViewData["ErrorMessage"] = $"Invalid audio file: {errorMessage}";
                return Page();
            }

            // Copy stream to memory before the request ends
            var memData = new byte[testAudioFile.Length];
            using var readStream = testAudioFile.OpenReadStream();
            await readStream.ReadAsync(memData);

            var jobId = Guid.NewGuid().ToString("N");
            var fileName = testAudioFile.FileName;
            _jobs[jobId] = (null, null, false);

            var scopeFactory = _scopeFactory;
            _ = Task.Run(async () =>
            {
                try
                {
                    using var scope = scopeFactory.CreateScope();
                    var speechService = scope.ServiceProvider.GetRequiredService<SpeechService>();
                    using var ms = new MemoryStream(memData);
                    var result = await speechService.TranscribeAudioStreamAsync(ms, fileName, language);
                    _jobs[jobId] = (result, null, true);
                }
                catch (Exception ex)
                {
                    _jobs[jobId] = (null, ex.Message, true);
                }
            });

            JobId = jobId;
            IsProcessing = true;
            return Page();
        }
        */
    }
}