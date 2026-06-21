using Microsoft.Exchange.WebServices.Data;
using System.Security.Cryptography;
using System.Text;
using System.Security.Principal;

namespace ExchangeTest
{
    public static class EnterpriseSecureExchangeHelper
    {
        // Configuration - these should come from secure app config
        private static readonly string EncryptionKey = GenerateOrRetrieveKey();
        private static readonly TimeSpan SessionTimeout = TimeSpan.FromMinutes(60); //
        private static readonly string ExchangeUrl = "https://exchange.fdnet.se/EWS/Exchange.asmx";

        // For accessing HTTP context
        private static IHttpContextAccessor? _httpContextAccessor;

        #region Public Methods

        public static void Initialize(IHttpContextAccessor httpContextAccessor)
        {
            _httpContextAccessor = httpContextAccessor;
        }

        public static ExchangeService GetAuthenticatedService(ISession session, ILogger? logger = null)
        {
            try
            {
                var credentials = GetStoredCredentials(session);
                if (credentials == null)
                {
                    throw new UnauthorizedAccessException("No valid credentials in session");
                }

                // Validate session hasn't expired
                if (IsSessionExpired(session))
                {
                    ClearCredentials(session);
                    throw new UnauthorizedAccessException("Session expired");
                }

                // Create service with enterprise security settings
                var service = CreateSecureExchangeService(credentials.Username, credentials.Password);

                // Update last access time
                UpdateSessionActivity(session);

                logger?.LogInformation("Exchange service created for user: {Username}",
                    MaskUsername(credentials.Username));

                return service;
            }
            catch (Exception ex)
            {
                logger?.LogWarning("Failed to create Exchange service: {Error}", ex.Message);
                throw;
            }
        }

        public static bool StoreCredentials(ISession session, string username, string password, ILogger? logger = null)
        {
            try
            {
                logger?.LogInformation("StoreCredentials: Starting validation for user: {Username}", MaskUsername(username));

                // First, validate credentials against Exchange
                logger?.LogInformation("StoreCredentials: Testing Exchange connection...");

                if (!ValidateCredentials(username, password))
                {
                    logger?.LogWarning("StoreCredentials: Validation failed for user: {Username}", MaskUsername(username));
                    return false;
                }

                logger?.LogInformation("StoreCredentials: Validation successful, encrypting credentials...");

                // Encrypt and store with enterprise-grade security
                var encryptedData = EncryptCredentials(username, password);
                var sessionId = GenerateSecureSessionId();

                session.SetString("SecureCredentials", encryptedData);
                session.SetString("SessionId", sessionId);
                session.SetString("CreatedAt", DateTime.UtcNow.ToBinary().ToString());
                session.SetString("LastActivity", DateTime.UtcNow.ToBinary().ToString());
                session.SetString("UserAgent", GetUserAgent());
                session.SetString("IpAddress", GetClientIpAddress());

                logger?.LogInformation("StoreCredentials: Successfully stored credentials for user: {Username}", MaskUsername(username));
                return true;
            }
            catch (Exception ex)
            {
                logger?.LogError("StoreCredentials: Failed to store credentials: {Error}", ex.Message);
                return false;
            }
        }

        public static bool IsAuthenticated(ISession session)
        {
            try
            {
                var credentials = session.GetString("SecureCredentials");
                var sessionId = session.GetString("SessionId");
                var createdAt = session.GetString("CreatedAt");

                if (string.IsNullOrEmpty(credentials) || string.IsNullOrEmpty(sessionId) || string.IsNullOrEmpty(createdAt))
                    return false;

                // Check if session expired
                if (IsSessionExpired(session))
                {
                    ClearCredentials(session);
                    return false;
                }

                // Validate session integrity
                return ValidateSessionIntegrity(session);
            }
            catch
            {
                return false;
            }
        }

        public static void ClearCredentials(ISession session)
        {
            var keys = new[] { "SecureCredentials", "SessionId", "CreatedAt", "LastActivity", "UserAgent", "IpAddress" };
            foreach (var key in keys)
            {
                session.Remove(key);
            }

            // Also clear profile session data using the extension method
            session.Remove("CurrentProfileId");
            session.Remove("CurrentUserEmail");
            session.Remove("CurrentUserDisplayName");
        }

        public static string? GetCurrentUsername(ISession session)
        {
            var credentials = GetStoredCredentials(session);
            return credentials?.Username;
        }

        #endregion

        #region UserCredentials Helper Class

        private class UserCredentials
        {
            public string Username { get; set; } = "";
            public string Password { get; set; } = "";
        }

        #endregion

        #region Enterprise Security Implementation

        private static WebCredentials CreateNtlmCredentials(string username, string password)
        {
            var webCreds = new WebCredentials(username, password);

            // On Linux, .NET tries Negotiate (Kerberos) first and silently fails without fallback.
            // Using CredentialCache with NTLM-only forces the correct auth scheme.
            var cache = new System.Net.CredentialCache();
            cache.Add(new Uri(ExchangeUrl), "NTLM", new System.Net.NetworkCredential(username, password, "FDNETASP"));

            var field = typeof(WebCredentials).GetField("credentials",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            field?.SetValue(webCreds, cache);

            return webCreds;
        }

        private static ExchangeService CreateSecureExchangeService(string username, string password)
        {
            var service = new ExchangeService(ExchangeVersion.Exchange2013_SP1);

            service.Credentials = CreateNtlmCredentials(username, password);
            service.Url = new Uri(ExchangeUrl);

            // Keep it simple - remove extra settings that might cause issues
            // service.PreAuthenticate = true;        // REMOVED
            // service.KeepAlive = false;             // REMOVED  
            // service.Timeout = 30000;               // REMOVED
            // service.UseDefaultCredentials = false; // REMOVED

            // Remove security headers that might interfere
            // service.HttpHeaders.Add("X-Content-Type-Options", "nosniff");     // REMOVED
            // service.HttpHeaders.Add("X-Frame-Options", "DENY");               // REMOVED
            // service.HttpHeaders.Add("X-XSS-Protection", "1; mode=block");     // REMOVED

            return service;
        }

        private static bool ValidateCredentials(string username, string password)
        {
            try
            {
                var testService = CreateSecureExchangeService(username, password);

                // Test connection with minimal data exposure
                var folder = Folder.Bind(testService, WellKnownFolderName.Calendar);

                return folder != null;
            }
            catch (ServiceRequestException ex)
            {
                // Log the specific error for debugging
                Console.WriteLine($"ValidateCredentials ServiceRequestException: {ex.Message}");
                return false; // Invalid credentials
            }
            catch (Exception ex)
            {
                // Log other errors but still throw them up
                Console.WriteLine($"ValidateCredentials Exception: {ex.Message}");
                throw; // Network or other issues
            }
        }

        private static string EncryptCredentials(string username, string password)
        {
            var data = $"{username}|{password}|{DateTime.UtcNow:O}";
            return EncryptString(data);
        }

        private static UserCredentials? GetStoredCredentials(ISession session)
        {
            try
            {
                var encryptedData = session.GetString("SecureCredentials");
                if (string.IsNullOrEmpty(encryptedData))
                    return null;

                var decryptedData = DecryptString(encryptedData);
                var parts = decryptedData.Split('|');

                if (parts.Length >= 2)
                {
                    return new UserCredentials
                    {
                        Username = parts[0],
                        Password = parts[1]
                    };
                }

                return null;
            }
            catch
            {
                return null;
            }
        }

        private static bool IsSessionExpired(ISession session)
        {
            try
            {
                var lastActivity = session.GetString("LastActivity");
                if (string.IsNullOrEmpty(lastActivity))
                    return true;

                var lastTime = DateTime.FromBinary(long.Parse(lastActivity));
                return DateTime.UtcNow.Subtract(lastTime) > SessionTimeout;
            }
            catch
            {
                return true;
            }
        }

        private static void UpdateSessionActivity(ISession session)
        {
            session.SetString("LastActivity", DateTime.UtcNow.ToBinary().ToString());
        }

        private static bool ValidateSessionIntegrity(ISession session)
        {
            // Additional security checks
            var storedUserAgent = session.GetString("UserAgent");
            var storedIpAddress = session.GetString("IpAddress");
            var currentUserAgent = GetUserAgent();
            var currentIpAddress = GetClientIpAddress();

            // Detect session hijacking attempts
            return storedUserAgent == currentUserAgent && storedIpAddress == currentIpAddress;
        }

        #endregion

        #region AES-256 Encryption (Production Grade)

        private static string EncryptString(string plainText)
        {
            using (var aes = Aes.Create())
            {
                aes.Key = Convert.FromBase64String(EncryptionKey);
                aes.GenerateIV();

                using (var encryptor = aes.CreateEncryptor())
                using (var ms = new MemoryStream())
                {
                    ms.Write(aes.IV, 0, aes.IV.Length);

                    using (var cs = new CryptoStream(ms, encryptor, CryptoStreamMode.Write))
                    using (var writer = new StreamWriter(cs))
                    {
                        writer.Write(plainText);
                    }

                    return Convert.ToBase64String(ms.ToArray());
                }
            }
        }

        private static string DecryptString(string cipherText)
        {
            var fullCipher = Convert.FromBase64String(cipherText);

            using (var aes = Aes.Create())
            {
                aes.Key = Convert.FromBase64String(EncryptionKey);

                var iv = new byte[aes.BlockSize / 8];
                var cipher = new byte[fullCipher.Length - iv.Length];

                Array.Copy(fullCipher, 0, iv, 0, iv.Length);
                Array.Copy(fullCipher, iv.Length, cipher, 0, cipher.Length);

                aes.IV = iv;

                using (var decryptor = aes.CreateDecryptor())
                using (var ms = new MemoryStream(cipher))
                using (var cs = new CryptoStream(ms, decryptor, CryptoStreamMode.Read))
                using (var reader = new StreamReader(cs))
                {
                    return reader.ReadToEnd();
                }
            }
        }

        #endregion

        #region Security Utilities

        private static string GenerateOrRetrieveKey()
        {
            // In production, this should come from:
            // - Azure Key Vault
            // - Hardware Security Module (HSM)
            // - Secure configuration file with restricted access
            // - Environment variable on secure server

            // For development, generate a secure key
            var keyPath = Path.Combine(Directory.GetCurrentDirectory(), "secure.key");

            if (File.Exists(keyPath))
            {
                return File.ReadAllText(keyPath);
            }

            // Generate new AES-256 key
            using (var aes = Aes.Create())
            {
                aes.GenerateKey();
                var key = Convert.ToBase64String(aes.Key);

                // Store securely (in production, use proper key management)
                File.WriteAllText(keyPath, key);

                // Set restrictive permissions
                if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
                {
                    File.SetUnixFileMode(keyPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }

                if (OperatingSystem.IsWindows())
                {
                    var fileInfo = new FileInfo(keyPath);
                    var accessControl = fileInfo.GetAccessControl();
                    accessControl.SetAccessRuleProtection(true, false);

                    // Only allow current user
                    var currentUser = WindowsIdentity.GetCurrent().Name;
                    accessControl.SetAccessRule(new System.Security.AccessControl.FileSystemAccessRule(
                        currentUser, System.Security.AccessControl.FileSystemRights.FullControl,
                        System.Security.AccessControl.AccessControlType.Allow));

                    fileInfo.SetAccessControl(accessControl);
                }

                return key;
            }
        }

        private static string GenerateSecureSessionId()
        {
            using (var rng = RandomNumberGenerator.Create())
            {
                var bytes = new byte[32];
                rng.GetBytes(bytes);
                return Convert.ToBase64String(bytes);
            }
        }

        private static string GetUserAgent()
        {
            try
            {
                var httpContext = _httpContextAccessor?.HttpContext;
                return httpContext?.Request.Headers["User-Agent"].ToString() ?? "Unknown";
            }
            catch
            {
                return "Unknown";
            }
        }

        private static string GetClientIpAddress()
        {
            try
            {
                var httpContext = _httpContextAccessor?.HttpContext;
                if (httpContext == null) return "127.0.0.1";

                // Check for forwarded IP first (if behind proxy)
                var forwardedFor = httpContext.Request.Headers["X-Forwarded-For"].FirstOrDefault();
                if (!string.IsNullOrEmpty(forwardedFor))
                {
                    return forwardedFor.Split(',')[0].Trim();
                }

                return httpContext.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1";
            }
            catch
            {
                return "127.0.0.1";
            }
        }

        private static string MaskUsername(string username)
        {
            if (string.IsNullOrEmpty(username) || username.Length < 3)
                return "***";

            return $"{username[0]}***{username[^1]}";
        }

        #endregion
    }
}