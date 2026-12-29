using System.Text.Json;
using ContentCms.API.Controllers;
using ContentCms.API.DTOs;
using ContentCms.API.Models;
using ContentCms.API.Services;
using ContentCms.API.Services.Plugins;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ContentCms.API.Tests
{
    /// <summary>Creating users through the API is an admin operation and must not leak the password.</summary>
    public sealed class UserControllerTests : IDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly ContentCmsDbContext _db;
        private readonly UserController _controller;

        public UserControllerTests()
        {
            _connection = new SqliteConnection("DataSource=:memory:");
            _connection.Open();
            _db = new ContentCmsDbContext(new DbContextOptionsBuilder<ContentCmsDbContext>().UseSqlite(_connection).Options);
            _db.Database.EnsureCreated();

            // Far-away ids: login sessions are static and shared with other test classes.
            _db.Users.Add(new UserModel { Id = 9001, Username = "admin", Email = "admin@example.com", Password = "x", Role = UserRole.Admin });
            _db.Users.Add(new UserModel { Id = 9002, Username = "bob", Email = "bob@example.com", Password = "x" });
            _db.SaveChanges();

            var auth = new AuthService(_db, NullLogger<AuthService>.Instance, new PluginTokenService());
            _controller = new UserController(new UsersService(_db), auth)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
            };
            LogIn = login => _controller.Request.Headers.Authorization = $"Bearer {auth.Authenticate(login, "x")}";
        }

        private Action<string> LogIn { get; }

        public void Dispose()
        {
            _db.Dispose();
            _connection.Dispose();
        }

        private Task<IActionResult> CreateAdmin() => _controller.CreateUser(new CreateUserDto
        {
            Username = "eve", Email = "eve@example.com", Password = "top-secret", Role = UserRole.Admin
        });

        [Fact]
        public async Task CreateUser_Anonymous_IsUnauthorized()
        {
            Assert.IsType<UnauthorizedObjectResult>(await CreateAdmin());
            Assert.Equal(2, _db.Users.Count());
        }

        [Fact]
        public async Task CreateUser_NonAdmin_IsForbidden()
        {
            LogIn("bob");

            Assert.IsType<ForbidResult>(await CreateAdmin());
            Assert.Equal(2, _db.Users.Count());
        }

        [Fact]
        public async Task CreateUser_Admin_CreatesUserWithoutReturningPassword()
        {
            LogIn("admin");

            var result = Assert.IsType<CreatedAtActionResult>(await CreateAdmin());

            Assert.Equal(3, _db.Users.Count());
            var json = JsonSerializer.Serialize(result.Value);
            Assert.Contains("eve", json);
            Assert.DoesNotContain("top-secret", json);
        }
    }
}
