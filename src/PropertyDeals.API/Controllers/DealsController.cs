using Asp.Versioning;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyDeals.API.Authorization;
using PropertyDeals.API.Idempotency;
using PropertyDeals.API.Models;
using PropertyDeals.API.Models.Deals;
using PropertyDeals.Application.Common.Paging;
using PropertyDeals.Application.Deals;
using PropertyDeals.Application.Deals.Commands.AddParticipant;
using PropertyDeals.Application.Deals.Commands.ChangeDealStatus;
using PropertyDeals.Application.Deals.Commands.CreateDeal;
using PropertyDeals.Application.Deals.Commands.RemoveParticipant;
using PropertyDeals.Application.Deals.Queries.GetDealActivity;
using PropertyDeals.Application.Deals.Queries.GetDealById;
using PropertyDeals.Application.Deals.Queries.GetDeals;

namespace PropertyDeals.API.Controllers;

[ApiController]
[ApiVersion(1)]
[Route("api/v{version:apiVersion}/[controller]")]
[Authorize]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
public sealed class DealsController(ISender sender) : ControllerBase
{
    [HttpGet("{id:int}")]
    [ProducesResponseType<DealDetailsDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DealDetailsDto>> GetDealById(int id, CancellationToken cancellationToken) =>
        Ok(await sender.Send(new GetDealByIdQuery(id), cancellationToken));

    [HttpGet]
    [ProducesResponseType<PagedResult<DealSummaryDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResult<DealSummaryDto>>> GetDeals(
        [FromQuery] GetDealsQuery query,
        CancellationToken cancellationToken) =>
        Ok(await sender.Send(query, cancellationToken));

    [HttpGet("{id:int}/activity")]
    [ProducesResponseType<PagedResult<DealActivityDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PagedResult<DealActivityDto>>> GetDealActivity(
        int id,
        int page = 1,
        int pageSize = PagingExtensions.DefaultPageSize,
        CancellationToken cancellationToken = default) =>
        Ok(await sender.Send(new GetDealActivityQuery(id, page, pageSize), cancellationToken));

    [HttpPost]
    [Authorize(Policy = Policies.CanCreateDeal)]
    [ProducesResponseType<CreatedResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    [ServiceFilter<IdempotencyFilter>]
    public async Task<IActionResult> CreateDeal(CreateDealCommand command, CancellationToken cancellationToken)
    {
        var id = await sender.Send(command, cancellationToken);
        var version = HttpContext.RequestedApiVersion!.ToString();

        return CreatedAtAction(nameof(GetDealById), new { id, version }, new CreatedResponse(id));
    }

    [HttpPatch("{id:int}/status")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ChangeDealStatus(
        int id,
        ChangeDealStatusRequestModel request,
        CancellationToken cancellationToken)
    {
        await sender.Send(new ChangeDealStatusCommand(id, request.Status, request.ClosingDate), cancellationToken);

        return NoContent();
    }


    [HttpPost("{id:int}/participants")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> AddParticipantToDeal(
        int id,
        AddParticipantRequestModel request,
        CancellationToken cancellationToken)
    {
        await sender.Send(new AddParticipantCommand(id, request.UserId, request.Role), cancellationToken);

        return NoContent();
    }

    [HttpDelete("{id:int}/participants/{userId:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RemoveParticipantFromDeal(
        int id,
        int userId,
        CancellationToken cancellationToken)
    {
        await sender.Send(new RemoveParticipantCommand(id, userId), cancellationToken);

        return NoContent();
    }
}
