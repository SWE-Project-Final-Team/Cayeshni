using Cayeshni.Application.Common.Exceptions;
using Cayeshni.Domain.Entities;

namespace Cayeshni.Application.Common;

/// <summary>
/// The one membership check for everything that belongs to a group.
/// People outside a group get the same answer as for a group that does not exist.
/// </summary>
public static class GroupAccess
{
    public static bool HasMember(this Group group, Guid userId) =>
        group.Members.Any(m => m.UserId == userId);

    public static Group RequireMember(this Group? group, Guid groupId, Guid userId)
    {
        if (group is null || !group.HasMember(userId))
            throw new NotFoundException(nameof(Group), groupId);

        return group;
    }
}
