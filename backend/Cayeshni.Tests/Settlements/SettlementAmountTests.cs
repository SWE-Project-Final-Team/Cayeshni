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
    private readonly Guid _ali = Guid.NewGuid();
    private readonly Guid _bob = Guid.NewGuid();
    private readonly Guid _cat = Guid.NewGuid();
    private readonly SettlementService _service;

    public SettlementAmountTests()
    {
        _group.CreatedById = _ali;
        var expense = new Transaction { GroupId = _group.Id, PaidByUserId = _ali, TotalAmount = 90m, Currency = Currency.EGP };
        foreach (var id in new[] { _ali, _bob, _cat })
        {
            _group.Members.Add(new GroupMember { GroupId = _group.Id, UserId = id });
            expense.TransactionMembers.Add(new TransactionMember { TransactionId = expense.Id, UserId = id, AmountOwed = 30m });
        }
        _context.Groups.Add(_group);
        _context.Transactions.Add(expense);
        _context.SaveChanges();
        _service = new SettlementService(new FakeSettlementRepository(_context), new FakeGroupLedger(_context));
    }

    private Task<SettlementResponseDto> PayAsync(Guid payer, Guid payee, decimal amount) =>
        _service.CreateSettlementAsync(payer, new CreateSettlementDto(_group.Id, payer, payee, amount, Currency.EGP));

    private async Task AssertRejectedAsync(Guid payer, Guid payee, decimal amount)
    {
        await Assert.ThrowsAsync<ValidationException>(() => PayAsync(payer, payee, amount));
        Assert.Empty(_context.Settlements);
    }

    [Theory]
    [InlineData("-50")]
    [InlineData("0")]
    [InlineData("10.005")]
    [InlineData("30.01")]
    public Task InvalidAmounts_AreRejected(string value) =>
        AssertRejectedAsync(_bob, _ali, decimal.Parse(value, CultureInfo.InvariantCulture));

    [Fact]
    public Task ReceiverWhoIsNotOwed_IsRejected() => AssertRejectedAsync(_bob, _cat, 30m);

    [Fact]
    public Task PayerWhoDoesNotOwe_IsRejected() => AssertRejectedAsync(_ali, _bob, 30m);

    [Fact]
    public async Task FullBalance_IsAccepted_AndAddsNoExpenseLinks()
    {
        var result = await PayAsync(_bob, _ali, 30m);

        Assert.Equal(30m, result.Amount);
        Assert.Empty(_context.SettlementAllocations);
    }
}
