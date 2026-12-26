using System.Globalization;
using API.Services;

namespace API.Tests.Services;

public class EmailNormalizerTests
{
    [Fact]
    public void Normalize_TrimsAndLowerCases_InAnyServerCulture()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            // Turkish lower-cases "I" to a dotless "ı", which would store a different address.
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");

            Assert.Equal("info@x.com", EmailNormalizer.Normalize("  INFO@X.com "));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }
}
