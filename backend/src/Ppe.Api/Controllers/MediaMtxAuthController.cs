using System.Security.Claims;
using System.Text.Json.Serialization;
using System.Web;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Ppe.Api.Security;

namespace Ppe.Api.Controllers;

/// <summary>
/// VAPT F-1 / N-6: MediaMTX calls this for every publish, read and API request
/// (mediamtx.yml: authMethod http). Nothing is allowed anonymously:
///  - publish: only the camera/ingest publisher credential;
///  - read over RTSP: the AI worker reader credential;
///  - read over WebRTC (dashboard): a valid user JWT, sent by the browser as a Bearer header;
///  - api / metrics / pprof / playback: only the backend API credential.
/// </summary>
[ApiController]
[AllowAnonymous]
[ApiExplorerSettings(IgnoreApi = true)]
[Route("internal/mediamtx")]
public sealed class MediaMtxAuthController(
    IConfiguration configuration,
    IOptionsMonitor<JwtBearerOptions> jwtOptions,
    ILogger<MediaMtxAuthController> logger) : ControllerBase
{
    private static readonly JsonWebTokenHandler Handler = new() { MapInboundClaims = true };

    [HttpPost("auth")]
    public async Task<IActionResult> Authenticate([FromBody] MediaMtxAuthRequest request)
    {
        var allowed = request.Action switch
        {
            "publish" => Matches(request, "MediaMtx:PublishUser", "MediaMtx:PublishPassword"),
            "read" => Matches(request, "MediaMtx:ReadUser", "MediaMtx:ReadPassword")
                      || (request.Protocol == "webrtc" && await ValidUserJwtAsync(request)),
            "api" or "metrics" or "pprof" or "playback" => Matches(request, "MediaMtx:ApiUser", "MediaMtx:ApiPassword"),
            _ => false
        };

        if (!allowed)
        {
            logger.LogWarning("mediamtx_auth_denied {Action} {Path} {Protocol} {Ip}",
                request.Action, request.Path, request.Protocol, request.Ip);
            return Unauthorized();
        }

        return Ok();
    }

    private bool Matches(MediaMtxAuthRequest request, string userKey, string passKey)
    {
        var user = configuration[userKey];
        var pass = configuration[passKey];
        if (string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(pass))
            return false;
        // Evaluate both comparisons so timing does not reveal which part was wrong.
        var userOk = SecretPolicy.FixedTimeEquals(request.User, user);
        var passOk = SecretPolicy.FixedTimeEquals(request.Password, pass);
        return userOk & passOk;
    }

    private async Task<bool> ValidUserJwtAsync(MediaMtxAuthRequest request)
    {
        // MediaMTX moves "Authorization: Bearer <jwt>" into the query as jwt=<jwt>.
        var jwt = HttpUtility.ParseQueryString(request.Query ?? "")["jwt"];
        if (string.IsNullOrWhiteSpace(jwt))
            return false;
        var parameters = jwtOptions.Get(JwtBearerDefaults.AuthenticationScheme).TokenValidationParameters;
        var result = await Handler.ValidateTokenAsync(jwt, parameters);
        if (!result.IsValid)
            return false;
        var role = result.ClaimsIdentity.FindFirst(ClaimTypes.Role)?.Value
                   ?? result.ClaimsIdentity.FindFirst("role")?.Value;
        return role is not null && Roles.All.Contains(role);
    }
}

public sealed record MediaMtxAuthRequest(
    [property: JsonPropertyName("user")] string? User,
    [property: JsonPropertyName("password")] string? Password,
    [property: JsonPropertyName("ip")] string? Ip,
    [property: JsonPropertyName("action")] string? Action,
    [property: JsonPropertyName("path")] string? Path,
    [property: JsonPropertyName("protocol")] string? Protocol,
    [property: JsonPropertyName("query")] string? Query);
