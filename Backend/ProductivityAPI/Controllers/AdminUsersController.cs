using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ProductivityAPI.Data;
using ProductivityAPI.Models;

namespace ProductivityAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class AdminUsersController : ControllerBase
    {
        private readonly ProductivityDbContext _context;

        public AdminUsersController(ProductivityDbContext context)
        {
            _context = context;
        }

        [HttpGet]
        public async Task<ActionResult<IEnumerable<AdminUserDto>>> GetAdminUsers()
        {
            var users = await _context.AdminUsers
                .OrderBy(u => u.Username)
                .Select(u => new AdminUserDto
                {
                    Id = u.Id,
                    Username = u.Username,
                    IsActive = u.IsActive,
                    CreatedAt = u.CreatedAt,
                    UpdatedAt = u.UpdatedAt
                })
                .ToListAsync();

            return users;
        }

        [HttpPost]
        public async Task<ActionResult<AdminUserDto>> CreateAdminUser([FromBody] CreateAdminUserRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password))
            {
                return BadRequest("Kullanıcı adı ve şifre zorunludur.");
            }

            var username = request.Username.Trim();
            if (await _context.AdminUsers.AnyAsync(u => u.Username == username))
            {
                return BadRequest("Bu kullanıcı adı zaten kayıtlı.");
            }

            var user = new AdminUser
            {
                Username = username,
                Password = request.Password,
                IsActive = request.IsActive ?? true,
                CreatedAt = DateTime.Now
            };

            _context.AdminUsers.Add(user);
            await _context.SaveChangesAsync();

            return CreatedAtAction(nameof(GetAdminUsers), new AdminUserDto
            {
                Id = user.Id,
                Username = user.Username,
                IsActive = user.IsActive,
                CreatedAt = user.CreatedAt
            });
        }

        [HttpPut("{id}")]
        public async Task<IActionResult> UpdateAdminUser(int id, [FromBody] UpdateAdminUserRequest request)
        {
            var user = await _context.AdminUsers.FindAsync(id);
            if (user == null)
            {
                return NotFound();
            }

            if (!string.IsNullOrWhiteSpace(request.Username))
            {
                var username = request.Username.Trim();
                if (await _context.AdminUsers.AnyAsync(u => u.Id != id && u.Username == username))
                {
                    return BadRequest("Bu kullanıcı adı zaten kayıtlı.");
                }

                user.Username = username;
            }

            if (!string.IsNullOrWhiteSpace(request.Password))
            {
                user.Password = request.Password;
            }

            if (request.IsActive.HasValue)
            {
                user.IsActive = request.IsActive.Value;
            }

            user.UpdatedAt = DateTime.Now;
            await _context.SaveChangesAsync();
            return NoContent();
        }

        [HttpPut("{id}/password")]
        public async Task<IActionResult> ChangePassword(int id, [FromBody] ChangeAdminPasswordRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.NewPassword))
            {
                return BadRequest("Yeni şifre zorunludur.");
            }

            var user = await _context.AdminUsers.FindAsync(id);
            if (user == null)
            {
                return NotFound();
            }

            user.Password = request.NewPassword;
            user.UpdatedAt = DateTime.Now;
            await _context.SaveChangesAsync();
            return NoContent();
        }

        [HttpDelete("{id}")]
        public async Task<IActionResult> DeactivateAdminUser(int id)
        {
            var user = await _context.AdminUsers.FindAsync(id);
            if (user == null)
            {
                return NotFound();
            }

            user.IsActive = false;
            user.UpdatedAt = DateTime.Now;
            await _context.SaveChangesAsync();
            return NoContent();
        }
    }

    public class AdminUserDto
    {
        public int Id { get; set; }
        public string Username { get; set; } = string.Empty;
        public bool IsActive { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
    }

    public class CreateAdminUserRequest
    {
        public string Username { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
        public bool? IsActive { get; set; }
    }

    public class UpdateAdminUserRequest
    {
        public string? Username { get; set; }
        public string? Password { get; set; }
        public bool? IsActive { get; set; }
    }

    public class ChangeAdminPasswordRequest
    {
        public string NewPassword { get; set; } = string.Empty;
    }
}
