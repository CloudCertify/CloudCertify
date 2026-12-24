using API.Entities;

namespace API.Tests.Entities;

public class LanguageCodeTests
{
    [Theory]
    [InlineData(Language.EnUs, "en-US")]
    [InlineData(Language.PtBr, "pt-BR")]
    public void Tag_RoundTripsThePersistedLanguage(Language language, string tag)
    {
        Assert.Equal(tag, LanguageCode.ToTag(language));
        Assert.Equal(language, LanguageCode.FromTag(tag));
    }
}
