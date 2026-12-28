using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Posts;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.UseCases;

/// <summary>The languages a tenant wants posts translated into, and which of them a post still lacks.</summary>
public sealed class MissingLanguages
{
    [Fact]
    public void A_tenant_gets_its_own_list_else_the_star_list_else_nothing()
    {
        var options = new ContentOptions { TranslateInto = "alfajr=en|fr, *=de" };

        options.TranslateIntoOf("alfajr").ShouldBe(["en", "fr"]);
        options.TranslateIntoOf("ALFAJR").ShouldBe(["en", "fr"]);
        options.TranslateIntoOf("acme").ShouldBe(["de"]);
        new ContentOptions().TranslateIntoOf("acme").ShouldBeEmpty();
        new ContentOptions { TranslateInto = "acme=en|not a tag|en" }.TranslateIntoOf("acme").ShouldBe(["en"]);
    }

    [Fact]
    public void A_post_lacks_the_wanted_languages_it_is_not_written_in_and_has_no_translation_of()
    {
        PostDetails.Missing(["ar", "en", "fr"], "ar", ["en-GB"]).ShouldBe(["fr"]);
        PostDetails.Missing(["en"], "en-US", []).ShouldBeEmpty();
        PostDetails.Missing([], "ar", []).ShouldBeEmpty();
    }
}
