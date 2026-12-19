using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace Workbench;

public partial class QueueView
{
    [Parameter, EditorRequired] public Requests Data { get; set; } = default!;
    [Parameter, EditorRequired] public string Page { get; set; } = "";
    [Parameter] public string Query { get; set; } = "";
    [Parameter] public DateTime Updated { get; set; }
    [Parameter] public HashSet<int> Findings { get; set; } = [];
    [Parameter] public bool Recorded { get; set; }
    [Parameter] public EventCallback<int> Open { get; set; }
    [Parameter] public string DisplayName { get; set; } = "";

    private const string Current = "My current work";
    private static readonly (string Label, string Icon, Color Color)[] Tiles =
    [
        (Current, Icons.Material.Outlined.WorkOutline, Color.Primary),
        ("Overdue", Icons.Material.Outlined.Schedule, Color.Error),
        ("Peer review", Icons.Material.Outlined.RateReview, Color.Secondary),
        ("Findings", Icons.Material.Outlined.Flag, Color.Warning)
    ];

    private MudDataGrid<Request>? grid;
    private string scope = Current;
    private string system = "";
    private string status = "";
    private bool programmerOnly;
    private (string Page, string Query, Requests Data) previous;

    private string ActiveQueue => Page == "Dashboard" ? scope : Page;
    private string RequestCount => FilteredRows.Count() is 1 ? "1 request" : $"{FilteredRows.Count()} requests";
    private string QueueHeading => Page == "Dashboard" ? scope : "Requests";
    private bool IsCurrentWork => ActiveQueue is Current or "Overdue";
    private bool ShowsRole => IsCurrentWork || ActiveQueue == "Associated with me";
    private string IdentityLabel => !string.Equals(DisplayName, Data.UserName, StringComparison.OrdinalIgnoreCase)
        ? $"{DisplayName} · ACRS sample user {Data.UserName}"
        : DisplayName;
    private string SearchTerm => Query.Trim().Replace("EWCR ", "", StringComparison.OrdinalIgnoreCase).TrimStart('#');
    private IEnumerable<string> Systems => Data.All.Select(request => request.SystemName).Where(value => value.Length > 0).Distinct().Order();
    private IEnumerable<string> Statuses => Data.All.Select(request => request.Status).Where(value => value.Length > 0).Distinct().Order();

    private IEnumerable<Request> FilteredRows => RequestsFor(ActiveQueue).Where(request =>
        (system.Length == 0 || request.SystemName == system) &&
        (status.Length == 0 || request.Status == status) &&
        (!IsCurrentWork || !programmerOnly || ActiveAssignments(request).Any(assignment =>
            string.Equals(assignment.Role, "Programmer", StringComparison.OrdinalIgnoreCase))) &&
        $"{request.Id} {request.Title} {request.Developer} {request.Status} {request.SystemName} {request.Role} {request.Description}"
            .Contains(SearchTerm, StringComparison.OrdinalIgnoreCase));

    protected override void OnParametersSet()
    {
        if (previous == (Page, Query, Data))
            return;

        previous = (Page, Query, Data);
        scope = Current;
        system = status = "";
        programmerOnly = false;
    }

    private IEnumerable<Assignment> ActiveAssignments(Request request) =>
        request.Assignments.Where(assignment => assignment.Current &&
            string.Equals(assignment.UserName, Data.UserName, StringComparison.OrdinalIgnoreCase));

    private IEnumerable<Request> CurrentWork => Data.ActiveWork;

    private IEnumerable<Request> RequestsFor(string name) => name switch
    {
        Current => CurrentWork,
        "Overdue" => CurrentWork.Where(IsLate),
        "Associated with me" => Data.AssociatedWork,
        "Peer review" => Data.PeerReviewQueue,
        "Findings" => Data.Fixture.Where(request => Findings.Contains(request.Id)),
        "Recently viewed" => Data.RecentlyViewed.Select(viewed => viewed.Request),
        "Search" => Data.All,
        _ => Data.Fixture
    };

    private string MyRoles(Request request)
    {
        var assignments = IsCurrentWork ? ActiveAssignments(request) : request.Assignments.Where(assignment =>
            string.Equals(assignment.UserName, Data.UserName, StringComparison.OrdinalIgnoreCase));
        return string.Join(", ", assignments.Select(assignment =>
            IsCurrentWork || assignment.Current ? assignment.Role : $"{assignment.Role} (past)").Distinct());
    }

    private bool IsLate(Request request) =>
        !request.Closed && request.Implemented is null && request.Target < Data.Today.Date;

    private static Color StatusColor(Request request) => request.Closed ? Color.Success :
        request.PeerReview ? Color.Secondary :
        request.Status.Contains("Progress", StringComparison.OrdinalIgnoreCase) ? Color.Info : Color.Default;

    private Task<GridData<Request>> LoadRows(GridState<Request> state, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var rows = FilteredRows.ToArray();
        IEnumerable<Request> sorted = rows;
        var sort = state.SortDefinitions.FirstOrDefault();
        if (sort is not null)
        {
            sorted = sort.Descending
                ? sorted.OrderByDescending(sort.SortFunc, sort.Comparer).ThenBy(request => request.Id)
                : sorted.OrderBy(sort.SortFunc, sort.Comparer).ThenBy(request => request.Id);
        }

        return Task.FromResult(new GridData<Request>
        {
            Items = sorted.Skip(state.Page * state.PageSize).Take(state.PageSize).ToArray(),
            TotalItems = rows.Length
        });
    }

    private Task ChooseScope(string value)
    {
        scope = value;
        return ResetFilters();
    }

    private Task SelectSystem(string value)
    {
        system = value ?? "";
        return ReloadFromStart();
    }

    private Task SelectStatus(string value)
    {
        status = value ?? "";
        return ReloadFromStart();
    }

    private Task SelectRole(bool value)
    {
        programmerOnly = value;
        return ReloadFromStart();
    }

    private Task ResetFilters()
    {
        system = status = "";
        programmerOnly = false;
        return ReloadFromStart();
    }

    private Task ReloadFromStart()
    {
        if (grid is null)
            return Task.CompletedTask;
        if (grid.CurrentPage == 0)
            return grid.ReloadServerData();

        grid.NavigateTo(MudBlazor.Page.First);
        return Task.CompletedTask;
    }
}
