using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using PropertyDeals.Api.IntegrationTests.Infrastructure;
using PropertyDeals.Domain.Entities;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Api.IntegrationTests;

[Collection(ApiCollection.Name)]
public sealed class DocumentFlowTests(ApiFactory factory)
{
    private static readonly HttpClient Storage = new();

    private readonly TestApi _api = new(factory);

    private sealed record Upload(int DocumentId, string UploadUrl, string ContentType, DateTime ExpiresOnUtc);

    private sealed record Download(string DownloadUrl, DateTime ExpiresOnUtc);

    private sealed record DocumentItem(int Id, string FileName, string ContentType, long SizeBytes, int UploadedBy, DateTime UploadedOnUtc);

    private async Task<(TestUser Agent, TestUser Buyer, TestUser Seller, int DealId)> DealAsync()
    {
        var agent = await _api.CreateUserAsync(RolesEnum.Agent);
        var buyer = await _api.CreateUserAsync(RolesEnum.Client);
        var seller = await _api.CreateUserAsync(RolesEnum.Client);
        var dealId = await _api.CreateDealAsync(agent);
        await _api.AddParticipantAsync(agent, dealId, buyer, ParticipantRoleEnum.Buyer);
        await _api.AddParticipantAsync(agent, dealId, seller, ParticipantRoleEnum.Seller);
        return (agent, buyer, seller, dealId);
    }

    private static string Documents(int dealId) => $"/api/v1/deals/{dealId}/documents";

    private async Task<Upload> RequestUploadAsync(TestUser user, int dealId, string fileName)
    {
        var response = await _api.ClientFor(user).PostAsJsonAsync(Documents(dealId), new { fileName }, TestApi.Json);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<Upload>(TestApi.Json))!;
    }

    private static async Task<HttpResponseMessage> PutFileAsync(string url, byte[] content, string contentType)
    {
        var body = new ByteArrayContent(content);
        body.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        return await Storage.PutAsync(url, body);
    }

    private async Task<int> UploadDocumentAsync(TestUser user, int dealId, string fileName, byte[] content)
    {
        var upload = await RequestUploadAsync(user, dealId, fileName);
        Assert.Equal(HttpStatusCode.OK, (await PutFileAsync(upload.UploadUrl, content, upload.ContentType)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await _api.ClientFor(user).PostAsync($"{Documents(dealId)}/{upload.DocumentId}/complete", null)).StatusCode);
        return upload.DocumentId;
    }

    [Fact]
    public async Task Document_CanBeUploadedAndDownloadedThroughPresignedUrls()
    {
        var (_, buyer, seller, dealId) = await DealAsync();
        var content = "%PDF-1.7 signed offer for integration test"u8.ToArray();

        var requested = await _api.ClientFor(buyer).PostAsJsonAsync(Documents(dealId), new { fileName = "Signed Offer.pdf" }, TestApi.Json);
        Assert.Equal(HttpStatusCode.Created, requested.StatusCode);
        var upload = (await requested.Content.ReadFromJsonAsync<Upload>(TestApi.Json))!;
        Assert.Equal("application/pdf", upload.ContentType);
        Assert.EndsWith($"{Documents(dealId)}/{upload.DocumentId}", requested.Headers.Location!.AbsolutePath);
        Assert.InRange(upload.ExpiresOnUtc, DateTime.UtcNow.AddMinutes(4), DateTime.UtcNow.AddMinutes(6));

        Assert.Equal(HttpStatusCode.OK, (await PutFileAsync(upload.UploadUrl, content, upload.ContentType)).StatusCode);

        var completed = await _api.ClientFor(buyer).PostAsync($"{Documents(dealId)}/{upload.DocumentId}/complete", null);
        Assert.Equal(HttpStatusCode.NoContent, completed.StatusCode);

        var list = await _api.ClientFor(seller).GetFromJsonAsync<List<DocumentItem>>(Documents(dealId), TestApi.Json);
        var item = Assert.Single(list!);
        Assert.Equal((upload.DocumentId, "Signed Offer.pdf", "application/pdf", (long)content.Length, buyer.Id),
            (item.Id, item.FileName, item.ContentType, item.SizeBytes, item.UploadedBy));

        var download = await _api.ClientFor(seller).GetFromJsonAsync<Download>($"{Documents(dealId)}/{upload.DocumentId}", TestApi.Json);
        var file = await Storage.GetAsync(download!.DownloadUrl);
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.Equal(content, await file.Content.ReadAsByteArrayAsync());
        Assert.Equal("attachment", file.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("Signed Offer.pdf", file.Content.Headers.ContentDisposition?.FileNameStar);

        var activity = await _api.ClientFor(seller).GetFromJsonAsync<JsonElement>($"/api/v1/deals/{dealId}/activity", TestApi.Json);
        Assert.Contains(activity.GetProperty("items").EnumerateArray(),
            a => a.GetProperty("action").GetString() == nameof(ActivityActionEnum.DocumentUploaded));
    }

    [Fact]
    public async Task Document_DeletedByUploader_DisappearsFromDatabaseAndStorage()
    {
        var (_, buyer, _, dealId) = await DealAsync();
        var documentId = await UploadDocumentAsync(buyer, dealId, "photo.png", [137, 80, 78, 71, 1, 2, 3]);
        var download = await _api.ClientFor(buyer).GetFromJsonAsync<Download>($"{Documents(dealId)}/{documentId}", TestApi.Json);

        Assert.Equal(HttpStatusCode.NoContent, (await _api.ClientFor(buyer).DeleteAsync($"{Documents(dealId)}/{documentId}")).StatusCode);

        await TestApi.AssertProblemAsync(await _api.ClientFor(buyer).GetAsync($"{Documents(dealId)}/{documentId}"),
            HttpStatusCode.NotFound, "document.not_found");
        Assert.Empty((await _api.ClientFor(buyer).GetFromJsonAsync<List<DocumentItem>>(Documents(dealId), TestApi.Json))!);
        Assert.Equal(HttpStatusCode.NotFound, (await Storage.GetAsync(download!.DownloadUrl)).StatusCode);
    }

    [Fact]
    public async Task Stranger_GetsNotFoundOnEveryDocumentEndpoint()
    {
        var (_, buyer, _, dealId) = await DealAsync();
        var documentId = await UploadDocumentAsync(buyer, dealId, "contract.pdf", "data"u8.ToArray());
        var client = _api.ClientFor(await _api.CreateUserAsync(RolesEnum.Client));

        var responses = new[]
        {
            await client.PostAsJsonAsync(Documents(dealId), new { fileName = "x.pdf" }, TestApi.Json),
            await client.PostAsync($"{Documents(dealId)}/{documentId}/complete", null),
            await client.GetAsync(Documents(dealId)),
            await client.GetAsync($"{Documents(dealId)}/{documentId}"),
            await client.DeleteAsync($"{Documents(dealId)}/{documentId}")
        };

        foreach (var response in responses)
        {
            await TestApi.AssertProblemAsync(response, HttpStatusCode.NotFound, "deal.not_found");
        }
    }

    [Fact]
    public async Task Admin_CanReadDocumentsButNotUploadOrDelete()
    {
        var (_, buyer, _, dealId) = await DealAsync();
        var documentId = await UploadDocumentAsync(buyer, dealId, "contract.pdf", "data"u8.ToArray());
        var admin = _api.ClientFor(await _api.CreateUserAsync(RolesEnum.Admin));

        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(Documents(dealId))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"{Documents(dealId)}/{documentId}")).StatusCode);
        await TestApi.AssertProblemAsync(await admin.PostAsJsonAsync(Documents(dealId), new { fileName = "x.pdf" }, TestApi.Json),
            HttpStatusCode.NotFound, "deal.not_found");
        await TestApi.AssertProblemAsync(await admin.DeleteAsync($"{Documents(dealId)}/{documentId}"),
            HttpStatusCode.NotFound, "deal.not_found");
    }

    [Fact]
    public async Task OtherParticipant_CannotCompleteOrDeleteSomeoneElsesDocument()
    {
        var (_, buyer, seller, dealId) = await DealAsync();
        var upload = await RequestUploadAsync(buyer, dealId, "contract.pdf");
        await PutFileAsync(upload.UploadUrl, "data"u8.ToArray(), upload.ContentType);

        await TestApi.AssertProblemAsync(await _api.ClientFor(seller).PostAsync($"{Documents(dealId)}/{upload.DocumentId}/complete", null),
            HttpStatusCode.Forbidden, "document.forbidden");

        await _api.ClientFor(buyer).PostAsync($"{Documents(dealId)}/{upload.DocumentId}/complete", null);
        await TestApi.AssertProblemAsync(await _api.ClientFor(seller).DeleteAsync($"{Documents(dealId)}/{upload.DocumentId}"),
            HttpStatusCode.Forbidden, "document.forbidden");
    }

    [Fact]
    public async Task ListingAgent_CanDeleteAnyDocumentOfTheDeal()
    {
        var (agent, buyer, _, dealId) = await DealAsync();
        var documentId = await UploadDocumentAsync(buyer, dealId, "contract.pdf", "data"u8.ToArray());

        Assert.Equal(HttpStatusCode.NoContent, (await _api.ClientFor(agent).DeleteAsync($"{Documents(dealId)}/{documentId}")).StatusCode);
    }

    [Fact]
    public async Task Complete_BeforeTheFileIsUploaded_Returns409()
    {
        var (_, buyer, _, dealId) = await DealAsync();
        var upload = await RequestUploadAsync(buyer, dealId, "contract.pdf");

        await TestApi.AssertProblemAsync(await _api.ClientFor(buyer).PostAsync($"{Documents(dealId)}/{upload.DocumentId}/complete", null),
            HttpStatusCode.Conflict, "document.not_uploaded");
    }

    [Fact]
    public async Task Complete_WithAFileOverTheLimit_Returns400AndRemovesTheFile()
    {
        var (_, buyer, _, dealId) = await DealAsync();
        var upload = await RequestUploadAsync(buyer, dealId, "huge.pdf");
        Assert.Equal(HttpStatusCode.OK,
            (await PutFileAsync(upload.UploadUrl, new byte[Document.MaxSizeBytes + 1], upload.ContentType)).StatusCode);

        await TestApi.AssertProblemAsync(await _api.ClientFor(buyer).PostAsync($"{Documents(dealId)}/{upload.DocumentId}/complete", null),
            HttpStatusCode.BadRequest, "document.invalid_size");

        await TestApi.AssertProblemAsync(await _api.ClientFor(buyer).PostAsync($"{Documents(dealId)}/{upload.DocumentId}/complete", null),
            HttpStatusCode.Conflict, "document.not_uploaded");
    }

    [Fact]
    public async Task Upload_WithAnotherContentTypeThanSigned_IsRejectedByStorage()
    {
        var (_, buyer, _, dealId) = await DealAsync();
        var upload = await RequestUploadAsync(buyer, dealId, "contract.pdf");

        var response = await PutFileAsync(upload.UploadUrl, "<script>alert(1)</script>"u8.ToArray(), "text/html");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("page.html")]
    [InlineData("virus.exe")]
    public async Task RequestUpload_WithDisallowedType_Returns400(string fileName)
    {
        var (_, buyer, _, dealId) = await DealAsync();

        var response = await _api.ClientFor(buyer).PostAsJsonAsync(Documents(dealId), new { fileName }, TestApi.Json);

        await TestApi.AssertProblemAsync(response, HttpStatusCode.BadRequest, "domain.validation");
    }

    [Fact]
    public async Task RequestUpload_OnCancelledDeal_Returns409()
    {
        var (agent, buyer, _, dealId) = await DealAsync();
        var cancelled = await _api.ClientFor(agent)
            .PatchAsJsonAsync($"/api/v1/deals/{dealId}/status", new { status = DealStatusEnum.Cancelled }, TestApi.Json);
        Assert.Equal(HttpStatusCode.NoContent, cancelled.StatusCode);

        var response = await _api.ClientFor(buyer).PostAsJsonAsync(Documents(dealId), new { fileName = "late.pdf" }, TestApi.Json);

        await TestApi.AssertProblemAsync(response, HttpStatusCode.Conflict, "deal.not_editable");
    }
}
