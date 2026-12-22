using System.Globalization;
using Cayeshni.Application.Common.Exceptions;
using Cayeshni.Application.Features.Settlements;
using Cayeshni.Domain.Entities;
using Cayeshni.Domain.Enums;
using Cayeshni.Infrastructure.Persistence;
using Cayeshni.Tests.TestDoubles;
using Microsoft.EntityFrameworkCore;

namespace Cayeshni.Tests.Settlements;

/// <summary>Ali paid 90 for Ali, Bob and Cat, 30 each. Bob pays him back.</summary>
public class SettlementAmountTests
{
    private readonly AppDbContext _context = new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .Options);
    private readonly Group _group = new() { Name = "Trip", DefaultCurrency = Currency.EGP };
    private readonly Transaction _expense;
    private readonly Guid _ali = Guid.NewGuid();
    private readonly Guid _bob = Guid.NewGuid();
    private readonly Guid _cat = Guid.NewGuid();
    private readonly SettlementService _service;

    public SettlementAmountTests()
    {
        _group.CreatedById = _ali;
        _expense = new Transaction { GroupId = _group.Id, PaidByUserId = _ali, TotalAmount = 90m, Currency = Currency.EGP };
        foreach (var id in new[] { _ali, _bob, _cat })
        {
            _group.Members.Add(new GroupMember { GroupId = _group.Id, UserId = id });
            _expense.TransactionMembers.Add(new TransactionMember { TransactionId = _expense.Id, UserId = id, AmountOwed = 30m });
        }
        _context.Groups.Add(_group);
        _context.Transactions.Add(_expense);
        _context.SaveChanges();
        _service = new SettlementService(new FakeSettlementRepository(_context));
    }

    private Task<SettlementResponseDto> BobPaysAsync(Guid payee, decimal amount, List<SettlementAllocationDto> allocations) =>
        _service.CreateSettlementAsync(_bob, new CreateSettlementDto(_group.Id, _bob, payee, amount, Currency.EGP, null, allocations));

    private async Task AssertRejectedAsync(Guid payee, decimal amount, List<SettlementAllocationDto> allocations)
    {
        await Assert.ThrowsAsync<ValidationException>(() => BobPaysAsync(payee, amount, allocations));
        Assert.Empty(_context.Settlements);
    }

    [Theory]
    [InlineData("-50")]
    [InlineData("0")]
    [InlineData("10.005")]
    public Task InvalidAmounts_AreRejected(string value)
    {
        var amount = decimal.Parse(value, CultureInfo.InvariantCulture);
        return AssertRejectedAsync(_ali, amount, [new(_expense.Id, _bob, amount)]);
    }

    [Fact]
    public Task ReceiverWhoDidNotPayForTheExpense_IsRejected() =>
        AssertRejectedAsync(_cat, 30m, [new(_expense.Id, _bob, 30m)]);

    [Fact]
    public Task SomeoneElsesShare_IsRejected() =>
        AssertRejectedAsync(_ali, 30m, [new(_expense.Id, _cat, 30m)]);

    [Fact]
    public Task SameExpenseTwice_IsRejected() =>
        AssertRejectedAsync(_ali, 30m, [new(_expense.Id, _bob, 15m), new(_expense.Id, _bob, 15m)]);

    [Fact]
    public async Task NoExpenses_IsRejected()
    {
        await AssertRejectedAsync(_ali, 30m, []);
        await AssertRejectedAsync(_ali, 30m, null!);
    }

    [Fact]
    public async Task OwnShareToThePersonWhoPaid_IsAccepted()
    {
        var result = await BobPaysAsync(_ali, 30m, [new(_expense.Id, _bob, 30m)]);

        Assert.Equal(30m, result.Amount);
        Assert.Single(_context.SettlementAllocations);
    }
}
