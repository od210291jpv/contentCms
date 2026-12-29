using ContentCms.API.Models;
using ContentCms.API.Services.Plugins;
using Microsoft.EntityFrameworkCore;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace ContentCms.API.Services
{
    public class AuthService : IAuthService
    {
        private readonly ContentCmsDbContext _context;
        private readonly ILogger<AuthService> _logger;
        private readonly IPluginTokenService _pluginTokens;
        private static readonly ConcurrentDictionary<int, string> _activeSessions = new();

        public AuthService(ContentCmsDbContext context, ILogger<AuthService> logger, IPluginTokenService pluginTokens)
        {
            _context = context;
            _logger = logger;
            _pluginTokens = pluginTokens;
        }

        public string Authenticate(string login, string password)
        {
            // Find user by login (username or email)
            var user = _context.Users
                .FirstOrDefault(u => u.Username == login || u.Email == login);

            if (user is not { IsActive: true, IsDeleted: false } || !PasswordMatches(user.Password, password))
            {
                _logger.LogWarning("Authentication failed for login: {Login}", login);
                throw new UnauthorizedAccessException("Invalid username or password.");
            }

            // Generate base64 auth token containing user ID and role
            var tokenData = $"{user.Id}:{user.Role}";
            var tokenBytes = System.Text.Encoding.UTF8.GetBytes(tokenData);
            var authToken = Convert.ToBase64String(tokenBytes);

            // Store session
            _activeSessions[user.Id] = authToken;

            _logger.LogInformation("User {UserId} ({Username}) authenticated successfully", user.Id, user.Username);
            
            return authToken;
        }

        // Passwords are currently stored as plain text.
        // TODO: Implement proper password hashing (e.g., BCrypt)
        private static bool PasswordMatches(string? stored, string? supplied)
        {
            if (string.IsNullOrEmpty(stored) || string.IsNullOrEmpty(supplied))
                return false;

            return CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(stored),
                Encoding.UTF8.GetBytes(supplied));
        }

        public void Logout(int userId)
        {
            if (_activeSessions.TryRemove(userId, out _))
            {
                _logger.LogInformation("User {UserId} logged out", userId);
            }
        }

        public UserModel? GetUserById(int userId)
        {
            return _context.Users.FindAsync(userId).Result;
        }

        public bool IsAdmin(int userId)
        {
            var user = _context.Users.Find(userId);
            return user?.Role == UserRole.Admin;
        }

        /// <summary>
        /// Validates the base64 auth token and returns the user ID if valid
        /// </summary>
        public int? ValidateToken(string authToken)
        {
            if (string.IsNullOrEmpty(authToken))
                return null;

            // Short-lived scoped tokens issued to plugins act as the user they were issued for.
            var pluginToken = _pluginTokens.Validate(authToken);
            if (pluginToken != null)
            {
                var tokenUser = _context.Users.Find(pluginToken.UserId);
                return tokenUser is { IsActive: true, IsDeleted: false } ? pluginToken.UserId : null;
            }

            try
            {
                var decodedBytes = Convert.FromBase64String(authToken);
                var decodedString = System.Text.Encoding.UTF8.GetString(decodedBytes);
                var parts = decodedString.Split(':');
                
                if (parts.Length != 2)
                    return null;

                if (!int.TryParse(parts[0], out int userId))
                    return null;

                // Check if user has an active session
                if (!_activeSessions.ContainsKey(userId))
                    return null;

                // Deactivating or deleting a user also cuts off sessions opened before that
                return _context.Users.Find(userId) is { IsActive: true, IsDeleted: false } ? userId : null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Gets the role of the authenticated user
        /// </summary>
        public UserRole? GetUserRole(int userId)
        {
            var user = _context.Users.Find(userId);
            return user?.Role;
        }
    }
}
