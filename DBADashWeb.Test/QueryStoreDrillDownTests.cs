using DBADashGUI.CustomReports;
using DBADashWeb.Components;
using DBADashWeb.Data;
using DBADashWeb.Reports;
using DBADashWeb.Security;
using DBADashWeb.Tree;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using System.Data;
using System.Security.Claims;

namespace DBADashWeb.Test;

/// <summary>What is opened from Top Queries is under it, so that the instance isn't asked for the same again</summary>
[TestClass]
public class QueryStoreDrillDownTests
{
    private static DataTable Queries()
    {
        var table = new DataTable();
        table.Columns.Add("DB", typeof(string));
        table.Columns.Add("query_id", typeof(long));
        table.Columns.Add("query_hash", typeof(byte[]));
        table.Columns.Add("object_name", typeof(string));
        table.Rows.Add("Sales", 11L, new byte[] { 1, 2, 3, 4, 5, 6, 7, 0xAB }, "Orders_Get");
        table.Rows.Add("Sales", 12L, new byte[] { 1, 2, 3, 4, 5, 6, 7, 0xAB }, "");
        table.Rows.Add("Stock", 11L, new byte[] { 8, 2, 3, 4, 5, 6, 7, 8 }, "");
        return table;
    }

    [TestMethod]
    public async Task DrillDowns_LeaveTheListAsItIs()
    {
        var host = new Host();
        var page = await OpenAsync(host);
        Assert.AreEqual(1, host.Reads);
        Assert.HasCount(1, Reports(page));
        Assert.IsEmpty(Current(page));

        await ClickAsync(page, "12");
        await host.MovedAsync();
        Assert.HasCount(2, Reports(page));
        Assert.IsTrue(page.Elements().Any(e => e.Name == "h2" && e.Text.EndsWith("Sales | 12", StringComparison.Ordinal)));
        StringAssert.Contains(Current(page).Single(), "12");

        // Another takes its place.  The same ID in another database is another query
        await ClickAsync(page, "11", 1);
        await host.MovedAsync();
        Assert.HasCount(2, Reports(page));
        StringAssert.Contains(Current(page).Single(), "Stock");

        await host.GoAsync(1);
        Assert.IsTrue(page.Elements().Any(e => e.Name == "h2" && e.Text.EndsWith("Sales | 12", StringComparison.Ordinal)), "Back is to the one before");

        await page.ClickAsync("Close");
        await host.MovedAsync();
        Assert.HasCount(1, Reports(page));
        Assert.IsEmpty(Current(page));

        await host.GoAsync(0);
        Assert.HasCount(1, Reports(page));
        Assert.AreEqual(1, host.Reads, "The list was only read when it was opened");
    }

    [TestMethod]
    public async Task Hash_MarksAllTheRowsThatHaveIt()
    {
        var host = new Host();
        var page = await OpenAsync(host);
        await ClickAsync(page, "0x01020304050607AB");
        await host.MovedAsync();
        Assert.HasCount(2, Current(page));
        Assert.AreEqual(1, host.Reads);
    }

    [TestMethod]
    public async Task Refresh_IsUpToNowForOnlyWhatIsUnderTheList()
    {
        var host = new Host();
        var page = await OpenAsync(host);
        var opened = host.Scope;
        await ClickAsync(page, "12");
        await host.MovedAsync();
        Assert.AreEqual(opened, Under().Scope, "The same dates as the list it was opened from");

        host.Later();
        await RefreshUnderAsync();
        Assert.AreEqual(host.ScopeNow(), Under().Scope);
        Assert.AreEqual(opened, page.Components<ReportView>()[0].Scope);
        Assert.AreEqual(1, host.Reads, "The list isn't read again");

        // Another is opened from the list, so has its dates
        await ClickAsync(page, "11");
        await host.MovedAsync();
        Assert.AreEqual(opened, Under().Scope);

        // The page's dates are for all of it
        await RefreshUnderAsync();
        host.Later();
        host.Scope = host.ScopeNow();
        await host.Render();
        await Task.Delay(100);
        Assert.AreEqual(host.Scope, Under().Scope);
        Assert.AreEqual(2, host.Reads);

        ReportView Under() => page.Components<ReportView>()[1];
        async Task RefreshUnderAsync()
        {
            await page.SendAsync(page.Elements().Last(e => e.Name == "button" && e.Text.Trim() == "Refresh"), "onclick", new MouseEventArgs());
            await Task.Delay(100);
        }
    }

    private static List<TestPage.Element> Reports(TestPage page) => page.Elements().Where(e => e.Name == "article").ToList();
    private static List<string> Current(TestPage page) => page.Elements().Where(e => e.Name == "tr" && e.Attributes.GetValueOrDefault("class") as string == "current").Select(e => e.Text).ToList();
    private static Task ClickAsync(TestPage page, string link, int which = 0) => page.SendAsync(page.Elements().Where(e => e.Name == "button" && e.Attributes.GetValueOrDefault("class") as string == "link" && e.Text.Trim() == link).ElementAt(which), "onclick", new MouseEventArgs());

    private static async Task<TestPage> OpenAsync(Host host)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection([new("ConnectionStrings:Repository", "Server=.;Database=None;Integrated Security=true")]).Build();
        var access = new TestAccess();
        var page = await TestPage.OpenAsync<HostPage>(services => services.AddSingleton(host).AddSingleton<IConfiguration>(configuration).AddSingleton<IJSRuntime>(new Browser()).AddSingleton<NavigationManager>(host.Address)
            .AddSingleton<AuthenticationStateProvider>(new Nobody()).AddSingleton<IAccessStore>(access).AddSingleton(TestAccess.Resolver(access)).AddSingleton(TimeProvider.System)
            .AddSingleton<RepositoryConnections>().AddSingleton<InstanceScopes>().AddSingleton<WorkLimits>().AddSingleton<AvailableActions>().AddSingleton<RecentCollections>().AddSingleton<ServiceMessages>().AddSingleton<ChangeLog>()
            .AddSingleton<DrawingQueue>().AddSingleton<UserSession>().AddSingleton<Repository>().AddSingleton<InstanceMessenger>().AddSingleton<PageScript>().AddSingleton<GridLayouts>().AddSingleton<PageErrors>()
            .AddSingleton<CollectionRuns>().AddSingleton<ChangeRuns>().AddSingleton<ReportCatalogue>().AddSingleton<ReportRunner>());
        for (var i = 0; i < 100 && !page.Elements().Any(e => e.Name == "td"); i++) await Task.Delay(20);
        return page;
    }

    /// <summary>The page that the report is in, and the browser's history</summary>
    private sealed class Host
    {
        private readonly List<string> keys = [string.Empty];
        private readonly ReportScope first;

        public Host()
        {
            Address = new Navigation(this);
            var top = QueryStoreReports.TopQueries;
            Request = new ReportRequest(new WebReport
            {
                ReportName = top.ReportName, ProcedureName = top.ProcedureName, QualifiedProcedureName = string.Empty, SchemaName = string.Empty, Params = top.Params, Pickers = top.Pickers, OpensUnder = top.OpensUnder, Behaviour = top.Behaviour, CustomReportResults = top.CustomReportResults,
                Read = (_, _, _, _) =>
                {
                    Reads++;
                    return Task.FromResult(Queries());
                }
            });
            var root = TreeBuilder.Build("DBADashDB", [new InstanceRow(1, "SQL1", "SQL1", false) { MajorVersion = 16, CanRead = true }], []);
            Scope = new ReportScope(root.Children.Single(c => c.Kind == NodeKind.Instance), DateTime.UtcNow.AddHours(-1), DateTime.UtcNow, TimeZoneInfo.Utc) { AppliesTo = (_, _) => true };
            first = Scope;
        }

        public int Reads { get; private set; }
        public Navigation Address { get; }
        public ReportRequest Request { get; }
        public ReportScope Scope { get; set; }
        private TimeSpan later;
        public void Later() => later += TimeSpan.FromMinutes(5);
        public ReportScope ScopeNow() => first with { FromUtc = first.FromUtc + later, ToUtc = first.ToUtc + later };
        public PageHistory History { get; } = new();
        public Func<Task> Render { get; set; } = null!;

        public void Add(string key) => keys.Add(key);

        /// <summary>The browser is where it was asked to go</summary>
        public Task MovedAsync() => GoAsync(keys.Count - 1);

        public async Task GoAsync(int entry)
        {
            History.Open(keys[entry].Length == 0 ? null : keys[entry]);
            await Render();
            await Task.Delay(100); // For what is under it to have been asked for
        }
    }

    private sealed class Navigation : NavigationManager
    {
        private readonly Host host;

        public Navigation(Host host)
        {
            this.host = host;
            Initialize("https://localhost/", "https://localhost/");
        }

        protected override void NavigateToCore(string uri, NavigationOptions options) => host.Add(options.HistoryEntryState!);
    }

    private sealed class HostPage : ComponentBase
    {
        [Inject] public Host Host { get; set; } = null!;

        protected override void OnInitialized() => Host.Render = () => InvokeAsync(StateHasChanged);

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<ReportView>(0);
            builder.AddComponentParameter(1, nameof(ReportView.Request), Host.Request);
            builder.AddComponentParameter(2, nameof(ReportView.Scope), Host.Scope);
            builder.AddComponentParameter(3, nameof(ReportView.History), Host.History);
            builder.AddComponentParameter(4, nameof(ReportView.Entry), Host.History.Current);
            builder.AddComponentParameter(5, nameof(ReportView.ScopeNow), (Func<ReportScope>)Host.ScopeNow);
            builder.CloseComponent();
        }
    }

    private sealed class Nobody : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(new ClaimsPrincipal()));
    }

    private sealed class Browser : IJSRuntime, IJSObjectReference
    {
        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => ValueTask.FromResult((T)(identifier switch { "import" => this, "watchSize" => ChartSpace.Default, _ => (object?)null })!);
        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken token, object?[]? args) => InvokeAsync<T>(identifier, args);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
