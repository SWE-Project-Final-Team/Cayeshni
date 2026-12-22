using Microsoft.AspNetCore.Mvc;
using Cayeshni.Application.Features.Auth;
using Cayeshni.Application.Common.Exceptions;
using Cayeshni.API.Services;
using Cayeshni.API.Extensions;
using Microsoft.AspNetCore.Authorization;
using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.RateLimiting;

namespace Cayeshni.API.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly AuthService _authService;
    private readonly CookieService _cookieService;
    private readonly AccountLimits _accountLimits;

    public AuthController(AuthService authService, CookieService cookieService, AccountLimits accountLimits)
    {
        _authService = authService;
        _cookieService = cookieService;
        _accountLimits = accountLimits;
    }

    [AllowAnonymous]
    [EnableRateLimiting(RateLimits.Register)]
    [HttpPost("register")]
    public async Task<ActionResult<AuthResponseDto>> Register(RegisterDto registerDto)
    {
        return Ok(CreateAuthResponse(await _authService.RegisterAsync(registerDto)));
    }

    [AllowAnonymous]
    [EnableRateLimiting(RateLimits.SignIn)]
    [HttpPost("login")]
    public async Task<ActionResult<AuthResponseDto>> Login(LoginDto loginDto)
    {
        _accountLimits.CountSignIn(loginDto.Email);
        var tokens = await _authService.LoginAsync(loginDto);
        _accountLimits.ClearSignIn(loginDto.Email);
        return Ok(CreateAuthResponse(tokens));
    }

    [AllowAnonymous]
    [HttpPost("refresh")]
    public async Task<ActionResult<AuthResponseDto>> Refresh()
    {
        var refreshToken = _cookieService.GetRefreshToken(Request)
            ?? throw new UnauthorizedException("Refresh token is missing.");

        return Ok(CreateAuthResponse(await _authService.RefreshTokenAsync(refreshToken)));
    }

    [AllowAnonymous] // also works after the access token has ended
    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        if (_cookieService.GetRefreshToken(Request) is { } refreshToken)
            await _authService.LogoutAsync(refreshToken);

        _cookieService.ClearRefreshToken(Response);
        return NoContent();
    }

    [Authorize]
    [HttpPost("logout-all")]
    public async Task<IActionResult> LogoutAll()
    {
        await _authService.LogoutAllAsync(User.GetUserId());
        _cookieService.ClearRefreshToken(Response);
        return NoContent();
    }

    [Authorize]
    [EnableRateLimiting(RateLimits.SignIn)]
    [HttpPost("change-password")]
    public async Task<IActionResult> ChangePassword(ChangePasswordDto dto)
    {
        var userId = User.GetUserId();
        await _authService.ChangePasswordAsync(userId, dto, _cookieService.GetRefreshToken(Request));
        return NoContent();
    }

    [AllowAnonymous]
    [EnableRateLimiting(RateLimits.Email)]
    [HttpPost("forgot-password")]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordDto dto)
    {
        _accountLimits.CountEmail(dto.Email);
        await _authService.ForgotPasswordAsync(dto.Email);
        return Ok(new { message = "If that email exists, a reset link has been sent." });
    }

    [AllowAnonymous]
    [EnableRateLimiting(RateLimits.SignIn)]
    [HttpPost("reset-password")]
    public async Task<IActionResult> ResetPassword(ResetPasswordDto dto)
    {
        await _authService.ResetPasswordAsync(dto);
        return NoContent();
    }

    [AllowAnonymous]
    [EnableRateLimiting(RateLimits.SignIn)]
    [HttpPost("confirm-email")]
    public async Task<IActionResult> ConfirmEmail(ConfirmEmailDto dto)
    {
        await _authService.ConfirmEmailAsync(dto);
        return NoContent();
    }

    [AllowAnonymous]
    [EnableRateLimiting(RateLimits.Email)]
    [HttpPost("resend-confirmation")]
    public async Task<IActionResult> ResendConfirmation(ResendConfirmationDto dto)
    {
        _accountLimits.CountEmail(dto.Email);
        await _authService.ResendConfirmationAsync(dto.Email);
        return Ok(new { message = "If that email is registered and unconfirmed, a new link has been sent." });
    }

    private AuthResponseDto CreateAuthResponse(TokenPairDto tokens)
    {
        _cookieService.SetRefreshToken(Response, tokens.RefreshToken);
        return new AuthResponseDto(
            tokens.AccessToken,
            EmailConfirmed: ParseEmailConfirmed(tokens.AccessToken)
        );
    }

    private static bool ParseEmailConfirmed(string accessToken)
    {
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(accessToken);
        var claim = jwt.Claims.FirstOrDefault(c => c.Type == "email_confirmed");
        return claim?.Value == "true";
    }
}

