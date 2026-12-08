using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ProductionControl.Domain.Auth;
using ProductionControl.Persistence.Services.AuthService;

namespace ProductionControl.WebAPI.Controllers;

[ApiController]
[Route("api/auth")]
[EnableRateLimiting("authentication")]
public class AuthController : ApiControllerBase
{
    private readonly IAuthService _service;

    public AuthController(IAuthService service) => _service = service;

    [AllowAnonymous]
    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        try
        {
            return ApiOk(await _service.LoginAsync(request), "Login successful");
        }
        catch (UnauthorizedAccessException ex)
        {
            return ApiUnauthorized(ex.Message);
        }
        catch (Exception ex)
        {
            return ApiBadRequest(ex);
        }
    }

    [AllowAnonymous]
    [HttpPost("refresh")]
    public async Task<IActionResult> Refresh([FromBody] RefreshTokenRequest request)
    {
        try
        {
            return ApiOk(await _service.RefreshAsync(request.RefreshToken), "Token refreshed");
        }
        catch (UnauthorizedAccessException ex)
        {
            return ApiUnauthorized(ex.Message);
        }
        catch (Exception ex)
        {
            return ApiBadRequest(ex);
        }
    }
}
