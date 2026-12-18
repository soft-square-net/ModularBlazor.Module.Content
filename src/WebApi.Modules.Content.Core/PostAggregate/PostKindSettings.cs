using System.Text.Json;

namespace soft.square.net.WebApi.Modules.Content.Core.PostAggregate;

/// <summary>
/// A post kind's settings as a content type in the tenant: whether the site has a list page of its posts, what the type is
/// called in each language, and which presses offer it. One row per kind; a kind without a row has no list page, no names
/// of its own and is offered by every press. The kind itself is DynamicFields' root post field.
/// </summary>
public sealed class PostKindSettings : AggregateRoot<int>, ITenantOwned
{
    public const int MaxNames = 32;
    public const int MaxNameLength = 100;
    public const int MaxPresses = 200;

    private PostKindSettings() { } // EF Core

    public string TenantId { get; set; } = "";
    /// <summary>The kind: a DynamicFields root post field key.</summary>
    public string Kind { get; private set; } = "";
    /// <summary>The site lists the kind's posts at <c>/{language}/{UrlPrefix}</c>.</summary>
    public bool ListPage { get; private set; }
    /// <summary>The kind's URL prefix as DynamicFields had it when the settings were saved; empty when it had none.</summary>
    public string UrlPrefix { get; private set; } = "";
    public string NamesJson { get; private set; } = "{}";
    public string PressIdsJson { get; private set; } = "[]";
    public string UpdatedBy { get; private set; } = "";
    public DateTimeOffset UpdatedAt { get; private set; }
    public int Version { get; private set; }

    /// <summary>The type's name by language (lower case, as the site's subfolders: <c>ar</c>, <c>en-gb</c>).</summary>
    public IReadOnlyDictionary<string, string> Names => JsonSerializer.Deserialize<Dictionary<string, string>>(NamesJson) ?? [];

    /// <summary>The presses that offer the kind; empty: every press.</summary>
    public IReadOnlyList<string> PressIds => JsonSerializer.Deserialize<List<string>>(PressIdsJson) ?? [];

    public bool OfferedBy(string pressId) => PressIds is { Count: 0 } presses || PressIds.Contains(pressId, StringComparer.Ordinal);

    public static PostKindSettings Create(string kind) => new() { Kind = PostKinds.Require(kind) };

    /// <summary>Sets every setting; a domain error when a language, a name or a prefix is not one. Blank names are left out.</summary>
    public void Set(bool listPage, IReadOnlyDictionary<string, string>? names, string? urlPrefix, IEnumerable<string>? pressIds,
        string by, DateTimeOffset now)
    {
        var kept = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (language, name) in names ?? new Dictionary<string, string>())
        {
            var code = (language ?? "").Trim();
            if (!PostTranslationRules.IsLanguage(code)) throw new DomainException(Texts.T("'{0}' is not a culture such as ar, en or en-GB.", language));
            if (string.IsNullOrWhiteSpace(name)) continue;
            if (name.Trim().Length > MaxNameLength) throw new DomainException(Texts.T("A content type's name has at most {0} characters.", MaxNameLength));
            kept[code.ToLowerInvariant()] = name.Trim();
        }
        if (kept.Count > MaxNames) throw new DomainException(Texts.T("A content type has names in at most {0} languages.", MaxNames));
        var presses = (pressIds ?? []).Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()).Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal).ToList();
        if (presses.Count > MaxPresses) throw new DomainException(Texts.T("A content type names at most {0} presses.", MaxPresses));

        var prefix = (urlPrefix ?? "").Trim().Trim('/');
        if (prefix.Length > 0 && !UrlPrefixes.IsValid(prefix)) prefix = "";
        if (listPage && prefix.Length == 0)
            throw new DomainException(Texts.T("A list page needs the kind's URL prefix: set it on the field in Dynamic Fields."));

        ListPage = listPage;
        UrlPrefix = prefix;
        NamesJson = JsonSerializer.Serialize(kept);
        PressIdsJson = JsonSerializer.Serialize(presses);
        UpdatedBy = by;
        UpdatedAt = now;
        Version++;
    }
}
