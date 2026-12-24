using API.Entities;
using API.Services;

namespace API.Tests.Services;

public class LanguageResolverTests
{
    [Theory]
    [InlineData("en-US,en;q=0.9,pt-BR;q=0.8", Language.EnUs)] // what browsers send
    [InlineData("en;q=0.5, pt-BR;q=0.9", Language.PtBr)] // quality order beats listing order
    [InlineData("fr-FR,PT;q=0.5", Language.PtBr)]        // unsupported first choice skipped, any case
    public void Resolve_HonorsQualityLists(string header, Language expected)
    {
        Assert.Equal(expected, LanguageResolver.Resolve(header));
    }

    [Theory]
    [InlineData("garbage;;;")]
    [InlineData(null)]
    public void Resolve_UnknownOrMissing_FallsBackToEnUs(string? header)
    {
        Assert.Equal(Language.EnUs, LanguageResolver.Resolve(header));
    }
}
