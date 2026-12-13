using PropertyDeals.Application.Common.Exceptions;
using PropertyDeals.Application.Common.Paging;
using PropertyDeals.Application.Deals;
using PropertyDeals.Application.Deals.Commands.ChangeDealStatus;
using PropertyDeals.Application.Deals.Commands.CreateDeal;
using PropertyDeals.Application.Deals.Queries.GetDealActivity;
using PropertyDeals.Application.Deals.Queries.GetDealById;
using PropertyDeals.Application.Deals.Queries.GetDeals;
using PropertyDeals.Application.Tests.Common;
using PropertyDeals.Domain.Enums;

namespace PropertyDeals.Application.Tests.Deals;

public sealed class DealQueryHandlerTests
{
    private static readonly SeededUser Agent = new(1, RolesEnum.Agent);
    private static readonly SeededUser OtherAgent = new(2, RolesEnum.Agent);
    private static readonly SeededUser BuyerAgent = new(3, RolesEnum.Agent);
    private static readonly SeededUser Buyer = new(4, RolesEnum.Client);
    private static readonly SeededUser Seller = new(5, RolesEnum.Client);
    private static readonly SeededUser Admin = new(6, RolesEnum.Admin);

    private readonly HandlerTestContext _ctx = new();
    private readonly MockDb _db = new();

    private Task<DealDetailsDto> GetByIdAsync(SeededUser user, int dealId)
    {
        _ctx.ActAs(user);
        return new GetDealByIdHandler(_db.Context.Object, _ctx.CurrentUser.Object)
            .Handle(new GetDealByIdQuery(dealId), CancellationToken.None);
    }

    private Task<PagedResult<DealSummaryDto>> GetDealsAsync(SeededUser user, DealStatusEnum? status = null)
    {
        _ctx.ActAs(user);
        return new GetDealsHandler(_db.Context.Object, _ctx.CurrentUser.Object)
            .Handle(new GetDealsQuery(status), CancellationToken.None);
    }

    private Task<PagedResult<DealActivityDto>> GetActivityAsync(SeededUser user, int dealId)
    {
        _ctx.ActAs(user);
        return new GetDealActivityHandler(_ctx.NewDbContext(), _ctx.CurrentUser.Object)
            .Handle(new GetDealActivityQuery(dealId), CancellationToken.None);
    }

    [Fact]
    public async Task GetById_Participant_SeesTheDealWithParticipantsInRoleOrder()
    {
        var deal = _db.AddDeal(Agent, DealStatusEnum.Active,
            (Seller, ParticipantRoleEnum.Seller), (Buyer, ParticipantRoleEnum.Buyer), (BuyerAgent, ParticipantRoleEnum.BuyerAgent));

        var result = await GetByIdAsync(Seller, deal.Id);

        Assert.Equal(deal.Id, result.Id);
        Assert.Equal(deal.PropertyId, result.PropertyId);
        Assert.Equal(DealStatusEnum.Active, result.Status);
        Assert.Equal(Agent.Id, result.CreatedBy);
        Assert.Equal("Oslo, 1 Test Street", result.PropertyAddress);
        Assert.Equal(
            new[] { ParticipantRoleEnum.ListingAgent, ParticipantRoleEnum.BuyerAgent, ParticipantRoleEnum.Buyer, ParticipantRoleEnum.Seller },
            result.Participants.Select(p => p.Role));
    }

    [Fact]
    public async Task GetById_Admin_SeesAnyDeal()
    {
        var deal = _db.AddDeal(Agent);

        Assert.Equal(deal.Id, (await GetByIdAsync(Admin, deal.Id)).Id);
    }

    public static TheoryData<SeededUser> Outsiders => [OtherAgent, Buyer];

    [Theory]
    [MemberData(nameof(Outsiders))]
    public async Task GetById_SomeoneOutsideTheDeal_ThrowsNotFound(SeededUser outsider)
    {
        var deal = _db.AddDeal(Agent);

        var exception = await Assert.ThrowsAsync<NotFoundException>(() => GetByIdAsync(outsider, deal.Id));

        Assert.Equal("deal.not_found", exception.Code);
    }

    [Fact]
    public async Task GetDeals_ReturnsOnlyMyDealsNewestFirstWithMyRole()
    {
        var older = _db.AddDeal(Agent);
        var newer = _db.AddDeal(Agent, DealStatusEnum.Active, (Buyer, ParticipantRoleEnum.Buyer));
        _db.AddDeal(OtherAgent);

        var agentDeals = await GetDealsAsync(Agent);
        var buyerDeals = await GetDealsAsync(Buyer);

        Assert.Equal(new[] { newer.Id, older.Id }, agentDeals.Items.Select(d => d.Id));
        Assert.All(agentDeals.Items, d => Assert.Equal(ParticipantRoleEnum.ListingAgent, d.MyRole));
        var buyerDeal = Assert.Single(buyerDeals.Items);
        Assert.Equal(newer.Id, buyerDeal.Id);
        Assert.Equal(ParticipantRoleEnum.Buyer, buyerDeal.MyRole);
        Assert.Equal("Oslo, 1 Test Street", buyerDeal.PropertyAddress);
    }

    [Fact]
    public async Task GetDeals_Admin_SeesEveryDealWithoutARole()
    {
        _db.AddDeal(Agent);
        _db.AddDeal(OtherAgent);

        var deals = await GetDealsAsync(Admin);

        Assert.Equal(2, deals.TotalCount);
        Assert.All(deals.Items, d => Assert.Null(d.MyRole));
    }

    [Fact]
    public async Task GetDeals_StatusFilter_ReturnsOnlyThatStatus()
    {
        _db.AddDeal(Agent, DealStatusEnum.Draft);
        var cancelled = _db.AddDeal(Agent, DealStatusEnum.Cancelled);

        var deals = await GetDealsAsync(Agent, DealStatusEnum.Cancelled);

        Assert.Equal(cancelled.Id, Assert.Single(deals.Items).Id);
    }

    [Fact]
    public async Task GetActivity_Participant_GetsTheHistoryNewestFirst()
    {
        var agent = await _ctx.AddUserAsync(RolesEnum.Agent);
        var propertyId = await _ctx.AddPropertyAsync(agent.Id);
        _ctx.ActAs(agent);
        var dealId = await new CreateDealHandler(_ctx.NewDbContext(), _ctx.CurrentUser.Object, _ctx.Clock)
            .Handle(new CreateDealCommand(propertyId), CancellationToken.None);
        await new ChangeDealStatusHandler(_ctx.NewDbContext(), _ctx.CurrentUser.Object, _ctx.Clock)
            .Handle(new ChangeDealStatusCommand(dealId, DealStatusEnum.Active, null), CancellationToken.None);

        var activity = await GetActivityAsync(agent, dealId);

        Assert.Equal(new[] { ActivityActionEnum.DealStatusChanged, ActivityActionEnum.DealCreated },
            activity.Items.Select(a => a.Action));
        Assert.All(activity.Items, a => Assert.Equal(agent.Id, a.UserId));
    }

    [Fact]
    public async Task GetActivity_Admin_CanReadAnyDeal()
    {
        var agent = await _ctx.AddUserAsync(RolesEnum.Agent);
        var admin = await _ctx.AddUserAsync(RolesEnum.Admin);
        var dealId = await _ctx.AddDealAsync(agent);

        var activity = await GetActivityAsync(admin, dealId);

        Assert.Equal(0, activity.TotalCount);
    }

    [Fact]
    public async Task GetActivity_SomeoneOutsideTheDeal_ThrowsNotFoundInsteadOfAnEmptyPage()
    {
        var agent = await _ctx.AddUserAsync(RolesEnum.Agent);
        var stranger = await _ctx.AddUserAsync(RolesEnum.Client);
        var dealId = await _ctx.AddDealAsync(agent);

        var exception = await Assert.ThrowsAsync<NotFoundException>(() => GetActivityAsync(stranger, dealId));

        Assert.Equal("deal.not_found", exception.Code);
    }
}
