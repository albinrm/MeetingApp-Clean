using Azure.Storage.Blobs;
using ExchangeTest.Data;
using ExchangeTest.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ExchangeTest
{
    public class Program
    {
        public static void Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            // Enterprise Security Configuration
            builder.Services.Configure<ForwardedHeadersOptions>(options =>
            {
                options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            });

            // Add services to the container.
            builder.Services.AddRazorPages();

            // Add database - SQLite for local, SQL Server for Azure with retry logic
            builder.Services.AddDbContext<AppDbContext>(options =>
            {
                var connectionString = builder.Configuration.GetConnectionString("AZURE_SQL_CONNECTIONSTRING");

                if (builder.Environment.IsDevelopment() || string.IsNullOrEmpty(connectionString))
                {
                    // Local development - use SQLite
                    options.UseSqlite(connectionString ?? "Data Source=meetings.db");
                }
                else
                {
                    // Production/Azure - use SQL Server with retry logic
                    options.UseSqlServer(connectionString, sqlOptions =>
                        sqlOptions.EnableRetryOnFailure(
                            maxRetryCount: 5,
                            maxRetryDelay: TimeSpan.FromSeconds(30),
                            errorNumbersToAdd: null));
                }
            });

            // Add our services
            builder.Services.AddScoped<MeetingService>();
            builder.Services.AddScoped<ProfileService>();
            builder.Services.AddScoped<SubordinateService>();

            // Add the Speech service
            builder.Services.AddScoped<SpeechService>();

            // Add HttpContextAccessor for security helper
            builder.Services.AddHttpContextAccessor();

            // Configure secure session management
            builder.Services.AddDataProtection()
                .PersistKeysToFileSystem(new DirectoryInfo("./keys"))
                .SetApplicationName("ExchangeTestApp")
                .SetDefaultKeyLifetime(TimeSpan.FromDays(14));

            builder.Services.AddDistributedMemoryCache();
            builder.Services.AddSession(options =>
            {
                options.IdleTimeout = TimeSpan.FromMinutes(15); // Match Exchange timeout
                options.Cookie.HttpOnly = true; // Prevent XSS
                options.Cookie.IsEssential = true;
                options.Cookie.SecurePolicy = CookieSecurePolicy.Always; // HTTPS only
                options.Cookie.SameSite = SameSiteMode.Strict; // CSRF protection
                options.Cookie.Name = "__ExchangeSession"; // Custom name
            });

            // Add security headers
            builder.Services.AddHsts(options =>
            {
                options.Preload = true;
                options.IncludeSubDomains = true;
                options.MaxAge = TimeSpan.FromDays(365);
            });

            // Add logging for security events
            builder.Services.AddLogging(logging =>
            {
                logging.AddConsole();
                logging.AddDebug();
                if (builder.Environment.IsProduction())
                {
                    logging.AddEventLog(); // Windows Event Log in production
                }
            });


            // Add Azure Blob Storage service
            builder.Services.AddSingleton(x =>
            {
                var connectionString = builder.Configuration.GetConnectionString("AzureStorage");
                if (string.IsNullOrEmpty(connectionString))
                {
                    throw new InvalidOperationException("AzureStorage connection string not found");
                }
                return new BlobServiceClient(connectionString);
            });

            // Add the audio recording service
            builder.Services.AddScoped<AudioRecordingService>();

            var app = builder.Build();

            // Configure the HTTP request pipeline with security middleware
            app.UseForwardedHeaders();

            if (!app.Environment.IsDevelopment())
            {
                app.UseExceptionHandler("/Error");
                app.UseHsts(); // Enforce HTTPS
            }

            // Security middleware pipeline
            app.UseHttpsRedirection(); // Always redirect to HTTPS

            // Add security headers middleware
            app.Use(async (context, next) =>
            {
                // Security headers
                context.Response.Headers.Add("X-Content-Type-Options", "nosniff");
                context.Response.Headers.Add("X-Frame-Options", "DENY");
                context.Response.Headers.Add("X-XSS-Protection", "1; mode=block");
                context.Response.Headers.Add("Referrer-Policy", "strict-origin-when-cross-origin");
                context.Response.Headers.Add("Content-Security-Policy",
                    "default-src 'self'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; img-src 'self' data:;");

                // Remove server identification
                context.Response.Headers.Remove("Server");

                await next();
            });

            app.UseRouting();
            app.UseAuthorization();

            // Enable secure session middleware
            app.UseSession();

            // Add request logging for security auditing
            app.Use(async (context, next) =>
            {
                var logger = app.Services.GetRequiredService<ILogger<Program>>();

                // Log sensitive operations
                if (context.Request.Path.StartsWithSegments("/Login") ||
                    context.Request.Path.StartsWithSegments("/SessionCalendar"))
                {
                    logger.LogInformation("Security-sensitive request: {Method} {Path} from {IP}",
                        context.Request.Method,
                        context.Request.Path,
                        context.Connection.RemoteIpAddress);
                }

                await next();
            });

            app.MapStaticAssets();
            app.MapRazorPages().WithStaticAssets();

            // Initialize the security helper with HTTP context accessor
            var httpContextAccessor = app.Services.GetRequiredService<IHttpContextAccessor>();
            EnterpriseSecureExchangeHelper.Initialize(httpContextAccessor);

            // Initialize database - creates tables if they don't exist
            using (var scope = app.Services.CreateScope())
            {
                var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();

                try
                {
                    // Ensure database is created and up to date
                    context.Database.EnsureCreated();
                    logger.LogInformation("Database initialized successfully");
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Failed to initialize database");
                    throw;
                }
            }

            app.Run();
        }
    }
}