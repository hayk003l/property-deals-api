using Microsoft.EntityFrameworkCore;
using PropertyDeals.Application.Common.Exceptions;
using PropertyDeals.Application.Deals.Commands.AddParticipant;
using PropertyDeals.Application.Deals.Commands.ChangeDealStatus;
using PropertyDeals.Application.Deals.Commands.CreateDeal;
using PropertyDeals.Application.Deals.Commands.RemoveParticipant;
using PropertyDeals.Application.Tests.Common;
using PropertyDeals.Contracts.Deals;
using PropertyDeals.Domain.Enums;
using PropertyDeals.Domain.Exceptions;
using PropertyDeals.Domain.Exceptions.Deals;
using PropertyDeals.Domain.Exceptions.Participants;

namespace PropertyDeals.Application.Tests.Deals;

public sealed class DealCommandHandlerTests
{
    private readonly HandlerTestContext _ctx = new();

    private Task<int> CreateDealAsync(SeededUser user, int propertyId)
    {
        _ctx.ActAs(user);
        return new CreateDealHandler(_ctx.NewDbContext(), _ctx.CurrentUser.Object, _ctx.Clock)
            .Handle(new CreateDealCommand(propertyId), CancellationToken.None);
    }

    private Task ChangeStatusAsync(SeededUser user, int dealId, DealStatusEnum status, DateOnly? closingDate = null)
    {
        _ctx.ActAs(user);
        return new ChangeDealStatusHandler(_ctx.NewDbContext(), _ctx.CurrentUser.Object, _ctx.Clock)
            .Handle(new ChangeDealStatusCommand(dealId, status, closingDate), CancellationToken.None);
    }

    private Task AddParticipantAsync(SeededUser user, int dealId, int participantId, ParticipantRoleEnum role)
    {
        _ctx.ActAs(user);
        return new AddParticipantHandler(_ctx.NewDbContext(), _ctx.CurrentUser.Object, _ctx.Clock)
            .Handle(new AddParticipantCommand(dealId, participantId, role), CancellationToken.None);
    }

    private Task RemoveParticipantAsync(SeededUser user, int dealId, int participantId)
    {
        _ctx.ActAs(user);
        return new RemoveParticipantHandler(_ctx.NewDbContext(), _ctx.CurrentUser.Object, _ctx.Clock)
            .Handle(new RemoveParticipantCommand(dealId, participantId), CancellationToken.None);
    }

    [Fact]
    public async Task Create_ByAgent_CreatesADraftWithTheAgentAsListingAgent()
    {
        var agent = await _ctx.AddUserAsync(RolesEnum.Agent);
        var propertyId = await _ctx.AddPropertyAsync(agent.Id);

        var dealId = await CreateDealAsync(agent, propertyId);

        var deal = await _ctx.ReloadDealAsync(dealId);
        Assert.Equal(DealStatusEnum.Draft, deal.Status);
        Assert.Equal(propertyId, deal.PropertyId);
        Assert.Equal(agent.Id, deal.CreatedBy);
        var participant = Assert.Single(deal.DealParticipants);
        Assert.Equal(agent.Id, participant.UserId);
        Assert.Equal(ParticipantRoleEnum.ListingAgent, participant.Role);
    }

    [Fact]
    public async Task Create_MissingProperty_ThrowsNotFound()
    {
        var agent = await _ctx.AddUserAsync(RolesEnum.Agent);

        var exception = await Assert.ThrowsAsync<NotFoundException>(() => CreateDealAsync(agent, 404));

        Assert.Equal("property.not_found", exception.Code);
    }

    [Theory]
    [InlineData(DealStatusEnum.Draft)]
    [InlineData(DealStatusEnum.Active)]
    [InlineData(DealStatusEnum.UnderContract)]
    [InlineData(DealStatusEnum.Closing)]
    public async Task Create_PropertyWithAnOpenDeal_ThrowsConflict(DealStatusEnum openStatus)
    {
        var agent = await _ctx.AddUserAsync(RolesEnum.Agent);
        var existingDealId = await _ctx.AddDealAsync(agent, openStatus);
        var propertyId = (await _ctx.ReloadDealAsync(existingDealId)).PropertyId;

        var exception = await Assert.ThrowsAsync<ConflictException>(() => CreateDealAsync(agent, propertyId));

        Assert.Equal("deal.property_has_open_deal", exception.Code);
    }

    [Theory]
    [InlineData(DealStatusEnum.Closed)]
    [InlineData(DealStatusEnum.Cancelled)]
    public async Task Create_PropertyWhoseDealsAreFinished_CreatesANewDeal(DealStatusEnum finishedStatus)
    {
        var agent = await _ctx.AddUserAsync(RolesEnum.Agent);
        var finishedDealId = await _ctx.AddDealAsync(agent, finishedStatus);
        var propertyId = (await _ctx.ReloadDealAsync(finishedDealId)).PropertyId;

        var dealId = await CreateDealAsync(agent, propertyId);

        Assert.NotEqual(finishedDealId, dealId);
    }

    [Fact]
    public async Task Create_ByClient_ThrowsRoleMismatch()
    {
        var agent = await _ctx.AddUserAsync(RolesEnum.Agent);
        var client = await _ctx.AddUserAsync(RolesEnum.Client);
        var propertyId = await _ctx.AddPropertyAsync(agent.Id);

        await Assert.ThrowsAsync<ParticipantRoleMismatchException>(() => CreateDealAsync(client, propertyId));
    }

    [Fact]
    public async Task ChangeStatus_ByListingAgent_SavesTheStatusWithActivityAndOutboxMessage()
    {
        var agent = await _ctx.AddUserAsync(RolesEnum.Agent);
        var dealId = await _ctx.AddDealAsync(agent, DealStatusEnum.Draft);

        await ChangeStatusAsync(agent, dealId, DealStatusEnum.Active);

        Assert.Equal(DealStatusEnum.Active, (await _ctx.ReloadDealAsync(dealId)).Status);
        await using var db = _ctx.NewDbContext();
        var activity = Assert.Single(await db.ActivityLogs.Where(a => a.DealId == dealId).ToListAsync());
        Assert.Equal(ActivityActionEnum.DealStatusChanged, activity.Action);
        Assert.Equal(agent.Id, activity.UserId);
        var outbox = Assert.Single(await db.OutboxMessages.ToListAsync());
        Assert.Equal(DealStatusChangedIntegrationEvent.Name, outbox.Type);
        Assert.Contains($"\"dealId\":{dealId}", outbox.Payload);
        Assert.Null(outbox.ProcessedOnUtc);
    }

    [Fact]
    public async Task ChangeStatus_ToUnderContractWithAClosingDate_SavesTheDate()
    {
        var agent = await _ctx.AddUserAsync(RolesEnum.Agent);
        var dealId = await _ctx.AddDealAsync(agent);

        await ChangeStatusAsync(agent, dealId, DealStatusEnum.UnderContract, HandlerTestContext.ClosingDate);

        var deal = await _ctx.ReloadDealAsync(dealId);
        Assert.Equal(DealStatusEnum.UnderContract, deal.Status);
        Assert.Equal(HandlerTestContext.ClosingDate, deal.ClosingDate);
    }

    [Fact]
    public async Task ChangeStatus_ToUnderContractWithoutAClosingDate_ThrowsValidation()
    {
        var agent = await _ctx.AddUserAsync(RolesEnum.Agent);
        var dealId = await _ctx.AddDealAsync(agent);

        await Assert.ThrowsAsync<DomainValidationException>(() => ChangeStatusAsync(agent, dealId, DealStatusEnum.UnderContract));
        Assert.Equal(DealStatusEnum.Active, (await _ctx.ReloadDealAsync(dealId)).Status);
    }

    [Fact]
    public async Task ChangeStatus_InvalidTransition_ThrowsAndChangesNothing()
    {
        var agent = await _ctx.AddUserAsync(RolesEnum.Agent);
        var dealId = await _ctx.AddDealAsync(agent, DealStatusEnum.Draft);

        await Assert.ThrowsAsync<InvalidDealStatusTransitionException>(() => ChangeStatusAsync(agent, dealId, DealStatusEnum.Closed));

        Assert.Equal(DealStatusEnum.Draft, (await _ctx.ReloadDealAsync(dealId)).Status);
        await using var db = _ctx.NewDbContext();
        Assert.Empty(await db.OutboxMessages.ToListAsync());
    }

    [Fact]
    public async Task ChangeStatus_ByAnotherParticipant_ThrowsForbidden()
    {
        var agent = await _ctx.AddUserAsync(RolesEnum.Agent);
        var buyer = await _ctx.AddUserAsync(RolesEnum.Client);
        var dealId = await _ctx.AddDealAsync(agent, DealStatusEnum.Active, (buyer, ParticipantRoleEnum.Buyer));

        var exception = await Assert.ThrowsAsync<ForbiddenException>(() => ChangeStatusAsync(buyer, dealId, DealStatusEnum.Cancelled));

        Assert.Equal("deal.forbidden", exception.Code);
    }

    [Theory]
    [InlineData(RolesEnum.Agent)]
    [InlineData(RolesEnum.Admin)]
    public async Task ChangeStatus_BySomeoneOutsideTheDeal_ThrowsNotFound(RolesEnum role)
    {
        var agent = await _ctx.AddUserAsync(RolesEnum.Agent);
        var outsider = await _ctx.AddUserAsync(role);
        var dealId = await _ctx.AddDealAsync(agent);

        var exception = await Assert.ThrowsAsync<NotFoundException>(() => ChangeStatusAsync(outsider, dealId, DealStatusEnum.Cancelled));

        Assert.Equal("deal.not_found", exception.Code);
    }

    [Fact]
    public async Task AddParticipant_ByListingAgent_AddsTheUserWithTheRole()
    {
        var agent = await _ctx.AddUserAsync(RolesEnum.Agent);
        var buyer = await _ctx.AddUserAsync(RolesEnum.Client);
        var dealId = await _ctx.AddDealAsync(agent);

        await AddParticipantAsync(agent, dealId, buyer.Id, ParticipantRoleEnum.Buyer);

        var deal = await _ctx.ReloadDealAsync(dealId);
        Assert.Contains(deal.DealParticipants, p => p.UserId == buyer.Id && p.Role == ParticipantRoleEnum.Buyer);
    }

    [Fact]
    public async Task AddParticipant_UnknownUser_ThrowsNotFound()
    {
        var agent = await _ctx.AddUserAsync(RolesEnum.Agent);
        var dealId = await _ctx.AddDealAsync(agent);

        var exception = await Assert.ThrowsAsync<NotFoundException>(() =>
            AddParticipantAsync(agent, dealId, 404, ParticipantRoleEnum.Buyer));

        Assert.Equal("user.not_found", exception.Code);
    }

    [Fact]
    public async Task AddParticipant_RoleThatDoesNotFitTheAccount_ThrowsRoleMismatch()
    {
        var agent = await _ctx.AddUserAsync(RolesEnum.Agent);
        var client = await _ctx.AddUserAsync(RolesEnum.Client);
        var dealId = await _ctx.AddDealAsync(agent);

        await Assert.ThrowsAsync<ParticipantRoleMismatchException>(() =>
            AddParticipantAsync(agent, dealId, client.Id, ParticipantRoleEnum.BuyerAgent));
    }

    [Fact]
    public async Task AddParticipant_ExistingParticipant_ThrowsAlreadyExists()
    {
        var agent = await _ctx.AddUserAsync(RolesEnum.Agent);
        var buyer = await _ctx.AddUserAsync(RolesEnum.Client);
        var dealId = await _ctx.AddDealAsync(agent, DealStatusEnum.Active, (buyer, ParticipantRoleEnum.Buyer));

        await Assert.ThrowsAsync<ParticipantAlreadyExistsException>(() =>
            AddParticipantAsync(agent, dealId, buyer.Id, ParticipantRoleEnum.Seller));
    }

    [Fact]
    public async Task AddParticipant_ByAnotherParticipant_ThrowsForbidden()
    {
        var agent = await _ctx.AddUserAsync(RolesEnum.Agent);
        var buyer = await _ctx.AddUserAsync(RolesEnum.Client);
        var seller = await _ctx.AddUserAsync(RolesEnum.Client);
        var dealId = await _ctx.AddDealAsync(agent, DealStatusEnum.Active, (buyer, ParticipantRoleEnum.Buyer));

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            AddParticipantAsync(buyer, dealId, seller.Id, ParticipantRoleEnum.Seller));
    }

    [Fact]
    public async Task RemoveParticipant_ByListingAgent_RemovesTheUser()
    {
        var agent = await _ctx.AddUserAsync(RolesEnum.Agent);
        var buyer = await _ctx.AddUserAsync(RolesEnum.Client);
        var dealId = await _ctx.AddDealAsync(agent, DealStatusEnum.Active, (buyer, ParticipantRoleEnum.Buyer));

        await RemoveParticipantAsync(agent, dealId, buyer.Id);

        var deal = await _ctx.ReloadDealAsync(dealId);
        Assert.DoesNotContain(deal.DealParticipants, p => p.UserId == buyer.Id);
    }

    [Fact]
    public async Task RemoveParticipant_TheListingAgent_ThrowsCannotRemove()
    {
        var agent = await _ctx.AddUserAsync(RolesEnum.Agent);
        var dealId = await _ctx.AddDealAsync(agent);

        await Assert.ThrowsAsync<CannotRemoveListingAgentException>(() => RemoveParticipantAsync(agent, dealId, agent.Id));
    }

    [Fact]
    public async Task RemoveParticipant_UserNotOnTheDeal_ThrowsParticipantNotFound()
    {
        var agent = await _ctx.AddUserAsync(RolesEnum.Agent);
        var stranger = await _ctx.AddUserAsync(RolesEnum.Client);
        var dealId = await _ctx.AddDealAsync(agent);

        await Assert.ThrowsAsync<ParticipantNotFoundException>(() => RemoveParticipantAsync(agent, dealId, stranger.Id));
    }

    [Fact]
    public async Task RemoveParticipant_ByAnotherParticipant_ThrowsForbidden()
    {
        var agent = await _ctx.AddUserAsync(RolesEnum.Agent);
        var buyer = await _ctx.AddUserAsync(RolesEnum.Client);
        var seller = await _ctx.AddUserAsync(RolesEnum.Client);
        var dealId = await _ctx.AddDealAsync(agent, DealStatusEnum.Active,
            (buyer, ParticipantRoleEnum.Buyer), (seller, ParticipantRoleEnum.Seller));

        await Assert.ThrowsAsync<ForbiddenException>(() => RemoveParticipantAsync(buyer, dealId, seller.Id));
    }
}
