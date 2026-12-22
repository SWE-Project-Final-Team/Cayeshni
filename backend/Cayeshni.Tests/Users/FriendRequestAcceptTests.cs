using Cayeshni.Application.Common.Exceptions;
using Cayeshni.Application.Features.Friends;
using Cayeshni.Domain.Entities;
using Cayeshni.Domain.Enums;
using Cayeshni.Tests.Auth;
using Cayeshni.Tests.TestDoubles;

namespace Cayeshni.Tests.Users;

public class FriendRequestAcceptTests
{
    [Fact]
    public async Task OnlyTheReceiver_CanAccept()
    {
        await using var db = AuthTestHelpers.CreateContext();
        var service = new FriendService(new FakeFriendRepository(db), e => e?.ToUpperInvariant(), new FakeFileStorageService());
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid() }.Order().ToArray();
        var (sender, receiver) = (ids[0], ids[1]);
        var friendship = new Friendship
        {
            UserIdA = sender,
            UserIdB = receiver,
            SenderId = sender,
            Status = FriendshipStatus.Pending
        };
        db.Add(friendship);
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<NotFoundException>(() => service.AcceptRequestAsync(sender, receiver));
        Assert.Equal(FriendshipStatus.Pending, friendship.Status);

        await service.AcceptRequestAsync(receiver, sender);
        Assert.Equal(FriendshipStatus.Friends, friendship.Status);

        await Assert.ThrowsAsync<NotFoundException>(() => service.AcceptRequestAsync(receiver, sender));
    }
}
