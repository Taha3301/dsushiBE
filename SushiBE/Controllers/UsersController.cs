using Microsoft.AspNetCore.Mvc;
using SushiBE.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using System.Threading.Tasks;
using System.Security.Claims;
using System;
using System.Linq;

namespace SushiBE.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class UsersController : ControllerBase
    {
        private readonly SushiDbContext _db;
        public UsersController(SushiDbContext db) { _db = db; }

        // Admin only: list all users
        [HttpGet]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> GetAll()
        {
            var users = await _db.Users.ToListAsync();
            return Ok(users);
        }

        // Get current user
        [HttpGet("me")]
        [Authorize]
        public async Task<IActionResult> Me()
        {
            var id = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (id == null) return Unauthorized();
            var guid = Guid.Parse(id);
            var user = await _db.Users.FindAsync(guid);
            return Ok(user);
        }

        // Public: search users by name (partial, case-insensitive) and return contact info
        // GET /api/users/info?name={name}
        [AllowAnonymous]
        [HttpGet("info")]
        public async Task<IActionResult> GetUserContactByName([FromQuery] string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return BadRequest(new { message = "Name query parameter is required." });

            var pattern = $"%{name.Trim()}%";

            // Search customers (have Address and Phone)
            var customers = await _db.Customers
                .Where(c => EF.Functions.ILike(c.Name, pattern))
                .Select(c => new
                {
                    c.UserId,
                    c.Name,
                    c.Email,
                    Address = c.Address,
                    Phone = c.Phone,
                    Type = "Customer"
                })
                .ToListAsync();

            // Search admins (may only have Email)
            var admins = await _db.Admins
                .Where(a => EF.Functions.ILike(a.Name, pattern))
                .Select(a => new
                {
                    a.UserId,
                    a.Name,
                    a.Email,
                    Address = (string?)null,
                    Phone = (string?)null,
                    Type = "Admin"
                })
                .ToListAsync();

            var results = customers.Cast<object>().Concat(admins.Cast<object>()).ToList();

            if (!results.Any())
                return NotFound(new { message = "No users found with that name." });

            return Ok(results);
        }
    }
}
