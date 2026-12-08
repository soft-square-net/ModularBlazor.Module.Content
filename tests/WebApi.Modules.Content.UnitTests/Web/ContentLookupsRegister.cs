using System.Linq.Expressions;
using soft.square.net.WebApi.Contracts.Lookups;
using soft.square.net.WebApi.Modules.Content.Core.CategoryAggregate;
using soft.square.net.WebApi.Modules.Content.Core.PressAggregate;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Content.Web.Lookups;

namespace soft.square.net.WebApi.Modules.Content.UnitTests.Web;

/// <summary>
/// The declarations of <c>content.presses</c>, <c>content.categories</c> and <c>content.posts</c>. The host's engine (search, paging, take + 1, keys) is the platform's and
/// is tested there; here: what Content declares, and that its expressions read the right fields.
/// </summary>
public sealed class ContentLookupsRegister
{
    private readonly Recorder _lookups = new();

    public ContentLookupsRegister() => new ContentLookups().Register(_lookups);

    [Fact]
    public void DeclaresThePressesCategoriesAndPostsLookups() =>
        _lookups.Definitions.Select(d => d.Name).ShouldBe(["presses", "categories", "posts"]);

    [Fact]
    public void DeclaresThePressesLookup()
    {
        var presses = Lookup("presses");
        presses.Entity.ShouldBe(typeof(Press));
        presses.SearchOn.ShouldBe(["Name", "Id"]);
        presses.Parent.ShouldBeNull();
        presses.Filters.ShouldBeEmpty();
        // Public taxonomy, like categories: a signed-in user, no permission.
        presses.Permission.ShouldBeNull();
        presses.Label.ShouldBe("Presses");
        // A press has one name: no Arabic text.
        presses.CultureTexts.ShouldBeEmpty();

        var daily = Press.Create("daily", "The Daily");
        presses.Key!.Compile().DynamicInvoke(daily).ShouldBe("daily");
        presses.Text!.Compile().DynamicInvoke(daily).ShouldBe("The Daily");
        presses.Order!.Compile().DynamicInvoke(daily).ShouldBe("The Daily");
    }

    [Fact]
    public void DeclaresTheCategoriesLookup()
    {
        var categories = Lookup("categories");
        categories.Entity.ShouldBe(typeof(Category));
        categories.SearchOn.ShouldBe(["NameEn", "NameAr", "Id"]);
        categories.Parent.ShouldBe("PressId");
        categories.Filters.ShouldBe(["PressId"]);
        // The press is picked from content.presses (a cascade).
        categories.ValueLookups["PressId"].ShouldBe("content.presses");
        categories.Columns.ShouldBe(["PressId", "NameEn", "NameAr"]);
        // Like GET /categories: a signed-in user, no permission.
        categories.Permission.ShouldBeNull();
        categories.Label.ShouldBe("Categories");
    }

    [Fact]
    public void TheKeyIsTheIdAndTheTextIsTheName()
    {
        var categories = Lookup("categories");
        var sports = Category.Create("ahram-sports", "ahram", "Sports", "رياضة");

        categories.Key!.Compile().DynamicInvoke(sports).ShouldBe("ahram-sports");
        categories.Text!.Compile().DynamicInvoke(sports).ShouldBe("Sports");
        categories.CultureTexts["ar"].Compile().DynamicInvoke(sports).ShouldBe("رياضة");
        categories.Order!.Compile().DynamicInvoke(sports).ShouldBe("Sports");
    }

    [Fact]
    public void DeclaresThePostsLookup()
    {
        var posts = Lookup("posts");
        posts.Entity.ShouldBe(typeof(PostLookupRow));
        posts.SearchOn.ShouldBe(["Title", "PublicId"]);
        posts.Parent.ShouldBeNull();
        posts.Filters.ShouldBe(["Kind", "CategoryId", "Language", "PublishedAt"]);
        posts.ValueLookups["Kind"].ShouldBe("dynamicfields.post-kinds");
        posts.ValueLookups["CategoryId"].ShouldBe("content.categories");
        posts.ValueLookups["Language"].ShouldBeNull();
        posts.ValueLookups["PublishedAt"].ShouldBeNull();
        posts.Columns.ShouldBe(["PublicId", "PublishedAt", "Live"]);
        // Live posts are public; a gone one shows only what readers once got.
        posts.Permission.ShouldBeNull();
        posts.HasSource.ShouldBeTrue();
        posts.Descending.ShouldBeTrue(); // newest first
    }

    [Fact]
    public void ThePostsPickerHasArabicLabelsAndShortensThePublicId()
    {
        var posts = Lookup("posts");
        // Every filter and column has an Arabic label, so the picker shows no English field names in Arabic.
        foreach (var field in posts.Filters.Concat(posts.Columns))
            posts.FieldLabels.ShouldContainKey((field, "ar"));
        posts.FieldLabels[("PublishedAt", "ar")].ShouldBe("تاريخ النشر");
        // Columns that are not filters get an English label too (else the property name shows).
        posts.FieldLabels[("PublicId", "en")].ShouldBe("Public id");
        posts.FieldLabels[("Live", "en")].ShouldBe("Live");
        posts.ColumnDisplays["PublicId"].ShouldBe(LookupColumnDisplay.Id);
    }

    [Fact]
    public void APostIsItsIdAndItsHeadlineAndAGoneOneIsMarked()
    {
        var posts = Lookup("posts");
        var live = new PostLookupRow { Id = 7, Title = "Budget passes", PublishedAt = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), Live = true };
        var gone = new PostLookupRow { Id = 8, Title = "الميزانية", Live = false };

        posts.Key!.Compile().DynamicInvoke(live).ShouldBe(7);
        posts.Text!.Compile().DynamicInvoke(live).ShouldBe("Budget passes");
        posts.CultureTexts["ar"].Compile().DynamicInvoke(live).ShouldBe("Budget passes");
        posts.Text!.Compile().DynamicInvoke(gone).ShouldBe("الميزانية (unpublished)");
        posts.CultureTexts["ar"].Compile().DynamicInvoke(gone).ShouldBe("الميزانية (غير منشور)");
        posts.Order!.Compile().DynamicInvoke(live).ShouldBe(live.PublishedAt);
    }

    [Theory]
    [InlineData("/api/content/lookups/posts", true)]
    [InlineData("/api/content/lookups/posts/", true)]
    [InlineData("/api/content/lookups/POSTS/query", true)]
    [InlineData("/api/content/lookups/posts/keys", false)]
    [InlineData("/api/dynamicfields/documents/validate", false)] // another module's in-process resolve
    [InlineData(null, false)]
    public void OnlySearchAndQueryListLivePostsOnly(string? path, bool liveOnly) =>
        ContentLookups.ListsOnlyLive(path).ShouldBe(liveOnly);

    private Definition Lookup(string name) => _lookups.Definitions.Single(d => d.Name == name);

    public sealed class Definition(string name, Type entity)
    {
        public string Name { get; } = name;
        public Type Entity { get; } = entity;
        public LambdaExpression? Key { get; set; }
        public LambdaExpression? Text { get; set; }
        public LambdaExpression? Order { get; set; }
        public bool Descending { get; set; }
        public Dictionary<string, LambdaExpression> CultureTexts { get; } = [];
        public Dictionary<string, string?> ValueLookups { get; } = [];
        public bool HasSource { get; set; }
        public string[] SearchOn { get; set; } = [];
        public string? Parent { get; set; }
        public List<string> Filters { get; } = [];
        public string[] Columns { get; set; } = [];
        public Dictionary<(string Property, string Culture), string> FieldLabels { get; } = [];
        public Dictionary<string, string> ColumnDisplays { get; } = [];
        public string? Permission { get; set; }
        public string? Label { get; set; }
    }

    /// <summary>Records the builder calls (the host's builder is internal to the platform).</summary>
    private sealed class Recorder : ILookupBuilder
    {
        public List<Definition> Definitions { get; } = [];

        public ILookupDefinitionBuilder<T> For<T>(string name) where T : class
        {
            var definition = new Definition(name, typeof(T));
            Definitions.Add(definition);
            return new Builder<T>(definition);
        }
    }

    private sealed class Builder<T>(Definition d) : ILookupDefinitionBuilder<T> where T : class
    {
        public ILookupDefinitionBuilder<T> Key<TKey>(Expression<Func<T, TKey>> key) { d.Key = key; return this; }
        public ILookupDefinitionBuilder<T> Text(Expression<Func<T, string>> text) { d.Text = text; return this; }
        public ILookupDefinitionBuilder<T> Text(string culture, Expression<Func<T, string>> text) { d.CultureTexts[culture] = text; return this; }
        public ILookupDefinitionBuilder<T> TextField(string property) => this;
        public ILookupDefinitionBuilder<T> Render(Func<LookupItem, string> render) => this;
        public ILookupDefinitionBuilder<T> SearchOn(params string[] properties) { d.SearchOn = properties; return this; }
        public ILookupDefinitionBuilder<T> Where(Expression<Func<T, bool>> predicate) => this;
        public ILookupDefinitionBuilder<T> OrderBy<TValue>(Expression<Func<T, TValue>> order, bool descending = false) { d.Order = order; d.Descending = descending; return this; }
        public ILookupDefinitionBuilder<T> ParentField(string property) { d.Parent = property; return this; }
        public ILookupDefinitionBuilder<T> Hierarchy(string parentProperty, string? leafProperty = null) => this;
        public ILookupDefinitionBuilder<T> FilterOn(string property, string? label = null, string? valueLookup = null) { d.Filters.Add(property); d.ValueLookups[property] = valueLookup; return this; }
        public ILookupDefinitionBuilder<T> Columns(params string[] properties) { d.Columns = properties; return this; }
        public ILookupDefinitionBuilder<T> FieldLabel(string property, string culture, string label) { d.FieldLabels[(property, culture)] = label; return this; }
        public ILookupDefinitionBuilder<T> ColumnDisplay(string property, string display) { d.ColumnDisplays[property] = display; return this; }
        public ILookupDefinitionBuilder<T> Permission(string permission) { d.Permission = permission; return this; }
        public ILookupDefinitionBuilder<T> Label(string label, string? description = null) { d.Label = label; return this; }
        public ILookupDefinitionBuilder<T> Source(Func<IServiceProvider, IQueryable<T>> source) { d.HasSource = true; return this; }
    }
}
