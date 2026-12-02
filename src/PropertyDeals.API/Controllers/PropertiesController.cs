using Asp.Versioning;
using MediatR;
using PropertyDeals.API.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyDeals.Application.Common.Paging;
using PropertyDeals.Application.Properties;
using PropertyDeals.Application.Properties.Commands.CreateProperty;
using PropertyDeals.Application.Properties.Queries.GetProperties;
using PropertyDeals.Application.Properties.Queries.GetPropertyById;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.API.Controllers;

[ApiController]
[ApiVersion(1)]
[Route("api/v{version:apiVersion}/[controller]")]
[Authorize]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
public sealed class PropertiesController(ISender sender) : ControllerBase
{
    [HttpGet("{id:int}")]
    [ProducesResponseType<PropertyDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PropertyDto>> GetPropertyById(int id, CancellationToken cancellationToken) =>
        Ok(await sender.Send(new GetPropertyByIdQuery(id), cancellationToken));

    [HttpGet]
    [ProducesResponseType<PagedResult<PropertyDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResult<PropertyDto>>> GetProperties(
        [FromQuery] GetPropertiesQuery query,
        CancellationToken cancellationToken) =>
        Ok(await sender.Send(query, cancellationToken));

    [HttpPost]
    [Authorize(Roles = nameof(RolesEnum.Agent))]
    [ProducesResponseType<CreatedResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> CreateProperty(CreatePropertyCommand command, CancellationToken cancellationToken)
    {
        var id = await sender.Send(command, cancellationToken);
        var version = HttpContext.RequestedApiVersion!.ToString();

        return CreatedAtAction(nameof(GetPropertyById), new { id, version }, new CreatedResponse(id));
    }
}
