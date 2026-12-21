using Microsoft.EntityFrameworkCore;
using PropertyDeals.Application.Abstractions;
using PropertyDeals.Domain.Entities;
using PropertyDeals.Domain.Entities.Base;
using PropertyDeals.Infrastructure.Outbox;

namespace PropertyDeals.Infrastructure.Persistence;

public class AppDbContext(DbContextOptions<AppDbContext> options, ICorrelationContext? correlation = null)
    : DbContext(options), IAppDbContext
{
    public DbSet<User> Users => Set<User>();

    public DbSet<Deal> Deals => Set<Deal>();

    public DbSet<Document> Documents => Set<Document>();

    public DbSet<Property> Properties => Set<Property>();

    public DbSet<ActivityLog> ActivityLogs => Set<ActivityLog>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var aggregates = ChangeTracker
            .Entries<AggregateRoot>()
            .Select(e => e.Entity)
            .Where(e => e.DomainEvents.Count > 0)
            .ToList();

        if (aggregates.Count == 0)
        {
            return await base.SaveChangesAsync(cancellationToken);
        }

        var domainEvents = aggregates.SelectMany(a => a.DomainEvents).ToList();

        await using var transaction = Database.CurrentTransaction is null
            ? await Database.BeginTransactionAsync(cancellationToken)
            : null;

        var written = await base.SaveChangesAsync(cancellationToken);

        var logs = domainEvents.Select(ActivityLogMapper.Map).OfType<ActivityLog>().ToList();
        var messages = domainEvents.Select(e => OutboxMessageMapper.Map(e, correlation?.CorrelationId)).OfType<OutboxMessage>().ToList();

        if (logs.Count > 0 || messages.Count > 0)
        {
            ActivityLogs.AddRange(logs);
            OutboxMessages.AddRange(messages);
            written += await base.SaveChangesAsync(cancellationToken);
        }

        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        aggregates.ForEach(a => a.ClearDomainEvents());
        return written;
    }
}
