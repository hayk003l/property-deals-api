using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PropertyDeals.Application.Common.Exceptions;
using PropertyDeals.Application.Documents;
using PropertyDeals.Application.Documents.Commands.CompleteDocumentUpload;
using PropertyDeals.Application.Documents.Commands.DeleteDocument;
using PropertyDeals.Application.Documents.Commands.RequestDocumentUpload;
using PropertyDeals.Application.Documents.Queries.GetDealDocuments;
using PropertyDeals.Application.Documents.Queries.GetDocumentDownloadUrl;
using PropertyDeals.Domain.Entities;
using PropertyDeals.Domain.Enums;
using PropertyDeals.Domain.Exceptions;
using PropertyDeals.Domain.Exceptions.Deals;
using PropertyDeals.Domain.Exceptions.Documents;
using static PropertyDeals.Application.Tests.Documents.DocumentTestContext;

namespace PropertyDeals.Application.Tests.Documents;

public sealed class DocumentHandlerTests
{
    private readonly DocumentTestContext _ctx = new();

    private Task<DocumentUploadDto> RequestUploadAsync(int userId, int dealId, string fileName = "contract.pdf") =>
        new RequestDocumentUploadHandler(_ctx.NewDbContext(), User(userId), _ctx.Storage, _ctx.Clock)
            .Handle(new RequestDocumentUploadCommand(dealId, fileName), CancellationToken.None);

    private Task CompleteAsync(int userId, int dealId, int documentId) =>
        new CompleteDocumentUploadHandler(_ctx.NewDbContext(), User(userId), _ctx.Storage, _ctx.Clock)
            .Handle(new CompleteDocumentUploadCommand(dealId, documentId), CancellationToken.None);

    private Task<IReadOnlyList<DocumentDto>> ListAsync(int userId, int dealId) =>
        new GetDealDocumentsHandler(_ctx.NewDbContext(), User(userId))
            .Handle(new GetDealDocumentsQuery(dealId), CancellationToken.None);

    private Task<DocumentDownloadDto> DownloadAsync(int userId, int dealId, int documentId) =>
        new GetDocumentDownloadUrlHandler(_ctx.NewDbContext(), User(userId), _ctx.Storage)
            .Handle(new GetDocumentDownloadUrlQuery(dealId, documentId), CancellationToken.None);

    private Task DeleteAsync(int userId, int dealId, int documentId) =>
        new DeleteDocumentHandler(_ctx.NewDbContext(), User(userId), _ctx.Storage, _ctx.Clock, NullLogger<DeleteDocumentHandler>.Instance)
            .Handle(new DeleteDocumentCommand(dealId, documentId), CancellationToken.None);

    [Fact]
    public async Task RequestUpload_ByParticipant_CreatesPendingDocumentAndSignedUrl()
    {
        var dealId = await _ctx.CreateDealAsync();

        var upload = await RequestUploadAsync(BuyerId, dealId, "Offer Letter.PDF");

        var document = await _ctx.ReloadAsync(upload.DocumentId);
        Assert.Equal(DocumentStatusEnum.PendingUpload, document.Status);
        Assert.Equal(BuyerId, document.UploadedBy);
        Assert.Equal("Offer Letter.PDF", document.FileName);
        Assert.Equal("application/pdf", upload.ContentType);
        Assert.Contains(document.S3Key, upload.UploadUrl);
        Assert.Contains("ct=application%2Fpdf", upload.UploadUrl);
        Assert.Equal(Now.AddMinutes(5), upload.ExpiresOnUtc);
    }

    [Theory]
    [InlineData(StrangerId)]
    [InlineData(AdminId)]
    public async Task RequestUpload_ByNonParticipant_ThrowsDealNotFound(int userId)
    {
        var dealId = await _ctx.CreateDealAsync();

        var exception = await Assert.ThrowsAsync<NotFoundException>(() => RequestUploadAsync(userId, dealId));

        Assert.Equal("deal.not_found", exception.Code);
    }

    [Theory]
    [InlineData(DealStatusEnum.Closed)]
    [InlineData(DealStatusEnum.Cancelled)]
    public async Task RequestUpload_OnFinishedDeal_ThrowsNotEditable(DealStatusEnum status)
    {
        var dealId = await _ctx.CreateDealAsync(status);

        await Assert.ThrowsAsync<DealNotEditableException>(() => RequestUploadAsync(ListingAgentId, dealId));
    }

    [Fact]
    public async Task RequestUpload_WithDisallowedType_ThrowsAndStoresNothing()
    {
        var dealId = await _ctx.CreateDealAsync();

        await Assert.ThrowsAsync<DomainValidationException>(() => RequestUploadAsync(BuyerId, dealId, "page.html"));

        Assert.Empty(await _ctx.NewDbContext().Documents.ToListAsync());
    }

    [Fact]
    public async Task Complete_AfterUpload_MarksUploadedAndLogsActivity()
    {
        var dealId = await _ctx.CreateDealAsync();
        var upload = await RequestUploadAsync(BuyerId, dealId);
        var document = await _ctx.ReloadAsync(upload.DocumentId);
        _ctx.Storage.Put(document.S3Key, 48_000, "application/pdf");

        await CompleteAsync(BuyerId, dealId, upload.DocumentId);

        var completed = await _ctx.ReloadAsync(upload.DocumentId);
        Assert.Equal(DocumentStatusEnum.Uploaded, completed.Status);
        Assert.Equal(48_000, completed.SizeBytes);
        Assert.Equal(Now, completed.UploadedOnUtc);
        var log = await _ctx.NewDbContext().ActivityLogs.SingleAsync(a => a.Action == ActivityActionEnum.DocumentUploaded);
        Assert.Equal(dealId, log.DealId);
        Assert.Equal(BuyerId, log.UserId);
    }

    [Fact]
    public async Task Complete_WithoutUploadedFile_ThrowsNotUploaded()
    {
        var dealId = await _ctx.CreateDealAsync();
        var upload = await RequestUploadAsync(BuyerId, dealId);

        var exception = await Assert.ThrowsAsync<ConflictException>(() => CompleteAsync(BuyerId, dealId, upload.DocumentId));

        Assert.Equal("document.not_uploaded", exception.Code);
        Assert.Equal(DocumentStatusEnum.PendingUpload, (await _ctx.ReloadAsync(upload.DocumentId)).Status);
    }

    [Fact]
    public async Task Complete_WithFileOverTheLimit_DeletesTheFileAndKeepsDocumentPending()
    {
        var dealId = await _ctx.CreateDealAsync();
        var upload = await RequestUploadAsync(BuyerId, dealId);
        var key = (await _ctx.ReloadAsync(upload.DocumentId)).S3Key;
        _ctx.Storage.Put(key, Document.MaxSizeBytes + 1, "application/pdf");

        await Assert.ThrowsAsync<InvalidDocumentSizeException>(() => CompleteAsync(BuyerId, dealId, upload.DocumentId));

        Assert.Contains(key, _ctx.Storage.Deleted);
        Assert.False(_ctx.Storage.Contains(key));
        var document = await _ctx.ReloadAsync(upload.DocumentId);
        Assert.Equal(DocumentStatusEnum.PendingUpload, document.Status);
        Assert.Null(document.SizeBytes);
    }

    [Fact]
    public async Task Complete_ByAnotherParticipant_ThrowsForbidden()
    {
        var dealId = await _ctx.CreateDealAsync();
        var upload = await RequestUploadAsync(BuyerId, dealId);

        var exception = await Assert.ThrowsAsync<ForbiddenException>(() => CompleteAsync(ListingAgentId, dealId, upload.DocumentId));

        Assert.Equal("document.forbidden", exception.Code);
    }

    [Fact]
    public async Task Complete_ByStranger_ThrowsDealNotFound()
    {
        var dealId = await _ctx.CreateDealAsync();
        var upload = await RequestUploadAsync(BuyerId, dealId);

        var exception = await Assert.ThrowsAsync<NotFoundException>(() => CompleteAsync(StrangerId, dealId, upload.DocumentId));

        Assert.Equal("deal.not_found", exception.Code);
    }

    [Fact]
    public async Task Complete_WithDocumentOfAnotherDeal_ThrowsDocumentNotFound()
    {
        var dealA = await _ctx.CreateDealAsync();
        var dealB = await _ctx.CreateDealAsync();
        var uploadInB = await RequestUploadAsync(BuyerId, dealB);

        var exception = await Assert.ThrowsAsync<NotFoundException>(() => CompleteAsync(BuyerId, dealA, uploadInB.DocumentId));

        Assert.Equal("document.not_found", exception.Code);
    }

    [Fact]
    public async Task Complete_Twice_ThrowsInvalidTransition()
    {
        var dealId = await _ctx.CreateDealAsync();
        var upload = await RequestUploadAsync(BuyerId, dealId);
        _ctx.Storage.Put((await _ctx.ReloadAsync(upload.DocumentId)).S3Key, 1_000, "application/pdf");
        await CompleteAsync(BuyerId, dealId, upload.DocumentId);

        await Assert.ThrowsAsync<InvalidDocumentStatusTransitionException>(() => CompleteAsync(BuyerId, dealId, upload.DocumentId));
    }

    [Fact]
    public async Task List_ReturnsOnlyUploadedDocumentsNewestFirst()
    {
        var dealId = await _ctx.CreateDealAsync();
        var older = await _ctx.AddDocumentAsync(dealId, BuyerId, "older.pdf", 100, Now.AddHours(-2));
        var newer = await _ctx.AddDocumentAsync(dealId, SellerId, "newer.png", 200, Now.AddHours(-1));
        await _ctx.AddDocumentAsync(dealId, BuyerId, "pending.pdf");
        var deleted = await _ctx.AddDocumentAsync(dealId, BuyerId, "deleted.pdf", 300);
        await DeleteAsync(BuyerId, dealId, deleted.Id);

        var documents = await ListAsync(SellerId, dealId);

        Assert.Equal([newer.Id, older.Id], documents.Select(d => d.Id).ToArray());
        var first = documents[0];
        Assert.Equal(("newer.png", "image/png", 200L, SellerId), (first.FileName, first.ContentType, first.SizeBytes, first.UploadedBy));
    }

    [Fact]
    public async Task List_ByAdmin_IsAllowed()
    {
        var dealId = await _ctx.CreateDealAsync();
        await _ctx.AddDocumentAsync(dealId, BuyerId, "a.pdf", 100);

        Assert.Single(await ListAsync(AdminId, dealId));
    }

    [Fact]
    public async Task List_ByStranger_ThrowsDealNotFound()
    {
        var dealId = await _ctx.CreateDealAsync();

        var exception = await Assert.ThrowsAsync<NotFoundException>(() => ListAsync(StrangerId, dealId));

        Assert.Equal("deal.not_found", exception.Code);
    }

    [Theory]
    [InlineData(SellerId)]
    [InlineData(AdminId)]
    public async Task Download_OfUploadedDocument_ReturnsUrlWithOriginalName(int userId)
    {
        var dealId = await _ctx.CreateDealAsync();
        var document = await _ctx.AddDocumentAsync(dealId, BuyerId, "Inspection Report.pdf", 100);

        var download = await DownloadAsync(userId, dealId, document.Id);

        Assert.Contains(document.S3Key, download.DownloadUrl);
        Assert.Contains("name=Inspection%20Report.pdf", download.DownloadUrl);
        Assert.Equal(Now.AddMinutes(5), download.ExpiresOnUtc);
    }

    [Fact]
    public async Task Download_OfPendingDocument_ThrowsDocumentNotFound()
    {
        var dealId = await _ctx.CreateDealAsync();
        var document = await _ctx.AddDocumentAsync(dealId, BuyerId);

        var exception = await Assert.ThrowsAsync<NotFoundException>(() => DownloadAsync(BuyerId, dealId, document.Id));

        Assert.Equal("document.not_found", exception.Code);
    }

    [Fact]
    public async Task Download_ByStranger_ThrowsDealNotFound()
    {
        var dealId = await _ctx.CreateDealAsync();
        var document = await _ctx.AddDocumentAsync(dealId, BuyerId, uploadedSize: 100);

        var exception = await Assert.ThrowsAsync<NotFoundException>(() => DownloadAsync(StrangerId, dealId, document.Id));

        Assert.Equal("deal.not_found", exception.Code);
    }

    [Theory]
    [InlineData(BuyerId)]
    [InlineData(ListingAgentId)]
    public async Task Delete_ByUploaderOrListingAgent_DeletesRowThenFile(int userId)
    {
        var dealId = await _ctx.CreateDealAsync();
        var document = await _ctx.AddDocumentAsync(dealId, BuyerId, uploadedSize: 100);

        await DeleteAsync(userId, dealId, document.Id);

        Assert.Equal(DocumentStatusEnum.Deleted, (await _ctx.ReloadAsync(document.Id)).Status);
        Assert.Equal([document.S3Key], _ctx.Storage.Deleted);
        var log = await _ctx.NewDbContext().ActivityLogs.SingleAsync(a => a.Action == ActivityActionEnum.DocumentDeleted);
        Assert.Equal(userId, log.UserId);
    }

    [Fact]
    public async Task Delete_ByOtherParticipant_ThrowsForbidden()
    {
        var dealId = await _ctx.CreateDealAsync();
        var document = await _ctx.AddDocumentAsync(dealId, BuyerId, uploadedSize: 100);

        var exception = await Assert.ThrowsAsync<ForbiddenException>(() => DeleteAsync(SellerId, dealId, document.Id));

        Assert.Equal("document.forbidden", exception.Code);
        Assert.Equal(DocumentStatusEnum.Uploaded, (await _ctx.ReloadAsync(document.Id)).Status);
        Assert.Empty(_ctx.Storage.Deleted);
    }

    [Fact]
    public async Task Delete_ByAdmin_ThrowsDealNotFound()
    {
        var dealId = await _ctx.CreateDealAsync();
        var document = await _ctx.AddDocumentAsync(dealId, BuyerId, uploadedSize: 100);

        var exception = await Assert.ThrowsAsync<NotFoundException>(() => DeleteAsync(AdminId, dealId, document.Id));

        Assert.Equal("deal.not_found", exception.Code);
    }

    [Fact]
    public async Task Delete_OnClosedDeal_ThrowsNotEditable()
    {
        var dealId = await _ctx.CreateDealAsync(DealStatusEnum.Closed);
        var document = await _ctx.AddDocumentAsync(dealId, ListingAgentId, uploadedSize: 100);

        await Assert.ThrowsAsync<DealNotEditableException>(() => DeleteAsync(ListingAgentId, dealId, document.Id));

        Assert.Equal(DocumentStatusEnum.Uploaded, (await _ctx.ReloadAsync(document.Id)).Status);
    }

    [Fact]
    public async Task Delete_WhenStorageFails_StillDeletesTheDocument()
    {
        var dealId = await _ctx.CreateDealAsync();
        var document = await _ctx.AddDocumentAsync(dealId, BuyerId, uploadedSize: 100);
        _ctx.Storage.FailOnDelete = true;

        await DeleteAsync(BuyerId, dealId, document.Id);

        Assert.Equal(DocumentStatusEnum.Deleted, (await _ctx.ReloadAsync(document.Id)).Status);
    }

    [Fact]
    public async Task Delete_Twice_ThrowsDocumentNotFound()
    {
        var dealId = await _ctx.CreateDealAsync();
        var document = await _ctx.AddDocumentAsync(dealId, BuyerId, uploadedSize: 100);
        await DeleteAsync(BuyerId, dealId, document.Id);

        var exception = await Assert.ThrowsAsync<NotFoundException>(() => DeleteAsync(BuyerId, dealId, document.Id));

        Assert.Equal("document.not_found", exception.Code);
    }
}
