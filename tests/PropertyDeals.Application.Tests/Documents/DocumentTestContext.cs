using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PropertyDeals.Application.Abstractions;
using PropertyDeals.Domain.Entities;
using PropertyDeals.Domain.Enums;
using PropertyDeals.Infrastructure.Persistence;

namespace PropertyDeals.Application.Tests.Documents;

internal sealed class DocumentTestContext
{
    public const int AdminId = 1;
    public const int ListingAgentId = 10;
    public const int BuyerId = 20;
    public const int SellerId = 30;
    public const int StrangerId = 99;

    public static readonly DateTime Now = new(2026, 3, 1, 9, 0, 0, DateTimeKind.Utc);

    private readonly string _databaseName = Guid.NewGuid().ToString();

    public FakeFileStorage Storage { get; } = new();
    public FixedTimeProvider Clock { get; } = new(Now);

    public AppDbContext NewDbContext() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(_databaseName)
        .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
        .Options);

    public static ICurrentUser User(int id) => new FakeCurrentUser(id, id switch
    {
        AdminId => RolesEnum.Admin,
        ListingAgentId => RolesEnum.Agent,
        _ => RolesEnum.Client
    });

    public async Task<int> CreateDealAsync(DealStatusEnum status = DealStatusEnum.Active)
    {
        var deal = Deal.Create(1, ListingAgentId, RolesEnum.Agent, Now);
        deal.AddParticipant(BuyerId, RolesEnum.Client, ParticipantRoleEnum.Buyer, ListingAgentId, Now);
        deal.AddParticipant(SellerId, RolesEnum.Client, ParticipantRoleEnum.Seller, ListingAgentId, Now);

        foreach (var step in PathTo(status))
        {
            DateOnly? closingDate = step == DealStatusEnum.UnderContract ? DateOnly.FromDateTime(Now).AddDays(30) : null;
            deal.ChangeStatus(step, ListingAgentId, Now, closingDate);
        }

        deal.ClearDomainEvents();

        await using var db = NewDbContext();
        db.Deals.Add(deal);
        await db.SaveChangesAsync();
        return deal.Id;
    }

    public async Task<Document> AddDocumentAsync(int dealId, int uploadedBy, string fileName = "contract.pdf",
        long? uploadedSize = null, DateTime? at = null)
    {
        var document = Document.Create(dealId, fileName, uploadedBy, at ?? Now);
        if (uploadedSize is not null)
        {
            document.MarkUploaded(uploadedSize.Value, at ?? Now);
            Storage.Put(document.S3Key, uploadedSize.Value, document.ContentType);
        }

        document.ClearDomainEvents();

        await using var db = NewDbContext();
        db.Documents.Add(document);
        await db.SaveChangesAsync();
        return document;
    }

    public async Task<Document> ReloadAsync(int documentId)
    {
        await using var db = NewDbContext();
        return await db.Documents.AsNoTracking().SingleAsync(d => d.Id == documentId);
    }

    private static DealStatusEnum[] PathTo(DealStatusEnum status) => status switch
    {
        DealStatusEnum.Draft => [],
        DealStatusEnum.Active => [DealStatusEnum.Active],
        DealStatusEnum.Closed => [DealStatusEnum.Active, DealStatusEnum.UnderContract, DealStatusEnum.Closing, DealStatusEnum.Closed],
        DealStatusEnum.Cancelled => [DealStatusEnum.Cancelled],
        _ => throw new ArgumentOutOfRangeException(nameof(status))
    };

    private sealed record FakeCurrentUser(int UserId, RolesEnum Role) : ICurrentUser;
}

internal sealed class FixedTimeProvider(DateTime utcNow) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => new(utcNow, TimeSpan.Zero);
}

internal sealed class FakeFileStorage : IFileStorage
{
    private readonly Dictionary<string, StoredFile> _files = new();

    public List<string> Deleted { get; } = [];
    public bool FailOnDelete { get; set; }

    public void Put(string key, long sizeBytes, string contentType) => _files[key] = new StoredFile(sizeBytes, contentType);

    public bool Contains(string key) => _files.ContainsKey(key);

    public PresignedUrl CreateUploadUrl(string key, string contentType) =>
        new($"https://storage.test/{key}?op=put&ct={Uri.EscapeDataString(contentType)}", DocumentTestContext.Now.AddMinutes(5));

    public PresignedUrl CreateDownloadUrl(string key, string downloadFileName) =>
        new($"https://storage.test/{key}?op=get&name={Uri.EscapeDataString(downloadFileName)}", DocumentTestContext.Now.AddMinutes(5));

    public Task<StoredFile?> GetFileAsync(string key, CancellationToken cancellationToken) =>
        Task.FromResult(_files.GetValueOrDefault(key));

    public Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        if (FailOnDelete)
        {
            throw new IOException("Storage is unavailable.");
        }

        Deleted.Add(key);
        _files.Remove(key);
        return Task.CompletedTask;
    }
}
