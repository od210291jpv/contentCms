using ContentCms.API.Models;
using ContentCms.API.Services;
using ContentCms.API.Services.Plugins;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ContentCms.API.Tests
{
    public sealed class AuthServiceTests : IDisposable
    {
        private const string Password = "S3cret-pass";

        private readonly SqliteConnection _connection;
        private readonly ContentCmsDbContext _db;
        private readonly AuthService _auth;
        private readonly UserModel _user;

        public AuthServiceTests()
        {
            _connection = new SqliteConnection("DataSource=:memory:");
            _connection.Open();
            _db = new ContentCmsDbContext(new DbContextOptionsBuilder<ContentCmsDbContext>().UseSqlite(_connection).Options);
            _db.Database.EnsureCreated();

            _user = new UserModel { Username = "alice", Email = "alice@example.com", Password = Password };
            _db.Users.Add(_user);
            _db.SaveChanges();

            _auth = new AuthService(_db, NullLogger<AuthService>.Instance, new PluginTokenService());
            _auth.Logout(_user.Id); // sessions are static, start clean
        }

        public void Dispose()
        {
            _auth.Logout(_user.Id);
            _db.Dispose();
            _connection.Dispose();
        }

        [Theory]
        [InlineData("alice")]
        [InlineData("alice@example.com")]
        public void Authenticate_CorrectPassword_ReturnsValidToken(string login)
        {
            var token = _auth.Authenticate(login, Password);

            Assert.Equal(_user.Id, _auth.ValidateToken(token));
        }

        [Theory]
        [InlineData("wrong")]
        [InlineData("s3cret-pass")]
        [InlineData("S3cret-pass ")]
        [InlineData("")]
        [InlineData(null)]
        public void Authenticate_WrongPassword_ThrowsAndCreatesNoSession(string? password)
        {
            Assert.Throws<UnauthorizedAccessException>(() => _auth.Authenticate("alice", password!));

            var token = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{_user.Id}:{_user.Role}"));
            Assert.Null(_auth.ValidateToken(token));
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, true)]
        public void DeactivatedOrDeletedUser_CannotLogIn_AndLosesExistingSession(bool isActive, bool isDeleted)
        {
            var token = _auth.Authenticate("alice", Password);

            _user.IsActive = isActive;
            _user.IsDeleted = isDeleted;
            _db.SaveChanges();

            Assert.Null(_auth.ValidateToken(token));
            Assert.Throws<UnauthorizedAccessException>(() => _auth.Authenticate("alice", Password));
        }

        [Fact]
        public void Authenticate_UnknownUser_Throws()
        {
            Assert.Throws<UnauthorizedAccessException>(() => _auth.Authenticate("nobody", Password));
        }
    }
}
