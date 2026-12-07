using Asp.Versioning;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyDeals.API.Models.Documents;
using PropertyDeals.Application.Documents;
using PropertyDeals.Application.Documents.Commands.CompleteDocumentUpload;
using PropertyDeals.Application.Documents.Commands.DeleteDocument;
using PropertyDeals.Application.Documents.Commands.RequestDocumentUpload;
using PropertyDeals.Application.Documents.Queries.GetDealDocuments;
using PropertyDeals.Application.Documents.Queries.GetDocumentDownloadUrl;

namespace PropertyDeals.API.Controllers;

[ApiController]
[ApiVersion(1)]
[Route("api/v{version:apiVersion}/deals/{dealId:int}/documents")]
[Authorize]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
public sealed class DocumentsController(ISender sender) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<DocumentUploadDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DocumentUploadDto>> RequestUpload(
        int dealId,
        RequestDocumentUploadRequestModel request,
        CancellationToken cancellationToken)
    {
        var upload = await sender.Send(new RequestDocumentUploadCommand(dealId, request.FileName), cancellationToken);
        var version = HttpContext.RequestedApiVersion!.ToString();

        return CreatedAtAction(nameof(GetDownloadUrl), new { dealId, documentId = upload.DocumentId, version }, upload);
    }

    [HttpPost("{documentId:int}/complete")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CompleteUpload(int dealId, int documentId, CancellationToken cancellationToken)
    {
        await sender.Send(new CompleteDocumentUploadCommand(dealId, documentId), cancellationToken);

        return NoContent();
    }

    [HttpGet]
    [ProducesResponseType<IReadOnlyList<DocumentDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<DocumentDto>>> GetDocuments(int dealId, CancellationToken cancellationToken) =>
        Ok(await sender.Send(new GetDealDocumentsQuery(dealId), cancellationToken));

    [HttpGet("{documentId:int}")]
    [ProducesResponseType<DocumentDownloadDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DocumentDownloadDto>> GetDownloadUrl(int dealId, int documentId, CancellationToken cancellationToken) =>
        Ok(await sender.Send(new GetDocumentDownloadUrlQuery(dealId, documentId), cancellationToken));

    [HttpDelete("{documentId:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Delete(int dealId, int documentId, CancellationToken cancellationToken)
    {
        await sender.Send(new DeleteDocumentCommand(dealId, documentId), cancellationToken);

        return NoContent();
    }
}
