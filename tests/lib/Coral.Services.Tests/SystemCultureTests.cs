using System.Globalization;
using Coral.Configuration;
using Xunit;

namespace Coral.Services.Tests;

public class SystemCultureTests
{
    [Theory]
    [InlineData("nb-NO", new[] { "Abba", "Zed", "Ørsted", "ålesund" })]
    [InlineData("en-US", new[] { "Abba", "ålesund", "Ørsted", "Zed" })]
    public void Names_FollowTheSystemsAlphabet(string culture, string[] expected)
    {
        var before = SystemCulture.Current;
        SystemCulture.Current = CultureInfo.GetCultureInfo(culture);
        try
        {
            Assert.Equal(expected, new[] { "Zed", "ålesund", "Abba", "Ørsted" }.Order(SystemCulture.Names));
        }
        finally
        {
            SystemCulture.Current = before;
        }
    }
}
