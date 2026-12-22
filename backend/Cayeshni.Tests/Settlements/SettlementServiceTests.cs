using Cayeshni.Application.Features.Settlements;
using Cayeshni.Application.Features.Transactions;
using Cayeshni.Application.Common.Exceptions;
using Cayeshni.Domain.Entities;
using Cayeshni.Domain.Enums;
using Cayeshni.Infrastructure.Persistence;
using Cayeshni.Tests.TestDoubles;
using Microsoft.EntityFrameworkCore;

namespace Cayeshni.Tests.Settlements;

public class SettlementServiceTests
{
    private AppDbContext GetTestDbContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;

        return new AppDbContext(options);
    }

    private async Task<(Guid UserId1, Guid UserId2, Guid GroupId, Guid TransactionId)> SetupTestDataAsync(AppDbContext context)
    {
        var userId1 = Guid.NewGuid();
        var userId2 = Guid.NewGuid();
        var groupId = Guid.NewGuid();

        var group = new Group
        {
            Id = groupId,
            Name = "Test Group",
            DefaultCurrency = Currency.USD,
            CreatedById = userId1,
            InviteToken = Guid.NewGuid().ToString("N")
        };

        var member1 = new GroupMember { GroupId = groupId, UserId = userId1 };
        var member2 = new GroupMember { GroupId = groupId, UserId = userId2 };
        group.Members.Add(member1);
        group.Members.Add(member2);

        context.Groups.Add(group);
        await context.SaveChangesAsync();

        // Create a transaction where userId2 owes userId1 $100
        var transaction = new Transaction
        {
            Id = Guid.NewGuid(),
            GroupId = groupId,
            PaidByUserId = userId1,
            TotalAmount = 100m,
            Currency = Currency.USD,
            Category = TransactionCategory.Food,
            Description = "Test expense",
            CreatedAt = DateTime.UtcNow
        };

        var member = new TransactionMember
        {
            TransactionId = transaction.Id,
            UserId = userId2,
            AmountOwed = 100m
        };
        transaction.TransactionMembers.Add(member);

        context.Transactions.Add(transaction);
        await context.SaveChangesAsync();

        return (userId1, userId2, groupId, transaction.Id);
    }

    [Fact]
    public async Task CreateSettlementAsync_WithValidData_CreatesSettlement()
    {
        // Arrange
        var context = GetTestDbContext();
        var service = new SettlementService(new FakeSettlementRepository(context), new FakeGroupLedger(context));
        var (userId1, userId2, groupId, transactionId) = await SetupTestDataAsync(context);

        var dto = new CreateSettlementDto(
            groupId,
            userId2, // payer
            userId1, // payee
            100m,
            Currency.USD,
            "Settled lunch"
        );

        // Act
        var result = await service.CreateSettlementAsync(userId2, dto);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(100m, result.Amount);
        Assert.Equal(userId2, result.PayerUserId);
        Assert.Equal(userId1, result.PayeeUserId);
    }

    [Fact]
    public async Task CreateSettlementAsync_OnlyPayerOrPayeeCanCreate()
    {
        // Arrange
        var context = GetTestDbContext();
        var service = new SettlementService(new FakeSettlementRepository(context), new FakeGroupLedger(context));
        var (userId1, userId2, groupId, _) = await SetupTestDataAsync(context);
        var otherId = Guid.NewGuid();
        context.GroupMembers.Add(new GroupMember { GroupId = groupId, UserId = otherId });
        await context.SaveChangesAsync();
        var dto = new CreateSettlementDto(groupId, userId2, userId1, 40m, Currency.USD);

        // Act & Assert
        await Assert.ThrowsAsync<ValidationException>(() => service.CreateSettlementAsync(otherId, dto));
        Assert.Equal(userId2, (await service.CreateSettlementAsync(userId1, dto)).PayerUserId);
        Assert.Equal(userId2, (await service.CreateSettlementAsync(userId2, dto)).PayerUserId);
    }

    [Fact]
    public async Task CreateSettlementAsync_InvalidCurrency_ThrowsException()
    {
        // Arrange
        var context = GetTestDbContext();
        var service = new SettlementService(new FakeSettlementRepository(context), new FakeGroupLedger(context));
        var (userId1, userId2, groupId, transactionId) = await SetupTestDataAsync(context);

        var dto = new CreateSettlementDto(
            groupId,
            userId2,
            userId1,
            100m,
            Currency.EUR, // Group is USD
            null
        );

        // Act & Assert
        await Assert.ThrowsAsync<ValidationException>(
            () => service.CreateSettlementAsync(userId2, dto)
        );
    }

    [Fact]
    public async Task CreateSettlementAsync_MoreThanStillOwed_ThrowsException()
    {
        // Arrange
        var context = GetTestDbContext();
        var service = new SettlementService(new FakeSettlementRepository(context), new FakeGroupLedger(context));
        var (userId1, userId2, groupId, transactionId) = await SetupTestDataAsync(context);

        // Create first settlement for 60
        var dto1 = new CreateSettlementDto(
            groupId,
            userId2,
            userId1,
            60m,
            Currency.USD,
            null
        );
        await service.CreateSettlementAsync(userId2, dto1);

        // Try to create second settlement for 50 (total would be 110, but only 100 owed)
        var dto2 = new CreateSettlementDto(
            groupId,
            userId2,
            userId1,
            50m,
            Currency.USD,
            null
        );

        // Act & Assert
        await Assert.ThrowsAsync<ValidationException>(
            () => service.CreateSettlementAsync(userId2, dto2)
        );
    }

    [Fact]
    public async Task GetGroupSettlementsAsync_ReturnsAllGroupSettlements()
    {
        // Arrange
        var context = GetTestDbContext();
        var service = new SettlementService(new FakeSettlementRepository(context), new FakeGroupLedger(context));
        var (userId1, userId2, groupId, transactionId) = await SetupTestDataAsync(context);

        var dto1 = new CreateSettlementDto(
            groupId,
            userId2,
            userId1,
            50m,
            Currency.USD,
            null
        );

        var dto2 = new CreateSettlementDto(
            groupId,
            userId2,
            userId1,
            50m,
            Currency.USD,
            null
        );

        await service.CreateSettlementAsync(userId2, dto1);
        await service.CreateSettlementAsync(userId2, dto2);

        // Act
        var result = await service.GetGroupSettlementsAsync(userId1, groupId);

        // Assert
        Assert.Equal(2, result.Count);
    }

    [Fact]
    public async Task GetGroupSettlementsAsync_NonMember_Throws()
    {
        var context = GetTestDbContext();
        var service = new SettlementService(new FakeSettlementRepository(context), new FakeGroupLedger(context));
        var (_, _, groupId, _) = await SetupTestDataAsync(context);
        var outsider = Guid.NewGuid();

        await Assert.ThrowsAsync<NotFoundException>(
            () => service.GetGroupSettlementsAsync(outsider, groupId));
    }

    [Fact]
    public async Task CreateSettlementAsync_PayerAndPayeeSame_Throws()
    {
        var context = GetTestDbContext();
        var service = new SettlementService(new FakeSettlementRepository(context), new FakeGroupLedger(context));
        var (_, userId2, groupId, transactionId) = await SetupTestDataAsync(context);

        var dto = new CreateSettlementDto(
            groupId,
            userId2,
            userId2,
            100m,
            Currency.USD,
            null
        );

        await Assert.ThrowsAsync<ValidationException>(
            () => service.CreateSettlementAsync(userId2, dto));
    }

    [Fact]
    public async Task DeleteSettlementAsync_OnlyPayerOrPayeeCanDelete()
    {
        // Arrange
        var context = GetTestDbContext();
        var service = new SettlementService(new FakeSettlementRepository(context), new FakeGroupLedger(context));
        var (userId1, userId2, groupId, transactionId) = await SetupTestDataAsync(context);

        var dto = new CreateSettlementDto(
            groupId,
            userId2,
            userId1,
            100m,
            Currency.USD,
            null
        );

        var settlement = await service.CreateSettlementAsync(userId2, dto);
        var otherId = Guid.NewGuid();
        context.GroupMembers.Add(new GroupMember { GroupId = groupId, UserId = otherId });
        await context.SaveChangesAsync();

        // Act & Assert
        await Assert.ThrowsAsync<ValidationException>(
            () => service.DeleteSettlementAsync(otherId, settlement)
        );
    }

    [Fact]
    public async Task DeleteSettlementAsync_PayerCanDelete()
    {
        // Arrange
        var context = GetTestDbContext();
        var service = new SettlementService(new FakeSettlementRepository(context), new FakeGroupLedger(context));
        var (userId1, userId2, groupId, transactionId) = await SetupTestDataAsync(context);

        var dto = new CreateSettlementDto(
            groupId,
            userId2,
            userId1,
            100m,
            Currency.USD,
            null
        );

        var settlement = await service.CreateSettlementAsync(userId2, dto);

        // Act
        await service.DeleteSettlementAsync(userId2, settlement);

        // Assert
        var deleted = await context.Settlements.FirstOrDefaultAsync(s => s.Id == settlement.Id);
        Assert.Null(deleted);
    }

    [Fact]
    public async Task UpdateSettlementAsync_OnlyPayerOrPayeeCanUpdate()
    {
        // Arrange
        var context = GetTestDbContext();
        var service = new SettlementService(new FakeSettlementRepository(context), new FakeGroupLedger(context));
        var (userId1, userId2, groupId, transactionId) = await SetupTestDataAsync(context);

        var dto = new CreateSettlementDto(
            groupId,
            userId2,
            userId1,
            100m,
            Currency.USD,
            "Original note"
        );

        var settlement = await service.CreateSettlementAsync(userId2, dto);

        var updateDto = new SettlementResponseDto(
            settlement.Id,
            settlement.GroupId,
            settlement.PayerUserId,
            settlement.PayeeUserId,
            settlement.Amount,
            settlement.Currency,
            settlement.CreatedAt,
            "Updated note"
        );

        // Act & Assert
        var otherId = Guid.NewGuid();
        context.GroupMembers.Add(new GroupMember { GroupId = groupId, UserId = otherId });
        await context.SaveChangesAsync();
        await Assert.ThrowsAsync<ValidationException>(
            () => service.UpdateSettlementAsync(otherId, updateDto)
        );
        await service.UpdateSettlementAsync(userId1, updateDto);
        Assert.Equal("Updated note", (await context.Settlements.SingleAsync()).note);
    }

    [Fact]
    public async Task UpdateSettlementAsync_PayerCanUpdate()
    {
        // Arrange
        var context = GetTestDbContext();
        var service = new SettlementService(new FakeSettlementRepository(context), new FakeGroupLedger(context));
        var (userId1, userId2, groupId, transactionId) = await SetupTestDataAsync(context);

        var dto = new CreateSettlementDto(
            groupId,
            userId2,
            userId1,
            100m,
            Currency.USD,
            "Original note"
        );

        var settlement = await service.CreateSettlementAsync(userId2, dto);

        var updateDto = new SettlementResponseDto(
            settlement.Id,
            settlement.GroupId,
            settlement.PayerUserId,
            settlement.PayeeUserId,
            settlement.Amount,
            settlement.Currency,
            settlement.CreatedAt,
            "Updated note"
        );

        // Act
        await service.UpdateSettlementAsync(userId2, updateDto);

        // Assert - verify the update persisted
        var updated = await context.Settlements.FirstOrDefaultAsync(s => s.Id == settlement.Id);
        Assert.NotNull(updated);
        Assert.Equal("Updated note", updated.note);
    }

}
