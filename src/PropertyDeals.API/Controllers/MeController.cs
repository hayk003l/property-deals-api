using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyDeals.Application.Abstractions;

namespace PropertyDeals.API.Controllers;

[ApiController]
[ApiVersion(1)]
[Route("api/v{version:apiVersion}/[controller]")]
[Authorize]
public sealed class MeController(ICurrentUser currentUser) : ControllerBase
{
    [HttpGet]
    public IActionResult Get() => Ok(new { currentUser.UserId, currentUser.Role });
}
