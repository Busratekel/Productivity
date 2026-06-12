using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProductivityAPI.Data;

namespace ProductivityAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class AuthController : ControllerBase
    {
        private const string DefaultBootstrapPassword = "admin123";
        private readonly ProductivityDbContext _context;
        private readonly IWebHostEnvironment _environment;

        public AuthController(ProductivityDbContext context, IWebHostEnvironment environment)
        {
            _context = context;
            _environment = environment;
        }

        [HttpPost("login")]
        public async Task<IActionResult> Login([FromBody] LoginRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password))
            {
                return Unauthorized("Kullanıcı adı veya şifre hatalı.");
            }

            var username = request.Username.Trim();
            var admin = await _context.AdminUsers
                .FirstOrDefaultAsync(u => u.IsActive && u.Username == username && u.Password == request.Password);

            if (admin == null)
            {
                return Unauthorized("Kullanıcı adı veya şifre hatalı.");
            }

            if (!_environment.IsDevelopment()
                && string.Equals(admin.Password, DefaultBootstrapPassword, StringComparison.Ordinal))
            {
                return Unauthorized("Varsayılan şifre kullanılamaz. Panelden şifrenizi güncelleyin.");
            }

            return Ok(new { username = admin.Username, id = admin.Id });
        }
    }

    public class LoginRequest
    {
        public string? Username { get; set; }
        public string? Password { get; set; }
    }
}
