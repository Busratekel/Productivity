using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProductivityAPI.Data;

namespace ProductivityAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class AuthController : ControllerBase
    {
        private readonly ProductivityDbContext _context;

        public AuthController(ProductivityDbContext context)
        {
            _context = context;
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

            return Ok(new { username = admin.Username, id = admin.Id });
        }
    }

    public class LoginRequest
    {
        public string? Username { get; set; }
        public string? Password { get; set; }
    }
}
