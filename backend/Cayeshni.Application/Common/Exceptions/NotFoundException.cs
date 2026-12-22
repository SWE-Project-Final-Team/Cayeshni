namespace Cayeshni.Application.Common.Exceptions;

/// <summary>The message is shown to people, so it uses plain words and never contains the id.</summary>
public class NotFoundException : Exception
{
    public NotFoundException(string name, object key)
        : base(MessageFor(name))
    {
        Name = name;
        Key = key;
    }

    /// <summary>What was looked for, for logs and debugging.</summary>
    public string Name { get; }
    public object Key { get; }

    private static string MessageFor(string name) => name switch
    {
        "Group" => "We couldn't find this group. Check the link, or ask a member to invite you.",
        "Transaction" => "We couldn't find this expense.",
        "Settlement" => "We couldn't find this payment.",
        "User" or "AppUser" => "We couldn't find this person.",
        "Friendship" => "We couldn't find this friend or friend request.",
        "Notification" => "We couldn't find this invitation.",
        _ => "We couldn't find what you were looking for."
    };
}
