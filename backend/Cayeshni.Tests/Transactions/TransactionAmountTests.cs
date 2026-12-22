using System.Globalization;
using Cayeshni.Application.Common.Exceptions;
using Cayeshni.Application.Features.Transactions;
using Cayeshni.Domain.Entities;
using Cayeshni.Domain.Enums;
using Cayeshni.Infrastructure.Persistence;
using Cayeshni.Tests.TestDoubles;
using Microsoft.EntityFrameworkCore;

namespace Cayeshni.Tests.Transactions;

public class TransactionAmountTests
{
    private readonly AppDbContext _context = new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .Options);
    private readonly Group _group = new() { Name = "Trip", DefaultCurrency = Currency.EGP };
    private readonly Guid _payer = Guid.NewGuid();
    private readonly Guid _friend = Guid.NewGuid();
    private readonly TransactionService _service;

    public TransactionAmountTests()
    {
        _group.CreatedById = _payer;
        _group.Members.Add(new GroupMember { GroupId = _group.Id, UserId = _payer });
        _group.Members.Add(new GroupMember { GroupId = _group.Id, UserId = _friend });
        _context.Groups.Add(_group);
        _context.SaveChanges();
        _service = new TransactionService(new FakeTransactionRepository(_context), new FakeGroupLedger(_context));
    }

    private Task<TransactionResponseDto> CreateAsync(decimal total, List<TransactionMemberDto>? members) =>
        _service.CreateTransactionAsync(_payer, new CreateTransactionDto(_group.Id, total, Currency.EGP, Members: members));

    private async Task AssertRejectedAsync(decimal total, List<TransactionMemberDto>? members)
    {
        await Assert.ThrowsAsync<ValidationException>(() => CreateAsync(total, members));
        Assert.Empty(_context.Transactions);
    }

    // Shares always add up to the total here, so only the amount rules can reject them.
    [Theory]
    [InlineData("-100", "0", "-100")]
    [InlineData("0", "0", "0")]
    [InlineData("100", "-900", "1000")]
    [InlineData("10.005", "0", "10.005")]
    [InlineData("10.01", "3.335", "6.675")]
    [InlineData("10000000000000000", "0", "10000000000000000")]
    public Task InvalidAmounts_AreRejected(string total, string payerShare, string friendShare) =>
        AssertRejectedAsync(Parse(total), [new(_payer, Parse(payerShare)), new(_friend, Parse(friendShare))]);

    [Fact]
    public Task SamePersonTwice_IsRejected() =>
        AssertRejectedAsync(10m, [new(_friend, 5m), new(_friend, 5m)]);

    [Fact]
    public async Task NoPeople_IsRejected()
    {
        await AssertRejectedAsync(10m, null);
        await AssertRejectedAsync(10m, []);
    }

    [Fact]
    public async Task ZeroShare_IsAllowed()
    {
        var result = await CreateAsync(10.01m, [new(_payer, 0m), new(_friend, 10.01m)]);

        Assert.Equal(10.01m, result.TotalAmount);
        Assert.Equal(2, result.Members.Count);
    }

    private static decimal Parse(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);
}
