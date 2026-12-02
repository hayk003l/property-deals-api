using PropertyDeals.Domain.Entities;
using PropertyDeals.Domain.Enums;
using PropertyDeals.Domain.Events;
using PropertyDeals.Domain.Events.Deals;
using PropertyDeals.Domain.Events.Documents;
using PropertyDeals.Domain.Events.Participants;

namespace PropertyDeals.Infrastructure.Persistence;

internal static class ActivityLogMapper
{
    public static ActivityLog? Map(IDomainEvent domainEvent) => domainEvent switch
    {
        DealCreatedEvent e => ActivityLog.Create(e.Deal.Id,
            ActivityActionEnum.DealCreated,
            e.Deal.CreatedBy,
            "Deal created.",
            e.OccurredOnUtc),
        DealStatusChangedEvent e => ActivityLog.Create(e.DealId,
            ActivityActionEnum.DealStatusChanged,
            e.ChangedBy,
            $"Status changed from {e.OldStatus} to {e.NewStatus}.",
            e.OccurredOnUtc),
        ClosingDateRescheduledEvent e => ActivityLog.Create(e.DealId,
            ActivityActionEnum.ClosingDateRescheduled,
            e.ChangedBy,
            $"Closing moved from {e.OldClosingDate:yyyy-MM-dd} to {e.NewClosingDate:yyyy-MM-dd}.",
            e.OccurredOnUtc),
        ParticipantAddedEvent e => ActivityLog.Create(e.DealId,
            ActivityActionEnum.ParticipantAdded,
            e.AddedBy,
            $"User {e.UserId} added as {e.Role}.",
            e.OccurredOnUtc),
        ParticipantRemovedEvent e => ActivityLog.Create(e.DealId,
            ActivityActionEnum.ParticipantRemoved,
            e.RemovedBy,
            $"User {e.UserId} removed (was {e.Role}).",
            e.OccurredOnUtc),
        DocumentUploadedEvent e => ActivityLog.Create(e.DealId,
            ActivityActionEnum.DocumentUploaded,
            e.UploadedBy,
            $"Document {e.DocumentId} uploaded.",
            e.OccurredOnUtc),
        DocumentDeletedEvent e => ActivityLog.Create(e.DealId,
            ActivityActionEnum.DocumentDeleted,
            e.DeletedBy,
            $"Document {e.DocumentId} deleted.",
            e.OccurredOnUtc),
        _ => null
    };
}
