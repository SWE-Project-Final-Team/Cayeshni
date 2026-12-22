using Cayeshni.Application.Features.Transactions;
using Cayeshni.Application.Common.Exceptions;
using Cayeshni.Domain.Entities;
using Cayeshni.Domain.Enums;
using Cayeshni.Domain.Utilities;
using Cayeshni.Infrastructure.Identity;
using Cayeshni.Infrastructure.Persistence;
using Cayeshni.Tests.TestDoubles;
using Microsoft.EntityFrameworkCore;

namespace Cayeshni.Tests.Transactions;

public class TransactionServiceTests
{
    private AppDbContext GetTestDbContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;

        return new AppDbContext(options);
    }

    private static void SeedUser(AppDbContext context, Guid id, string email, string name)
    {
        context.Users.Add(new AppUser
        {
            Id = id,
            UserName = email,
            NormalizedUserName = email.ToUpperInvariant(),
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            Name = name,
            SecurityStamp = Guid.NewGuid().ToString(),
            EmailConfirmed = true,
        });
    }

    private async Task<(Guid UserId, Guid GroupId)> SetupTestDataAsync(AppDbContext context)
    {
        var userId = Guid.NewGuid();
        var groupId = Guid.NewGuid();

        SeedUser(context, userId, "owner@test.com", "Test Owner");

        var group = new Group
        {
            Id = groupId,
            Name = "Test Group",
            DefaultCurrency = Currency.USD,
            CreatedById = userId,
            InviteToken = InviteTokenGenerator.GenerateToken(groupId)
        };

        var member = new GroupMember { GroupId = groupId, UserId = userId };
        group.Members.Add(member);

        context.Groups.Add(group);
        await context.SaveChangesAsync();

        return (userId, groupId);
    }

    [Fact]
    public async Task CreateTransactionAsync_WithValidData_CreatesTransaction()
    {
        // Arrange
        var context = GetTestDbContext();
        var service = new TransactionService(new FakeTransactionRepository(context), new FakeGroupLedger(context));
        var (userId, groupId) = await SetupTestDataAsync(context);
        
        var memberId = Guid.NewGuid();
        var member = new GroupMember { GroupId = groupId, UserId = memberId };
        context.GroupMembers.Add(member);
        await context.SaveChangesAsync();

        var dto = new CreateTransactionDto(
            groupId,
            100m,
            Currency.USD,
            TransactionCategory.Food,
            "Lunch",
            new List<TransactionMemberDto> { new(memberId, 100m) }
        );

        // Act
        var result = await service.CreateTransactionAsync(userId, dto);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(100m, result.TotalAmount);
        Assert.Equal("Lunch", result.Description);
        Assert.Equal(userId, result.PaidByUserId);
        Assert.Equal("Test Owner", result.PaidByDisplayName);
    }

    [Fact]
    public async Task CreateTransactionAsync_WithMembers_CreatesSplits()
    {
        // Arrange
        var context = GetTestDbContext();
        var service = new TransactionService(new FakeTransactionRepository(context), new FakeGroupLedger(context));
        var (userId, groupId) = await SetupTestDataAsync(context);
        
        var memberId = Guid.NewGuid();
        var member = new GroupMember { GroupId = groupId, UserId = memberId };
        context.GroupMembers.Add(member);
        await context.SaveChangesAsync();

        var dto = new CreateTransactionDto(
            groupId,
            100m,
            Currency.USD,
            TransactionCategory.Food,
            "Dinner",
            new List<TransactionMemberDto>
            {
                new(memberId, 100m)
            }
        );

        // Act
        var result = await service.CreateTransactionAsync(userId, dto);

        // Assert
        Assert.Single(result.Members);
        Assert.Equal(memberId, result.Members[0].UserId);
        Assert.Equal(100m, result.Members[0].AmountOwed);
    }

    [Fact]
    public async Task CreateTransactionAsync_InvalidCurrency_ThrowsException()
    {
        // Arrange
        var context = GetTestDbContext();
        var service = new TransactionService(new FakeTransactionRepository(context), new FakeGroupLedger(context));
        var (userId, groupId) = await SetupTestDataAsync(context);

        var memberId = Guid.NewGuid();
        var member = new GroupMember { GroupId = groupId, UserId = memberId };
        context.GroupMembers.Add(member);
        await context.SaveChangesAsync();

        var dto = new CreateTransactionDto(
            groupId,
            100m,
            Currency.EUR, // Group is USD
            TransactionCategory.Food,
            "Dinner",
            new List<TransactionMemberDto> { new(memberId, 100m) }
        );

        // Act & Assert
        await Assert.ThrowsAsync<ValidationException>(
            () => service.CreateTransactionAsync(userId, dto)
        );
    }

    [Fact]
    public async Task CreateTransactionAsync_UserNotInGroup_ThrowsException()
    {
        // Arrange
        var context = GetTestDbContext();
        var service = new TransactionService(new FakeTransactionRepository(context), new FakeGroupLedger(context));
        var userId = Guid.NewGuid();
        var groupId = Guid.NewGuid();

        var group = new Group
        {
            Id = groupId,
            Name = "Test Group",
            DefaultCurrency = Currency.USD,
            CreatedById = Guid.NewGuid(),
            InviteToken = InviteTokenGenerator.GenerateToken(groupId)
        };
        context.Groups.Add(group);
        await context.SaveChangesAsync();

        var dto = new CreateTransactionDto(groupId, 100m, Currency.USD, TransactionCategory.Food, null, null);

        // Act & Assert
        await Assert.ThrowsAsync<NotFoundException>(
            () => service.CreateTransactionAsync(userId, dto)
        );
    }

    [Fact]
    public async Task CreateTransactionAsync_MemberSplitNotEqualTotal_ThrowsException()
    {
        // Arrange
        var context = GetTestDbContext();
        var service = new TransactionService(new FakeTransactionRepository(context), new FakeGroupLedger(context));
        var (userId, groupId) = await SetupTestDataAsync(context);

        var memberId = Guid.NewGuid();
        var member = new GroupMember { GroupId = groupId, UserId = memberId };
        context.GroupMembers.Add(member);
        await context.SaveChangesAsync();

        var dto = new CreateTransactionDto(
            groupId,
            100m,
            Currency.USD,
            TransactionCategory.Food,
            "Dinner",
            new List<TransactionMemberDto>
            {
                new(memberId, 50m) // Total is 100 but member only owes 50
            }
        );

        // Act & Assert
        await Assert.ThrowsAsync<ValidationException>(
            () => service.CreateTransactionAsync(userId, dto)
        );
    }

    [Fact]
    public async Task GetGroupTransactionsAsync_ReturnsAllGroupTransactions()
    {
        // Arrange
        var context = GetTestDbContext();
        var service = new TransactionService(new FakeTransactionRepository(context), new FakeGroupLedger(context));
        var (userId, groupId) = await SetupTestDataAsync(context);

        var memberId = Guid.NewGuid();
        var member = new GroupMember { GroupId = groupId, UserId = memberId };
        context.GroupMembers.Add(member);
        await context.SaveChangesAsync();

        var trans1 = new CreateTransactionDto(
            groupId,
            100m,
            Currency.USD,
            TransactionCategory.Food,
            "Food",
            new List<TransactionMemberDto> { new(memberId, 100m) }
        );
        var trans2 = new CreateTransactionDto(
            groupId,
            50m,
            Currency.USD,
            TransactionCategory.Transport,
            "Uber",
            new List<TransactionMemberDto> { new(memberId, 50m) }
        );

        await service.CreateTransactionAsync(userId, trans1);
        await service.CreateTransactionAsync(userId, trans2);

        // Act
        var result = await service.GetGroupTransactionsAsync(userId, groupId);

        // Assert
        Assert.Equal(2, result.Count);
        Assert.All(result, (t) => Assert.Equal("Test Owner", t.PaidByDisplayName));
    }

    [Fact]
    public async Task DeleteTransactionAsync_OnlyPayerCanDelete()
    {
        // Arrange
        var context = GetTestDbContext();
        var service = new TransactionService(new FakeTransactionRepository(context), new FakeGroupLedger(context));
        var (userId, groupId) = await SetupTestDataAsync(context);

        var memberId = Guid.NewGuid();
        var member = new GroupMember { GroupId = groupId, UserId = memberId };
        context.GroupMembers.Add(member);
        await context.SaveChangesAsync();

        var dto = new CreateTransactionDto(
            groupId,
            100m,
            Currency.USD,
            TransactionCategory.Food,
            "Dinner",
            new List<TransactionMemberDto> { new(memberId, 100m) }
        );
        var transaction = await service.CreateTransactionAsync(userId, dto);

        // Act & Assert
        await Assert.ThrowsAsync<ValidationException>(
            () => service.DeleteTransactionAsync(memberId, transaction.Id)
        );
    }

}
