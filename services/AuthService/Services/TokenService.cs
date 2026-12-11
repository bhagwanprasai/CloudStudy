using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using AuthService.Data;
using AuthService.DTOs;
using AuthService.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace AuthService.Services;

public class TokenService
{
    private readonly AppDbContext _db;
    private readonly IConfiguration _config;
    private readonly TimeProvider _time;

    public TokenService(AppDbContext db, IConfiguration config, TimeProvider time)
    {
        _db = db;
        _config = config;
        _time = time;
    }

    private DateTimeOffset Now => _time.GetUtcNow();

    /// <summary>Issues a new access token + refresh token pair and saves the refresh token.</summary>
    public async Task<AuthResponseDto> IssueAsync(AppUser user)
    {
        var (accessToken, accessExpires) = CreateAccessToken(user);
        var (rawRefresh, refresh) = CreateRefreshToken(user.Id);

        _db.RefreshTokens.Add(refresh);
        await _db.SaveChangesAsync();

        return new AuthResponseDto(accessToken, accessExpires, rawRefresh, refresh.ExpiresAt, ToUserDto(user));
    }

    /// <summary>
    /// Rotates a refresh token. Returns null when the token is unknown, expired or revoked.
    /// Presenting an already-rotated token is treated as theft and revokes every token of that user.
    /// </summary>
    public async Task<AuthResponseDto?> RefreshAsync(string rawToken)
    {
        var existing = await _db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == Hash(rawToken));
        if (existing is null) return null;

        if (existing.ReplacedByTokenId is not null)
        {
            await RevokeAllAsync(existing.UserId);
            return null;
        }

        if (!existing.IsActive(Now)) return null;

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == existing.UserId);
        if (user is null) return null;

        var (accessToken, accessExpires) = CreateAccessToken(user);
        var (rawRefresh, replacement) = CreateRefreshToken(user.Id);

        existing.RevokedAt = Now;
        existing.ReplacedByTokenId = replacement.Id;
        _db.RefreshTokens.Add(replacement);
        await _db.SaveChangesAsync();

        return new AuthResponseDto(accessToken, accessExpires, rawRefresh, replacement.ExpiresAt, ToUserDto(user));
    }

    public async Task RevokeAsync(string rawToken)
    {
        var token = await _db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == Hash(rawToken));
        if (token is null || token.RevokedAt is not null) return;

        token.RevokedAt = Now;
        await _db.SaveChangesAsync();
    }

    public async Task RevokeAllAsync(string userId)
    {
        await _db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, Now));
    }

    public static UserDto ToUserDto(AppUser user) => new(user.Id, user.Email!, user.DisplayName, user.CreatedAt);

    private (string Token, DateTimeOffset ExpiresAt) CreateAccessToken(AppUser user)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id),
            new(JwtRegisteredClaimNames.Email, user.Email!),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
        };
        if (!string.IsNullOrEmpty(user.DisplayName))
            claims.Add(new Claim(JwtRegisteredClaimNames.Name, user.DisplayName));

        var expires = Now.AddMinutes(_config.GetValue("Jwt:AccessTokenMinutes", 60));
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_config["Jwt:Key"]!));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: _config["Jwt:Issuer"],
            audience: _config["Jwt:Audience"],
            claims: claims,
            expires: expires.UtcDateTime,
            signingCredentials: creds
        );

        return (new JwtSecurityTokenHandler().WriteToken(token), expires);
    }

    private (string Raw, RefreshToken Entity) CreateRefreshToken(string userId)
    {
        var raw = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
        var entity = new RefreshToken
        {
            UserId = userId,
            TokenHash = Hash(raw),
            CreatedAt = Now,
            ExpiresAt = Now.AddDays(_config.GetValue("Jwt:RefreshTokenDays", 14))
        };
        return (raw, entity);
    }

    private static string Hash(string raw) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
}
