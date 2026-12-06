using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using ChangeRequests.Api.Infrastructure;
using ChangeRequests.Api.Models;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using NpgsqlTypes;

namespace ChangeRequests.Api.Security;

public sealed class AuthService
{
    private readonly Db _db;
    private readonly IConfiguration _configuration;

    public AuthService(Db db, IConfiguration configuration)
    {
        _db = db;
        _configuration = configuration;
    }

    public async Task<LoginResponse> LoginAsync(LoginRequest request)
    {
        var login = (request.Login ?? "").Trim();
        var password = request.Password ?? "";
        if (login.Length == 0 || password.Length == 0)
        {
            throw new AppException(400, "Введите логин и пароль.");
        }

        await using var connection = await _db.OpenAsync();
        const string sql = """
            SELECT u.id, u.password_hash, u.last_name, u.first_name, u.is_active, r.code, r.name
            FROM users u
            JOIN roles r ON r.id = u.role_id
            WHERE u.login = @login
            """;

        int userId;
        string hash;
        string fullName;
        bool active;
        string role;
        string roleName;

        await using (var command = new NpgsqlCommand(sql, connection))
        {
            command.Parameters.Add("login", NpgsqlDbType.Text).Value = login;
            await using var reader = await command.ExecuteReaderAsync();
            if (!await reader.ReadAsync())
            {
                userId = 0;
                hash = "";
                fullName = "";
                active = false;
                role = "";
                roleName = "";
            }
            else
            {
                userId = reader.GetInt32(0);
                hash = reader.GetString(1);
                fullName = reader.GetString(2) + " " + reader.GetString(3);
                active = reader.GetBoolean(4);
                role = reader.GetString(5);
                roleName = reader.GetString(6);
            }
        }

        if (userId == 0)
        {
            await Audit.WriteAsync(connection, null, "login_failed", "user", null, "Неизвестный логин: " + login);
            throw new AppException(401, "Неверный логин или пароль.");
        }

        var passwordMatches = false;
        try
        {
            passwordMatches = BCrypt.Net.BCrypt.Verify(password, hash);
        }
        catch (Exception)
        {
            passwordMatches = false;
        }

        if (!passwordMatches)
        {
            await Audit.WriteAsync(connection, userId, "login_failed", "user", userId, "Неверный пароль.");
            throw new AppException(401, "Неверный логин или пароль.");
        }

        if (!active)
        {
            await Audit.WriteAsync(connection, userId, "login_blocked", "user", userId, "Учётная запись отключена.");
            throw new AppException(403, "Учётная запись отключена.");
        }

        await Audit.WriteAsync(connection, userId, "login", "user", userId, fullName);
        return new LoginResponse
        {
            Token = CreateToken(userId, role, fullName),
            UserId = userId,
            FullName = fullName,
            Role = role,
            RoleName = roleName
        };
    }

    private string CreateToken(int userId, string role, string fullName)
    {
        var keyText = _configuration["Jwt:Key"] ?? throw new InvalidOperationException("Не задан ключ JWT.");
        var hours = int.TryParse(_configuration["Jwt:Hours"], out var parsed) ? parsed : 12;
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId.ToString()),
            new(ClaimTypes.Role, role),
            new(ClaimTypes.Name, fullName)
        };
        var token = new JwtSecurityToken(
            issuer: _configuration["Jwt:Issuer"],
            audience: _configuration["Jwt:Audience"],
            claims: claims,
            expires: DateTime.UtcNow.AddHours(hours),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(keyText)),
                SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
