using System.ComponentModel.DataAnnotations;

namespace AuthService.DTOs;

public record RegisterDto(
    [Required, EmailAddress] string Email,
    [Required] string Password,
    [StringLength(100)] string? DisplayName);

public record LoginDto([Required, EmailAddress] string Email, [Required] string Password);

public record RefreshDto([Required] string RefreshToken);

public record UpdateProfileDto([StringLength(100)] string? DisplayName);

public record ChangePasswordDto([Required] string CurrentPassword, [Required] string NewPassword);

public record AuthResponseDto(
    string Token,
    DateTimeOffset ExpiresAt,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAt,
    UserDto User);

public record UserDto(string Id, string Email, string? DisplayName, DateTime CreatedAt);