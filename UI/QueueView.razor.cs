using Microsoft.AspNetCore.Components;
using System.Globalization;
using MudBlazor;

namespace Workbench;

public partial class QueueView
{
    [Inject] private ISnackbar Snackbar { get; set; } = default!;

    [Parameter, EditorRequired] public Requests Data { get; set; } = default!;
    [Parameter, EditorRequired] public string Page { get; set; } = "";
    /// <summary>Requests this user opened in the Workbench (see <see cref="ViewHistory"/>), merged into Recently viewed.</summary>
    [Parameter] public IReadOnlyList<ViewHistory.Entry> Viewed { get; set; } = [];
    [Parameter] public string Query { get; set; } = "";
    [Parameter] public DateTime Updated { get; set; }
    [Parameter] public HashSet<int> Findings { get; set; } = [];
    [Parameter] public bool Recorded { get; set; }
    [Parameter] public EventCallback<int> Open { get; set; }
    [Parameter] public string DisplayName { get; set; } = "";

    private const string Current = "My current work";
    private const string AllValues = "*";
    private static readonly (string Label, string Icon, Color Color)[] Tiles =
    [
        (Current, Icons.Material.Outlined.WorkOutline, Color.Primary),
        ("Overdue", Icons.Material.Outlined.Schedule, Color.Error),
        ("Due in 7 days", Icons.Material.Outlined.EventAvailable, Color.Warning),
        ("Peer review", Icons.Material.Outlined.RateReview, Color.Secondary),
        ("Findings", Icons.Material.Outlined.Flag, Color.Info)
    ];

    private MudDataGrid<QueueRow>? grid;
    private string scope = Current;
    private string system = AllValues;
    private string status = AllValues;
    private string search = "";
    private string role = AllValues;
    private string due = AllValues;
    private string developer = AllValues;
    private bool compact;
    private int total;
    private (string Page, string Query, Requests Data) previous;

    private string ActiveQueue => Page == "Dashboard" ? scope : Page;
    private string RequestCount => (total is 1 ? "1 request" : $"{total} requests") +
        (ActiveQueue == "Recently viewed" ? " · opened in ACRS or this Workbench, newest first" : "");
    private string QueueHeading => Page == "Dashboard" ? scope : "Requests";
    private bool IsCurrentWork => ActiveQueue is Current or "Overdue" or "Due in 7 days";
    private bool ShowsRole => IsCurrentWork || ActiveQueue == "Associated with me";
    private string IdentityNote => !string.Equals(DisplayName, Data.UserName, StringComparison.OrdinalIgnoreCase)
        ? $" (ACRS user {Data.UserName})"
        : "";
    private string SearchTerm => search.Trim().Replace("EWCR ", "", StringComparison.OrdinalIgnoreCase).TrimStart('#');
    private bool HasFilters => system != AllValues || status != AllValues || role != AllValues || due != AllValues || developer != AllValues || search.Length > 0 ||
        (grid?.FilterDefinitions.Count ?? 0) > 0;

    private IEnumerable<QueueRow> FilteredRows => RequestsFor(ActiveQueue).Select(ToRow).Where(row =>
        (system == AllValues || row.System == system) &&
        (status == AllValues || row.Status == status) &&
        (!ShowsRole || role == AllValues || row.Roles.Contains(role, StringComparer.OrdinalIgnoreCase)) &&
        (ShowsRole || developer == AllValues || row.Developer == developer) &&
        MatchesDue(row) &&
        $"{row.Id} {row.Title} {row.Developer} {row.Status} {row.System} {row.MyRole} {row.Description} {TargetText(row.Target)}"
            .Contains(SearchTerm, StringComparison.OrdinalIgnoreCase));

    public static readonly string[] DueChoices = ["Overdue", "Due in 7 days", "Due in 30 days", "No target date"];

    // Quick-filter choices come from this queue's own rows (not the whole ACRS list), with how many rows each matches,
    // so no choice leads to an empty list.
    private QueueRow[] QueueRows => RequestsFor(ActiveQueue).Select(ToRow).ToArray();
    private IReadOnlyList<(string Value, int Count)> Roles => Choices(QueueRows.SelectMany(row => row.Roles.Distinct()));
    private IReadOnlyList<(string Value, int Count)> Developers => Choices(QueueRows.Select(row => row.Developer));
    private IReadOnlyList<(string Value, int Count)> Systems => Choices(QueueRows.Select(row => row.System));
    private IReadOnlyList<(string Value, int Count)> Statuses => Choices(QueueRows.Select(row => row.Status));
    private IReadOnlyList<(string Value, int Count)> Dues
    {
        get
        {
            var rows = QueueRows;
            return DueChoices.Select(choice => (choice, rows.Count(row => MatchesDue(row, choice)))).Where(pair => pair.Item2 > 0).ToArray();
        }
    }

    private static IReadOnlyList<(string Value, int Count)> Choices(IEnumerable<string> values) =>
        values.Where(value => value.Length > 0).GroupBy(value => value).OrderBy(group => group.Key, StringComparer.CurrentCultureIgnoreCase)
            .Select(group => (group.Key, group.Count())).ToArray();

    private static string TileClass(bool selected, bool empty) =>
        selected ? "queue-tile queue-tile-selected" : empty ? "queue-tile queue-tile-empty" : "queue-tile";

    private static string TargetText(DateTime? target) => target?.ToString("MMM d, yyyy", CultureInfo.InvariantCulture) ?? "";

    private bool MatchesDue(QueueRow row) => MatchesDue(row, due);

    private bool MatchesDue(QueueRow row, string choice) => choice switch
    {
        "Overdue" => row.Late,
        "Due in 7 days" => row.Target is { } target && target.Date >= Data.Today.Date && target.Date <= Data.Today.Date.AddDays(7),
        "Due in 30 days" => row.Target is { } target && target.Date >= Data.Today.Date && target.Date <= Data.Today.Date.AddDays(30),
        "No target date" => row.Target is null,
        _ => true
    };

    protected override void OnParametersSet()
    {
        if (previous == (Page, Query, Data))
            return;

        var queryChanged = previous.Query != Query;
        previous = (Page, Query, Data);
        scope = Current;
        system = status = AllValues;
        role = due = developer = AllValues;
        if (queryChanged || previous.Page != Page)
            search = Query;
    }

    private IEnumerable<Assignment> ActiveAssignments(Request request) =>
        request.Assignments.Where(assignment => assignment.Current &&
            string.Equals(assignment.UserName, Data.UserName, StringComparison.OrdinalIgnoreCase));

    private IEnumerable<Request> CurrentWork => Data.ActiveWork;

    private IEnumerable<Request> RequestsFor(string name) => name switch
    {
        Current => CurrentWork,
        "Overdue" => CurrentWork.Where(IsLate),
        "Due in 7 days" => CurrentWork.Where(request => request.Target is { } target &&
            target.Date >= Data.Today.Date && target.Date <= Data.Today.Date.AddDays(7)),
        "Associated with me" => Data.AssociatedWork,
        "Peer review" => Data.PeerReviewQueue,
        "Findings" => Data.Fixture.Where(request => Findings.Contains(request.Id)),
        "Recently viewed" => ViewHistory.Merge(Data.RecentlyViewed, Viewed, Data.All).Select(viewed => viewed.Request),
        "Search" => Data.All,
        _ => Data.Fixture
    };

    private QueueRow ToRow(Request request)
    {
        string[] roles = ShowsRole
            ? (IsCurrentWork ? ActiveAssignments(request) : request.Assignments.Where(assignment =>
                    string.Equals(assignment.UserName, Data.UserName, StringComparison.OrdinalIgnoreCase)))
                .Select(assignment => IsCurrentWork || assignment.Current ? assignment.Role : $"{assignment.Role} (past)")
                .Distinct().ToArray()
            : [];
        return new QueueRow(request, roles, IsLate(request));
    }

    private bool IsLate(Request request) =>
        !request.Closed && request.Implemented is null && request.Target < Data.Today.Date;

    private static string Dash(string value) => string.IsNullOrWhiteSpace(value) ? "—" : value;

    private static Color StatusColor(QueueRow row) => row.Source.Closed ? Color.Success :
        row.Source.PeerReview ? Color.Secondary :
        row.Status.Contains("Progress", StringComparison.OrdinalIgnoreCase) ? Color.Info :
        row.Status.Contains("Deploy", StringComparison.OrdinalIgnoreCase) || row.Status.Contains("Complete", StringComparison.OrdinalIgnoreCase) ? Color.Success :
        row.Status.Contains("Pending", StringComparison.OrdinalIgnoreCase) ? Color.Warning : Color.Default;

    private static string StatusIcon(QueueRow row) => row.Source.Closed ? Icons.Material.Outlined.CheckCircle :
        row.Source.PeerReview ? Icons.Material.Outlined.RateReview :
        row.Status.Contains("Progress", StringComparison.OrdinalIgnoreCase) ? Icons.Material.Outlined.Autorenew :
        row.Status.Contains("Deploy", StringComparison.OrdinalIgnoreCase) ? Icons.Material.Outlined.RocketLaunch :
        row.Status.Contains("Complete", StringComparison.OrdinalIgnoreCase) ? Icons.Material.Outlined.TaskAlt :
        row.Status.Contains("Pending", StringComparison.OrdinalIgnoreCase) ? Icons.Material.Outlined.HourglassEmpty :
        Icons.Material.Outlined.Circle;

    private static string RoleIcon(string role) => role.Replace(" (past)", "") switch
    {
        "Programmer" => Icons.Material.Outlined.Code,
        "Programmer Peer Reviewer" => Icons.Material.Outlined.RateReview,
        "Lead" => Icons.Material.Outlined.Star,
        "Tester" => Icons.Material.Outlined.BugReport,
        _ => Icons.Material.Outlined.Person
    };

    private static Color RoleColor(string role) => role.Replace(" (past)", "") switch
    {
        "Programmer" => Color.Primary,
        "Programmer Peer Reviewer" => Color.Secondary,
        "Lead" => Color.Warning,
        "Tester" => Color.Info,
        _ => Color.Default
    };


    private Task<GridData<QueueRow>> LoadRows(GridState<QueueRow> state, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        QueueRow[] filtered;
        try
        {
            IEnumerable<QueueRow> rows = FilteredRows;
            foreach (var definition in state.FilterDefinitions)
                rows = rows.Where(definition.GenerateFilterFunction(new FilterOptions { FilterCaseSensitivity = DataGridFilterCaseSensitivity.CaseInsensitive }));
            filtered = rows.ToArray();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            total = 0;
            Snackbar.Add($"Could not load requests: {exception.Message}", Severity.Error, options => options.ShowCloseIcon = true);
            return Task.FromResult(new GridData<QueueRow> { Items = [], TotalItems = 0 });
        }

        IEnumerable<QueueRow> sorted = filtered;
        var sort = state.SortDefinitions.FirstOrDefault();
        if (sort is not null)
        {
            sorted = sort.Descending
                ? sorted.OrderByDescending(sort.SortFunc, sort.Comparer).ThenBy(row => row.Id)
                : sorted.OrderBy(sort.SortFunc, sort.Comparer).ThenBy(row => row.Id);
        }

        total = filtered.Length;
        return Task.FromResult(new GridData<QueueRow>
        {
            Items = sorted.Skip(state.Page * state.PageSize).Take(state.PageSize).ToArray(),
            TotalItems = filtered.Length
        });
    }

    private async Task ChooseScope(string value)
    {
        scope = value;
        system = status = AllValues;
        search = "";
        role = due = developer = AllValues;
        if (grid is not null)
            await grid.ClearFiltersAsync();
        await ReloadFromStart();
    }

    private Task SearchChanged(string? value)
    {
        search = value ?? "";
        return ReloadFromStart();
    }

    private Task SelectSystem(string? value)
    {
        system = string.IsNullOrEmpty(value) ? AllValues : value;
        return ReloadFromStart();
    }

    private Task SelectStatus(string? value)
    {
        status = string.IsNullOrEmpty(value) ? AllValues : value;
        return ReloadFromStart();
    }

    private Task SelectRole(string? value)
    {
        role = string.IsNullOrEmpty(value) ? AllValues : value;
        return ReloadFromStart();
    }

    private Task SelectDeveloper(string? value)
    {
        developer = string.IsNullOrEmpty(value) ? AllValues : value;
        return ReloadFromStart();
    }

    private Task SelectDue(string? value)
    {
        due = string.IsNullOrEmpty(value) ? AllValues : value;
        return ReloadFromStart();
    }

    private async Task ResetFilters()
    {
        system = status = AllValues;
        search = "";
        role = due = developer = AllValues;
        if (grid is not null)
            await grid.ClearFiltersAsync();
        await ReloadFromStart();
        Snackbar.Add("Filters reset", Severity.Info, options => options.ShowCloseIcon = true);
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

public sealed record QueueRow(Request Source, IReadOnlyList<string> Roles, bool Late)
{
    public int Id => Source.Id;
    public string Title => Source.Title;
    public string Status => Source.Status;
    public string Developer => Source.Developer;
    public string System => Source.SystemName;
    public string Description => Source.Description;
    public string Environment => Source.Environment;
    public string AssignedTo => Source.AssignedTo;
    public DateTime? Target => Source.Target;
    public string MyRole => string.Join(", ", Roles);
    public IReadOnlyList<Assignment> Assignments => Source.Assignments;
    public bool IsSpecDemo => Source.IsSpecDemo;
}
