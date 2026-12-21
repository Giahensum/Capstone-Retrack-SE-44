using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using Retrack.API.Models;

namespace Retrack.API.Services
{
    /// <summary>Tạo access token. Một nơi duy nhất để đăng nhập và làm mới phiên cùng dùng chung cách ký/thời hạn.</summary>
    public static class JwtTokenFactory
    {
        /// <summary>Nhân viên kho/tài xế dùng app di động (không có cookie) nên giữ token dài hạn như trước.</summary>
        public static bool IsMobileStaff(string role) => role is "DEPOT_EMPLOYEE" or "DRIVER";

        public static TimeSpan AccessLifetime(IConfiguration config, string role)
        {
            if (IsMobileStaff(role)) return TimeSpan.FromDays(7);
            return TimeSpan.FromMinutes(int.TryParse(config["Jwt:AccessMinutes"], out var m) && m is >= 1 and <= 1440 ? m : 15);
        }

        public static string Create(IConfiguration config, User user)
        {
            var jwtKey = config["Jwt:Key"] ?? throw new InvalidOperationException("JWT Key chưa được cấu hình.");
            var creds = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)), SecurityAlgorithms.HmacSha256);
            var claims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new Claim(ClaimTypes.Email, user.Email),
                new Claim(ClaimTypes.Role, user.Role),
                new Claim(ClaimTypes.Name, user.FullName)
            };
            var token = new JwtSecurityToken(config["Jwt:Issuer"], config["Jwt:Audience"], claims,
                expires: DateTime.UtcNow.Add(AccessLifetime(config, user.Role)), signingCredentials: creds);
            return new JwtSecurityTokenHandler().WriteToken(token);
        }
    }
}
