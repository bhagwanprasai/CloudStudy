using AuthService.DTOs;
using AuthService.Models;
using AuthService.Services;
using BuildingBlocks.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace AuthService.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private readonly UserManager<AppUser> _userManager;
    private readonly TokenService _tokens;
    private readonly IConfiguration _config;

    public AuthController(UserManager<AppUser> userManager, TokenService tokens, IConfiguration config)
    {
        _userManager = userManager;
        _tokens = tokens;
        _config = config;
    }

    /// <summary>
    /// Issues a session for the seeded local user without credentials. Only responds
    /// when SingleUser:Enabled (single deployment); 404 otherwise. Anyone who can
    /// reach the instance is that user — don't enable this on a public deployment.
    /// </summary>
    [HttpPost("single-user-session")]
    public async Task<ActionResult<AuthResponseDto>> SingleUserSession()
    {
        if (!_config.GetValue<bool>("SingleUser:Enabled"))
            return NotFound();
        var email = _config["SingleUser:Email"] ?? "local@productivity.local";
        var user = await _userManager.FindByEmailAsync(email);
        return user is null ? NotFound() : Ok(await _tokens.IssueAsync(user));
    }

    [HttpPost("register")]
    public async Task<ActionResult<AuthResponseDto>> Register(RegisterDto dto)
    {
        var user = new AppUser
        {
            UserName = dto.Email,
            Email = dto.Email,
            DisplayName = dto.DisplayName?.Trim()
        };

        var result = await _userManager.CreateAsync(user, dto.Password);
        if (!result.Succeeded)
            return IdentityProblem(result);

        return Ok(await _tokens.IssueAsync(user));
    }

    [HttpPost("login")]
    public async Task<ActionResult<AuthResponseDto>> Login(LoginDto dto)
    {
        var user = await _userManager.FindByEmailAsync(dto.Email);
        if (user is null)
            return Unauthorized("Invalid email or password");

        if (await _userManager.IsLockedOutAsync(user))
            return Problem("Account is temporarily locked after too many failed attempts.", statusCode: 423);

        if (!await _userManager.CheckPasswordAsync(user, dto.Password))
        {
            await _userManager.AccessFailedAsync(user);
            return Unauthorized("Invalid email or password");
        }

        await _userManager.ResetAccessFailedCountAsync(user);
        return Ok(await _tokens.IssueAsync(user));
    }

    /// <summary>Exchange a refresh token for a new access + refresh token pair (the old one is revoked).</summary>
    [HttpPost("refresh")]
    public async Task<ActionResult<AuthResponseDto>> Refresh(RefreshDto dto)
        => await _tokens.RefreshAsync(dto.RefreshToken) is { } response
            ? Ok(response)
            : Unauthorized("Invalid or expired refresh token");

    [HttpPost("logout")]
    public async Task<IActionResult> Logout(RefreshDto dto)
    {
        await _tokens.RevokeAsync(dto.RefreshToken);
        return NoContent();
    }

    [Authorize]
    [HttpPost("logout-all")]
    public async Task<IActionResult> LogoutAll()
    {
        await _tokens.RevokeAllAsync(User.GetUserId());
        return NoContent();
    }

    [Authorize]
    [HttpGet("me")]
    public async Task<ActionResult<UserDto>> Me()
        => await _userManager.FindByIdAsync(User.GetUserId()) is { } user
            ? Ok(TokenService.ToUserDto(user))
            : NotFound();

    [Authorize]
    [HttpPut("me")]
    public async Task<ActionResult<UserDto>> UpdateProfile(UpdateProfileDto dto)
    {
        var user = await _userManager.FindByIdAsync(User.GetUserId());
        if (user is null) return NotFound();

        user.DisplayName = string.IsNullOrWhiteSpace(dto.DisplayName) ? null : dto.DisplayName.Trim();
        var result = await _userManager.UpdateAsync(user);
        return result.Succeeded ? Ok(TokenService.ToUserDto(user)) : IdentityProblem(result);
    }

    /// <summary>Changes the password and signs out every other session.</summary>
    [Authorize]
    [HttpPost("change-password")]
    public async Task<IActionResult> ChangePassword(ChangePasswordDto dto)
    {
        var user = await _userManager.FindByIdAsync(User.GetUserId());
        if (user is null) return NotFound();

        var result = await _userManager.ChangePasswordAsync(user, dto.CurrentPassword, dto.NewPassword);
        if (!result.Succeeded) return IdentityProblem(result);

        await _tokens.RevokeAllAsync(user.Id);
        return NoContent();
    }

    private ActionResult IdentityProblem(IdentityResult result)
    {
        foreach (var error in result.Errors)
            ModelState.AddModelError(error.Code, error.Description);
        return ValidationProblem(ModelState);
    }
}