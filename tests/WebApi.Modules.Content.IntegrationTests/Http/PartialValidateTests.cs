using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using soft.square.net.Content.Contracts;
using soft.square.net.DynamicFields.Contracts;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Content.Core.PostAggregate;
using soft.square.net.WebApi.Modules.Content.Infrastructure.Http;
using soft.square.net.WebApi.Modules.Content.UseCases;
using soft.square.net.WebApi.Modules.Content.UseCases.Validation;

namespace soft.square.net.WebApi.Modules.Content.IntegrationTests.Http;

/// <summary>
/// Proposal #24: a whole-tree check sends only what changed since DynamicFields last checked the post
/// (<c>validate-partial</c>), and its problems are the same as a full check's. DynamicFields is simulated
/// (<see cref="SimulatedDynamicFields"/>): it keeps the subtrees it checked by <see cref="ContentHash"/>, rebuilds a partial
/// tree from them, and runs the same checks (values of each node, and tree rules that depend on the place) as for a full one,
/// answering the partial issues in another order, as DynamicFields may.
/// </summary>
[Collection(nameof(PartialValidateTests))] // the validator remembers an older DynamicFields for a while (static)
public sealed class PartialValidateTests : IDisposable
{
    private readonly SimulatedDynamicFields _df = new();
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public PartialValidateTests() => DynamicFieldsContentValidator.ResetPartialSupport();

    public void Dispose() => DynamicFieldsContentValidator.ResetPartialSupport();

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    /// <summary>Problems compared by value, their args too (a record compares a dictionary by reference).</summary>
    private static string Same(IReadOnlyList<ContentProblem> problems) => JsonSerializer.Serialize(problems);

    private DynamicFieldsContentValidator Validator()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers[TenancyNames.Header] = "acme";
        return new DynamicFieldsContentValidator(new HttpClient(_df), new HttpContextAccessor { HttpContext = context },
            Substitute.For<ITenantContext>(), Options.Create(new ContentOptions { ApiBaseUrl = "http://gateway:5080/" }));
    }

    // ---- the hash Content computes is DynamicFields' (docs/partial-validate.md's vectors), through Content's own types

    [Fact]
    public void ContentsTreeHashesAsDynamicFieldsDocuments()
    {
        var paragraph = new PostNode("n1", PostKinds.News, "block.paragraph", 1, Json("""{"text":"<p>Hi</p>","b":[1.50,true,null]}"""),
            Json("""{"align":"center"}"""), []);
        var document = new PostDocument("post.news", 1, Json("""{"headline":"Ünïcode \"q\"\n"}"""), Json("null"), [paragraph]);

        var subtrees = ContentHash.Subtrees(DynamicFieldsContentValidator.Tree(document));

        subtrees["/children/0"].ShouldBe("df1c550218e6dcb8898cfb024512f224d26294fc537c72cc20bfa6f82405da0f");
        subtrees[""].ShouldBe("f725177802a7aaf4dde9f995773a13fc1377838024c19082e18edead9779e377");
    }

    [Fact]
    public void AStoredDocumentKeepsItsHash()
    {
        // The post's document goes to the database as JSON and back: numbers keep their text and key order does not count.
        var document = Samples.News(new Random(4));
        var stored = JsonSerializer.Deserialize<PostDocument>(JsonSerializer.Serialize(document, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        ContentHash.Of(DynamicFieldsContentValidator.Tree(stored)).ShouldBe(ContentHash.Of(DynamicFieldsContentValidator.Tree(document)));
    }

    // ---- what is sent

    [Fact]
    public async Task WithNoBaselineTheWholeTreeGoesToValidatePartial()
    {
        var document = Samples.News(new Random(1));

        var check = await Validator().CheckTreeAsync(document, null, Ct);

        var call = _df.Calls.ShouldHaveSingleItem();
        call.Path.ShouldBe(DynamicFieldsContentValidator.PartialPath);
        call.Query.ShouldBe("?publish=true");
        call.Stubs.ShouldBe(0);
        call.Full.ShouldBe(Samples.Count(document));
        check.Checked!.SchemaVersion.ShouldBe(document.SchemaVersion);
        check.Checked.Hashes.ToHashSet().ShouldBe(ContentHash.Subtrees(DynamicFieldsContentValidator.Tree(document)).Values.ToHashSet());
    }

    [Fact]
    public async Task AnUnchangedTreeIsOneStub()
    {
        var document = Samples.News(new Random(2));
        var first = await Validator().CheckTreeAsync(document, null, Ct);

        var second = await Validator().CheckTreeAsync(document, first.Checked, Ct);

        _df.Calls[1].ShouldSatisfyAllConditions(c => c.Stubs.ShouldBe(1), c => c.Full.ShouldBe(0));
        Same(second.Problems).ShouldBe(Same(first.Problems));
    }

    [Fact]
    public async Task OneChangedParagraphSendsItAndItsAncestorsOnly()
    {
        var document = Samples.News(new Random(3));
        var first = await Validator().CheckTreeAsync(document, null, Ct);
        var body = document.Children.First(c => c.SchemaId == "block.body");
        var edited = document with
        {
            Children = [.. document.Children.Select(c => c != body ? c : body with
            {
                Children = [.. body.Children.Select((p, i) => i != 0 ? p : p with { Content = Json("""{"text":"changed"}""") })]
            })]
        };

        await Validator().CheckTreeAsync(edited, first.Checked, Ct);

        var call = _df.Calls[1];
        call.Full.ShouldBe(3); // the root, the body and the paragraph
        call.Stubs.ShouldBe(document.Children.Count - 1 + body.Children.Count - 1);
    }

    [Fact]
    public async Task AnotherRootFieldVersionIsNoBaseline()
    {
        var document = Samples.News(new Random(5));
        var first = await Validator().CheckTreeAsync(document, null, Ct);

        await Validator().CheckTreeAsync(document with { SchemaVersion = document.SchemaVersion + 1 }, first.Checked, Ct);

        _df.Calls[1].Stubs.ShouldBe(0);
    }

    [Fact]
    public async Task StubsDynamicFieldsLostAreSentAgainInFull()
    {
        var document = Samples.News(new Random(6));
        var first = await Validator().CheckTreeAsync(document, null, Ct);
        _df.Forget(); // a restart, another replica, its store's limit

        var again = await Validator().CheckTreeAsync(document, first.Checked, Ct);

        _df.Calls.Count.ShouldBe(3);
        _df.Calls[1].Stubs.ShouldBe(1);
        _df.Calls[2].ShouldSatisfyAllConditions(c => c.Path.ShouldBe(DynamicFieldsContentValidator.PartialPath), c => c.Stubs.ShouldBe(0));
        Same(again.Problems).ShouldBe(Same(first.Problems));
        again.Checked.ShouldNotBeNull();
    }

    [Fact]
    public async Task AnOlderDynamicFieldsIsCheckedWithValidateAndAskedAgainLater()
    {
        _df.Partial = false;
        var document = Samples.News(new Random(7));

        var check = await Validator().CheckTreeAsync(document, null, Ct);
        var later = await Validator().CheckTreeAsync(document, null, Ct);

        check.Checked.ShouldBeNull();
        Same(check.Problems).ShouldBe(Same(await Validator().ValidateTreeAsync(document, Ct)));
        Same(later.Problems).ShouldBe(Same(check.Problems));
        _df.Calls.Select(c => c.Path).ShouldBe([DynamicFieldsContentValidator.PartialPath, DynamicFieldsContentValidator.TreePath,
            DynamicFieldsContentValidator.TreePath, DynamicFieldsContentValidator.TreePath]); // asked once, then remembered
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.BadGateway)]
    public async Task AFailedPartialAnswerIsUnavailable(HttpStatusCode status)
    {
        _df.Status = status;

        await Should.ThrowAsync<ContentValidatorUnavailableException>(() => Validator().CheckTreeAsync(Samples.News(new Random(8)), null, Ct));
    }

    // ---- partial and full give the same problems

    [Theory]
    [InlineData("news")]
    [InlineData("article")]
    [InlineData("gallery")]
    public async Task PartialAndFullGiveTheSameProblemsOverRandomEdits(string kind)
    {
        for (var seed = 1; seed <= 40; seed++)
        {
            var random = new Random(seed);
            var document = Samples.Of(kind, random);
            CheckedTree? baseline = null;
            for (var step = 0; step < 12; step++)
            {
                var partial = await Validator().CheckTreeAsync(document, baseline, Ct);
                var full = await Validator().ValidateTreeAsync(document, Ct);

                Same(partial.Problems).ShouldBe(Same(full), $"{kind}, seed {seed}, step {step}");
                _df.LastHash.ShouldBe(ContentHash.Of(DynamicFieldsContentValidator.Tree(document))); // DynamicFields' hash is ours
                baseline = partial.Checked;
                if (random.Next(6) == 0) _df.Forget();
                document = Samples.Edit(document, random);
            }
        }
        _df.Calls.Where(c => c.Path == DynamicFieldsContentValidator.PartialPath).Sum(c => c.Stubs).ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task TheProblemsAreOrderedByPlace()
    {
        var problems = await Validator().ValidateTreeAsync(new PostDocument("post.news", 1, Json("{}"), Json("{}"),
            [.. Enumerable.Range(0, 12).Select(i => new PostNode($"p{i}", PostKinds.News, "block.paragraph", 1, Json("{}"), Json("{}"), []))]), Ct);

        problems.Select(p => p.Path).ShouldBe(["/children/0/content/text", "/children/1/content/text", "/children/2/content/text",
            "/children/3/content/text", "/children/4/content/text", "/children/5/content/text", "/children/6/content/text",
            "/children/7/content/text", "/children/8/content/text", "/children/9/content/text", "/children/10/content/text",
            "/children/11/content/text", "/content/headline"]);
    }

    /// <summary>Trees of the sample kinds (news with a body, a plain article, a gallery of images), and random one-node edits.</summary>
    private static class Samples
    {
        private static int _ids;

        public static PostDocument Of(string kind, Random random) => kind switch
        {
            "news" => News(random),
            "article" => new PostDocument("post.article", 2, Root(random), Json("""{"layout":"wide"}"""),
                [.. Enumerable.Range(0, random.Next(1, 5)).Select(_ => Paragraph(random))]),
            _ => new PostDocument("post.gallery", 1, Root(random), Json("{}"),
                [.. Enumerable.Range(0, random.Next(1, 5)).Select(_ => Image(random, withCaption: random.Next(2) == 0))])
        };

        public static PostDocument News(Random random) =>
            new("post.news", 1, Root(random), Json("{}"),
            [
                new PostNode(Id(), PostKinds.News, "block.body", 1, Json("{}"), Json("{}"),
                    [.. Enumerable.Range(0, random.Next(1, 6)).Select(_ => Paragraph(random))]),
                Image(random, withCaption: true),
                Paragraph(random)
            ]);

        public static int Count(PostDocument document) => 1 + document.Children.Sum(Count);

        private static int Count(PostNode node) => 1 + node.Children.Sum(Count);

        private static JsonElement Root(Random random) =>
            random.Next(4) == 0 ? Json("{}") : Json($$"""{"headline":"Story {{random.Next(100)}}","rank":1.50}""");

        private static string Id() => $"n{Interlocked.Increment(ref _ids)}";

        private static PostNode Paragraph(Random random) =>
            new(Id(), PostKinds.News, "block.paragraph", 1, Text(random), random.Next(3) == 0 ? Json("""{"align":"center"}""") : Json("{}"), []);

        private static PostNode Image(Random random, bool withCaption) =>
            new(Id(), PostKinds.News, "block.image", 2, random.Next(4) == 0 ? Json("""{"src":""}""") : Json($$"""{"src":"asset_{{random.Next(50)}}"}"""),
                Json("{}"), withCaption ? [Paragraph(random)] : []);

        private static JsonElement Text(Random random) =>
            random.Next(4) == 0 ? Json("""{"text":""}""") : Json($$"""{"text":"<p>{{random.Next(1000)}}</p>"}""");

        /// <summary>One random edit: a node's values, a node added, removed or moved, or the root's values.</summary>
        public static PostDocument Edit(PostDocument document, Random random)
        {
            var children = document.Children.ToList();
            switch (random.Next(6))
            {
                case 0:
                    return document with { Content = Root(random) };
                case 1 when children.Count > 1:
                    children.RemoveAt(random.Next(children.Count));
                    return document with { Children = children };
                case 2:
                    children.Insert(random.Next(children.Count + 1), random.Next(2) == 0 ? Paragraph(random) : Image(random, random.Next(2) == 0));
                    return document with { Children = children };
                case 3 when children.Count > 1:
                    var moved = children[random.Next(children.Count)];
                    children.Remove(moved);
                    children.Insert(random.Next(children.Count + 1), moved);
                    return document with { Children = children };
                case 4 when children.Count > 1:
                    // the same node id twice (a tree rule), or a paragraph moved under an image (a rule of its place)
                    var i = random.Next(children.Count);
                    children[i] = random.Next(2) == 0 ? children[i] with { NodeId = children[(i + 1) % children.Count].NodeId }
                        : children[i] with { Children = [.. children[i].Children, Paragraph(random)] };
                    return document with { Children = children };
                default:
                    var at = random.Next(children.Count);
                    children[at] = EditDeep(children[at], random);
                    return document with { Children = children };
            }
        }

        private static PostNode EditDeep(PostNode node, Random random)
        {
            if (node.Children.Count > 0 && random.Next(3) > 0)
            {
                var children = node.Children.ToList();
                var at = random.Next(children.Count);
                children[at] = EditDeep(children[at], random);
                return node with { Children = children };
            }
            return node.SchemaId == "block.image"
                ? node with { Content = random.Next(2) == 0 ? Json("""{"src":""}""") : Json($$"""{"src":"asset_{{random.Next(50)}}"}""") }
                : node with { Content = Text(random) };
        }
    }

    /// <summary>
    /// DynamicFields' validate, validate-partial in memory. The checks: a root needs a headline; a paragraph its text; an
    /// image its src; a body at least one child (tree rules); a node id is used once in the tree; a paragraph may sit under
    /// an image only as its first child (its caption). A partial answer lists its issues in reverse.
    /// </summary>
    private sealed class SimulatedDynamicFields : HttpMessageHandler
    {
        private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
        private readonly Dictionary<string, ContentNode> _checked = new(StringComparer.Ordinal);

        public bool Partial { get; set; } = true;
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public string? LastHash { get; private set; }
        public List<(string Path, string Query, int Full, int Stubs)> Calls { get; } = [];

        public void Forget() => _checked.Clear();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.GetValues(TenancyNames.Header).Single().ShouldBe("acme");
            var path = request.RequestUri!.AbsolutePath;
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            if (Status != HttpStatusCode.OK) return new HttpResponseMessage(Status);
            if (path == DynamicFieldsContentValidator.TreePath)
            {
                var tree = JsonSerializer.Deserialize<ContentTree>(body, Web)!;
                Calls.Add((path, request.RequestUri.Query, Count(tree.Root), 0));
                var issues = Check(tree.Root);
                return Answer(new ContentReport(issues.Count == 0, issues, []));
            }
            if (path != DynamicFieldsContentValidator.PartialPath) return new HttpResponseMessage(HttpStatusCode.NotFound);

            var partial = JsonSerializer.Deserialize<PartialTree>(body, Web)!;
            var (full, stubs) = Count(partial.Root);
            Calls.Add((path, request.RequestUri.Query, full, stubs));
            if (!Partial) return new HttpResponseMessage(HttpStatusCode.NotFound); // an older DynamicFields: no such route
            var missing = new List<string>();
            var root = Resolve(partial.Root, "", missing);
            if (missing.Count > 0) return Answer(new PartialContentReport(false, [], [], missing, null));
            ContentHash.Walk(root!, "", (_, node, hash) => _checked[hash] = node);
            LastHash = ContentHash.Of(root!);
            var found = Check(root!);
            found.Reverse();
            return Answer(new PartialContentReport(found.Count == 0, found, [], [], LastHash));
        }

        private static HttpResponseMessage Answer(object report) =>
            new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(report, Web), Encoding.UTF8, "application/json") };

        private static int Count(ContentNode node) => 1 + node.Children.Sum(Count);

        private static (int Full, int Stubs) Count(PartialNode node)
        {
            if (node.Hash is not null) return (0, 1);
            var (full, stubs) = (1, 0);
            foreach (var child in node.Children ?? [])
            {
                var (f, s) = Count(child);
                (full, stubs) = (full + f, stubs + s);
            }
            return (full, stubs);
        }

        private ContentNode? Resolve(PartialNode node, string pointer, List<string> missing)
        {
            if (node.Hash is { } hash)
            {
                if (_checked.TryGetValue(hash, out var known)) return known;
                missing.Add(pointer);
                return null;
            }
            var children = (node.Children ?? []).Select((c, i) => Resolve(c, $"{pointer}/children/{i}", missing)).ToList();
            return new ContentNode(node.Field!, node.FieldVersion ?? 0, node.Content ?? Json("null"), node.Style ?? Json("null"),
                [.. children.Select(c => c!)], node.NodeId);
        }

        private static List<ContentIssue> Check(ContentNode root)
        {
            var issues = new List<ContentIssue>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            Visit(root, "", null, 0);
            return issues;

            void Visit(ContentNode node, string pointer, ContentNode? parent, int index)
            {
                switch (node.Field)
                {
                    case "block.paragraph" when Text(node, "text") is null:
                        issues.Add(new ContentIssue(pointer + "/content/text", "Text is required.", "required", null));
                        break;
                    case "block.image" when Text(node, "src") is null:
                        issues.Add(new ContentIssue(pointer + "/content/src", "Image is required.", "required", null));
                        break;
                    case "block.body" when node.Children.Count == 0:
                        issues.Add(new ContentIssue(pointer + "/children", "A body needs a paragraph.", "min-children", null));
                        break;
                }
                if (parent is null && Text(node, "headline") is null)
                    issues.Add(new ContentIssue("/content/headline", "Headline is required.", "required", null));
                if (parent?.Field == "block.image" && index > 0)
                    issues.Add(new ContentIssue(pointer, "Only a caption may sit under an image.", "not-allowed-here", null));
                if (node.NodeId is { } id && !ids.Add(id))
                    issues.Add(new ContentIssue(pointer + "/nodeId", $"Node id '{id}' is used twice.", "duplicate-id",
                        new Dictionary<string, string> { ["id"] = id }));
                for (var i = 0; i < node.Children.Count; i++) Visit(node.Children[i], $"{pointer}/children/{i}", node, i);
            }
        }

        private static string? Text(ContentNode node, string key) =>
            node.Content.ValueKind == JsonValueKind.Object && node.Content.TryGetProperty(key, out var v) && v.GetString() is { Length: > 0 } s ? s : null;
    }
}
