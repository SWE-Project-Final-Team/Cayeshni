using System.Globalization;
using Cayeshni.Domain.Utilities;

namespace Cayeshni.Tests.Domain;

public class MoneyRulesTests
{
    [Theory]
    [InlineData("0.01", true)]
    [InlineData("10", true)]
    [InlineData("10.500", true)]
    [InlineData("9999999999999999.99", true)]
    [InlineData("0", false)]
    [InlineData("-1", false)]
    [InlineData("10.005", false)]
    [InlineData("10000000000000000", false)]
    public void IsValidAmount_FollowsTheRules(string amount, bool expected) =>
        Assert.Equal(expected, MoneyRules.IsValidAmount(decimal.Parse(amount, CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData("0", true)]
    [InlineData("33.34", true)]
    [InlineData("-0.01", false)]
    [InlineData("33.333", false)]
    public void IsValidShare_AllowsZero(string amount, bool expected) =>
        Assert.Equal(expected, MoneyRules.IsValidShare(decimal.Parse(amount, CultureInfo.InvariantCulture)));
}
