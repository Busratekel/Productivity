using Microsoft.AspNetCore.Mvc;

namespace ProductivityAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class AuthController : ControllerBase
    {
        [HttpPost("login")]
        public IActionResult Login([FromBody] LoginRequest request)
        {
            // Basit bir doğrulama örneği
            if (request.Username == "admin" && request.Password == "admin123")
            {
                return Ok(new { Username = request.Username, Token = "fake-jwt-token" });
            }

            return Unauthorized("Kullanıcı adı veya şifre hatalı.");
        }
    }

    public class LoginRequest
    {
        public string ?Username { get; set; }
        public string ?Password { get; set; }
    }
}