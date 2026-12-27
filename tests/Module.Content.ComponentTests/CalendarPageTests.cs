using soft.square.net.Module.Content.Pages;
using soft.square.net.WebApi.Modules.Content.Client;

namespace soft.square.net.Module.Content.ComponentTests;

/// <summary>The editorial calendar page: the month's days, a mark for each post on its own day, and the month buttons.</summary>
public sealed class CalendarPageTests : ContentPageHost
{
    private static CalendarEntry Entry(int id, DateTimeOffset at, string kind) => new()
    {
        Id = id, Title = $"Post {id}", PostKind = "post.article", CategoryId = "local", State = kind == "published" ? PostState.Published : PostState.Scheduled,
        At = at, Event = kind,
    };

    private readonly List<string> _queries = [];

    private void Calendar(params CalendarEntry[] entries) => Api.Answer(HttpMethod.Get, "api/content/posts/calendar", request =>
    {
        _queries.Add(request.RequestUri!.Query);
        return FakeContentApi.Ok(entries);
    });

    [Fact]
    public void Each_post_is_marked_on_its_own_day_as_published_or_due_out()
    {
        var today = DateTime.Today;
        var noon = new DateTimeOffset(today.AddHours(12));
        Calendar(Entry(1, noon, "published"), Entry(2, noon, "scheduled"));

        var page = Render<Calendar>();

        var day = page.Find($"[data-day='{today:yyyy-MM-dd}']");
        day.QuerySelectorAll("a[data-event=published]").Length.ShouldBe(1);
        day.QuerySelectorAll("a[data-event=scheduled]").Length.ShouldBe(1);
        day.QuerySelector("a[data-event=published]")!.GetAttribute("href").ShouldBe("contents/posts/1");
        page.FindAll("[role=columnheader]").Count.ShouldBe(7);
    }

    [Fact]
    public void The_next_month_button_asks_for_the_next_range()
    {
        Calendar();
        var page = Render<Calendar>();
        var title = page.Find("#ct-cal-title").TextContent;

        page.Find("#ct-cal-next").Click();

        page.Find("#ct-cal-title").TextContent.ShouldNotBe(title);
        _queries.Count.ShouldBe(2);
        _queries[1].ShouldNotBe(_queries[0]);
    }

    [Fact]
    public void In_Arabic_the_week_starts_on_Saturday()
    {
        Calendar();
        var before = System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture = new System.Globalization.CultureInfo("ar-EG");
        try
        {
            var page = Render<Calendar>();

            var first = page.FindAll("[role=columnheader]")[0].TextContent;
            first.ShouldBe(System.Globalization.CultureInfo.CurrentUICulture.DateTimeFormat.DayNames[(int)DayOfWeek.Saturday]);
            var firstDay = DateOnly.ParseExact(page.FindAll("[role=gridcell]")[0].GetAttribute("data-day")!, "yyyy-MM-dd");
            firstDay.DayOfWeek.ShouldBe(DayOfWeek.Saturday);
        }
        finally { System.Globalization.CultureInfo.CurrentUICulture = before; }
    }
}
