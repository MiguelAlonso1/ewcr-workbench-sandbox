using Microsoft.JSInterop;
using MudBlazor;
using System.Text.Json;

namespace Workbench;

public partial class Shell
{
    private readonly string root = Path.Combine(AppContext.BaseDirectory, "fixtures");
    private readonly string log = Path.Combine(DataFolder.Root, "events.jsonl");
    private Requests? data;
    private Evidence? evidence;
    private Request? selected;
    private DateTime updated;
    private bool offline,full,dark;
    private readonly bool faults=Environment.GetEnvironmentVariable("WORKBENCH_FAULTS")=="1";
    private (string,DateTime) PageKey=>(page,updated);
    private bool mini,mobileOpen,isMobile;
    private bool DrawerOpen=>isMobile?mobileOpen:!mini;
    private bool drawerFull=>isMobile||!mini;
    private string MenuLabel=>isMobile?"Open navigation":mini?"Expand navigation":"Collapse navigation";
    private string query="",page="Dashboard",theme="System",error="";
    private DotNetObjectReference<Shell>? reference;
    private MudThemeProvider provider=null!;
    private readonly MudTheme workbenchTheme=new()
    {
        PaletteLight=new PaletteLight
        {
            Primary="#006f66", Secondary="#6951b6", Background="#f4f6fa", Surface="#ffffff",
            DrawerBackground="#ffffff", DrawerText="#192c40", DrawerIcon="#52677b",
            AppbarBackground="#ffffff", AppbarText="#1e3549", TextPrimary="#192c40",
            TextSecondary="#52677b", Info="#2164a2", Success="#167552", Warning="#9e5b08",
            // WCAG 2.2 AA (tests/a11y): status text 4.5:1 on surface and background, field outlines 3:1.
            Error="#c62828", LinesInputs="#7d8894"
        },
        PaletteDark=new PaletteDark
        {
            Primary="#65dfc9", Secondary="#c5adff", Background="#0e1924", Surface="#182737",
            DrawerBackground="#102133", DrawerText="#e2edf6", DrawerIcon="#b7ccdd",
            AppbarBackground="#162535", AppbarText="#e3f0f9", TextPrimary="#edf4fb", TextSecondary="#b4c5d6",
            // Light accents need dark text on them (white on #65dfc9 is 1.6:1); status colours are lightened to 4.5:1 on dark surfaces.
            PrimaryContrastText="#0b1a24", SecondaryContrastText="#0b1a24",
            Info="#7cc4ff", InfoContrastText="#0b1a24", Success="#6fdc8c", SuccessContrastText="#0b1a24",
            Warning="#ffc46b", WarningContrastText="#0b1a24", Error="#ff8a80", ErrorContrastText="#0b1a24",
            LinesInputs="#7a8ea3"
        },
        LayoutProperties=new LayoutProperties { DefaultBorderRadius="10px", DrawerWidthLeft="244px" },
        Typography=new Typography
        {
            Default=new DefaultTypography { FontFamily=["Segoe UI Variable","Segoe UI","sans-serif"] },
            H4=new H4Typography { FontSize="1.7rem",FontWeight="650",LetterSpacing="-.03em" },
            H6=new H6Typography { FontSize="1.08rem",FontWeight="600" },
            Button=new ButtonTypography { TextTransform="none",FontWeight="600",LetterSpacing="0" }
        }
    };
    private readonly (string Name,string Icon)[] modes=[
        ("System",Icons.Material.Outlined.Contrast),
        ("Light",Icons.Material.Outlined.LightMode),
        ("Dark",Icons.Material.Outlined.DarkMode)];
    private string ThemeIcon=>modes.FirstOrDefault(m=>m.Name==theme).Icon??modes[0].Icon;
    private readonly (string Name,string Icon)[] navigation = [
        ("Dashboard",Icons.Material.Outlined.SpaceDashboard),
        ("All items",Icons.Material.Outlined.ListAlt),
        ("Associated with me",Icons.Material.Outlined.People),
        ("Peer review",Icons.Material.Outlined.RateReview),
        ("Recently viewed",Icons.Material.Outlined.History),
        ("Reports",Icons.Material.Outlined.BarChart)];

    private HashSet<int> findings = [];
    private Account account=Account.Load();
    private readonly ViewHistory views=new();
    private Connections connections=new();
    private bool busy;
    private string message="";
    private readonly CancellationTokenSource shutdown=new();

    protected override async Task OnInitializedAsync()
    {
        if (DesktopBridge.Fullscreen!=null)
            connections=Connections.Read(Connections.SettingsPath)??new();
        Edit.Written+=HandleWritten;
        await Reload();
    }

    private void Notify(string text,Severity severity)=>Snackbar.Add(text,severity);
    private bool announce;
    private Task Reload()=>Load(connections,false);
    private Task ManualRefresh(){ announce=true; return Reload(); }
    private Task Apply(Connections next)=>Load(next,true);
    private async Task Load(Connections next,bool save)
    {
        if(busy) return;
        if(next.Mode=="Live" && new[]{next.AcrsServer,next.AcrsDatabase,next.ErnieServer,next.ErnieDatabase}.Any(string.IsNullOrWhiteSpace))
        {
            Notify("Enter both server and database names.",Severity.Warning);
            return;
        }
        busy=true;
        error=message="";
        failed=[];
        problems=null;
        tried=next;
        StateHasChanged();
        await Task.Yield();
        try
        {
            Requests snapshot;
            if(next.Mode=="Sample") snapshot=await Task.Run(()=>new Requests(root,sampleEdits:true));
            else
            {
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(60));
                var result=await next.Load(timeout.Token);
                Failure(result.UnavailableSources,ProblemsOf(result));
                if(result.UnavailableSources.Contains("ACRS") && result.UnavailableSources.Contains("ERNIE"))
                {
                    // One snackbar (above) and the unavailable panel; never switch to sample data on our own.
                    unavailable=data is null;
                    return;
                }
                snapshot=result.Requests;
            }
            if(save)
            {
                Account.SaveFile(Connections.SettingsPath,next);
                offline=false;
                if(error.Length==0) Notify("Connected and saved.",Severity.Success); else Notify("Saved with partial results.",Severity.Warning);
                Clear();
            }
            connections=next;
            data=snapshot;
            unavailable=false;
            if(failed.Count==0) { throttle.Reset(); if(notice!=null) { Snackbar.Remove(notice); notice=null; } }
            UseEditing(next,snapshot);
            if(selected!=null) selected=data.All.Find(r=>r.Id==selected.Id);
            if(offline) Failure(["ACRS (simulated)"]);
            updated=DateTime.Now;
            if(!save&&error.Length==0&&announce) Notify("Data refreshed.",Severity.Success);
            announce=false;
            findings.Clear();
            evidence=next.Mode=="Live"?null:new Evidence(root);
            if(next.Recorded && evidence!=null)
                findings=data.Fixture.Where(r=>evidence.Get(r.Id,r.Closed).Finding.Contains('_')).Select(r=>r.Id).ToHashSet();
        }
        catch(Exception ex) when(ex is not OutOfMemoryException)
        {
            if(!shutdown.IsCancellationRequested) { Failure(["Workbench data"]); unavailable=data is null; }
        }
        finally { busy=false; localDb=Health.LocalDb??localDb; }
    }
    private void UseEditing(Connections next,Requests snapshot)
    {
        var login=next.Mode=="Sandbox" ? @"AETH\N900001" : $"{Environment.UserDomainName}\\{Environment.UserName}";
        try { Edit.Use(next,root,login,snapshot.UserName); }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        { Notify("Editing is unavailable for this connection.",Severity.Warning); }
    }
    private void HandleWritten(WriteResult result)=>_=InvokeAsync(async()=>
    {
        var before=data;
        if(result.Operation==WriteOperation.Delete)
        {
            try { new AttachmentStore(result.ReqId,connections,false).ArchiveDeleted(); }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
            { Notify($"EWCR {result.ReqId} was deleted, but its local attachments could not be archived.",Severity.Warning); }
        }
        await Reload();
        // Raised from a plain event, not an EventCallback: render explicitly so open views pick up the fresh request and its concurrency token.
        StateHasChanged();
        if(before is null) return;
        await Notifier.NotifyAsync(WriteNotifications.ToChange(result,before.UserName),data??before,connections.Mode,
            WriteNotifications.RepositoryUrl(connections),shutdown.Token,WriteNotifications.RecipientLookup(connections));
    });
    private async Task ResetSampleEdits()
    {
        try { SampleEdits.Reset(); }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        { Notify("Sample edits could not be reset.",Severity.Error); return; }
        await Reload();
        Notify("Sample data restored.",Severity.Success);
    }
    private void RecordFinding((int Id,bool Flag) check)
    {
        if(check.Flag) findings.Add(check.Id);
        else findings.Remove(check.Id);
    }
    // One failure, one snackbar: every failed source is logged with the same correlation id, but the user sees a single message,
    // and an identical message is not repeated inside the throttle window (auto refresh).
    private void Failure(IReadOnlyList<string> sources,IReadOnlyDictionary<string,string>? reasons=null)
    {
        if(sources.Count==0) return;
        var correlation = Guid.NewGuid().ToString("N")[..12];
        failed=failed.Union(sources).ToList();
        if(reasons!=null) problems=reasons;
        var reason=ShortReason(sources);
        foreach(var source in sources)
        {
            error += $"{source} unavailable · {correlation}. Showing any cached results. ";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(log)!);
                // Each source logs its own reason, not the headline reason shared by the snackbar.
                var own=NotificationThrottle.ReasonFor(source,problems);
                File.AppendAllText(log, JsonSerializer.Serialize(new {utc=DateTime.UtcNow,source,correlation,reason=own})+Environment.NewLine);
            }
            catch (Exception ex) when(ex is IOException or UnauthorizedAccessException) { if(!error.Contains("Log unavailable.")) error += "Log unavailable. "; }
        }
        var key=$"{NotificationThrottle.Join(sources)} unavailable{(reason is null?"":" · "+reason)}";
        if(!throttle.Allow(key,DateTime.UtcNow)) return;
        // A newer failure replaces the one on screen (Retry can sharpen the reason), so there is never more than one.
        if(notice!=null) Snackbar.Remove(notice);
        notice=Snackbar.Add($"{key} · {correlation}",Severity.Error,options=>
        {
            options.Action="Open Diagnostics";
            // Raised by the snackbar, not by a Shell handler: render explicitly after navigating.
            options.OnClick=_=>InvokeAsync(async()=>{ await OpenDiagnostics(); StateHasChanged(); });
        },key);
    }
    private string? ShortReason(IReadOnlyList<string> sources)
    {
        var text=sources.Select(s=>problems!=null&&problems.TryGetValue(s,out var p)?p:null).FirstOrDefault(p=>!string.IsNullOrWhiteSpace(p))
                 ??(LocalDbInstance!=null?localDb?.Problem:null);
        if(string.IsNullOrWhiteSpace(text)) return null;
        text=text.Trim();
        return text.Length>120?text[..117]+"…":text;
    }
    // Per-source problem text from Core (actionable LocalDB and SQL reasons; never PII).
    private static IReadOnlyDictionary<string,string>? ProblemsOf(SqlSourceResult result)=>result.Problems;
    private string? ProblemFor(string source)=>problems!=null&&problems.TryGetValue(source,out var p)&&!string.IsNullOrWhiteSpace(p)?p:null;
    private string FailureReason
    {
        get
        {
            var names=failed.Count>0?NotificationThrottle.Join(failed):"Request data";
            return ShortReason(failed) is {} why?$"{names} could not be loaded. {why}":$"{names} could not be loaded.";
        }
    }
    private string FailureGuidance=>(LocalDbInstance!=null?localDb?.Guidance:null)
        ??(LocalDbInstance!=null?"Open Diagnostics to see the LocalDB instance state, then retry.":"Check the server names and your access, then retry.");
    private bool unavailable,checking;
    private List<string> failed=[];
    private IReadOnlyDictionary<string,string>? problems;
    private Connections? tried;
    private LocalDbStatus? localDb;
    private readonly NotificationThrottle throttle=new();
    private MudBlazor.Snackbar? notice;
    private IConnectionHealth? health;
    // Optional: Desktop and DevHost register one; hosts that register nothing get a no-op.
    private IConnectionHealth Health=>health??=Services.GetService(typeof(IConnectionHealth)) as IConnectionHealth??new NoConnectionHealth();
    private string? LocalDbInstance
    {
        get
        {
            var c=tried??connections;
            return c.Mode=="Sample"?null:LocalDbServer.Instance(c.AcrsServer)??LocalDbServer.Instance(c.ErnieServer);
        }
    }
    private Task OpenDiagnostics()=>Navigate("Diagnostics");
    // Retry uses the saved settings (re-read, so a corrected save is honoured) or the last good ones, never a failed unsaved attempt.
    private Task RetryNow()
    {
        announce=true; offline=false;
        var saved=DesktopBridge.Fullscreen!=null?Connections.Read(Connections.SettingsPath):null;
        return Load(Connections.ForRetry(connections,saved),false);
    }
    private async Task CheckLocalDb()
    {
        if(checking) return;
        checking=true;
        try { localDb=await Health.CheckAsync(shutdown.Token)??Health.LocalDb??localDb; }
        catch(OperationCanceledException) { }
        finally { checking=false; }
    }
    // Setup check: prerequisites, folders and email link templates. Optional services are absent in hosts that cannot look.
    private IReadOnlyList<SetupItem> setup=[];
    private GitHubEvidence.SignInCheck? signIn;
    private bool signingIn;
    private async Task LoadSetup()
    {
        try
        {
            var token=shutdown.Token;
            var gitTask=SetupCheck.GitAsync("git",token);
            var ghTask=SetupCheck.GitHubCliAsync("gh",token);
            var db=Health.LocalDbTool;
            var outlook=Services.GetService(typeof(IOutlookProbe)) as IOutlookProbe;
            var options=(Services.GetService(typeof(NotificationSettingsStore)) as NotificationSettingsStore)?.Current;
            var root=DataFolder.Root;
            var sandbox=Path.Combine(root,"sandbox.json");
            var items=new List<SetupItem>
            {
                await gitTask,
                await ghTask,
                SetupCheck.LocalDb(db.Checked,db.Path),
                SetupCheck.Outlook(outlook is null?null:outlook.IsInstalled()),
                SetupCheck.DataFolderItem(root,Directory.Exists(root)),
                SetupCheck.Sandbox(sandbox,File.Exists(sandbox)),
                options is null?new SetupItem("Email link templates",SetupState.NotChecked,"Email notifications are not available in this host."):SetupCheck.LinkTemplates(options.AcrsUrlTemplate,options.WorkbenchUrlTemplate)
            };
            setup=items;
        }
        catch(OperationCanceledException) { }
        await InvokeAsync(StateHasChanged);
    }
    private async Task CheckSignIn()
    {
        if(signingIn) return;
        signingIn=true; signIn=null;
        try { signIn=await GitHubEvidence.CheckSignInAsync(connections.Repository,shutdown.Token); }
        catch(OperationCanceledException) { }
        finally { signingIn=false; }
    }
    private Task Simulate(){ offline=!offline; return Reload(); }
    private Task Retry(){ offline=false; return Reload(); }
    private IReadOnlyList<DiagnosticsRow> SourceRows(Requests? snapshot)
    {
        var matched=snapshot?.OwnErnie.ValueKind==JsonValueKind.Object;
        var acrsDown=offline||failed.Contains("ACRS")||snapshot is null;
        var ernieDown=!matched||failed.Contains("ERNIE");
        var wait=busy&&snapshot is null;
        var git=connections.Recorded||connections.GitFolder.Length>0;
        var hub=connections.Recorded||connections.Repository.Length>0;
        return [
            new(Icons.Material.Outlined.Storage,"ACRS",wait?"Checking":acrsDown?"Unavailable":"OK",wait?"Checking…":acrsDown?ProblemFor("ACRS")??"Unavailable":$"{snapshot!.Fixture.Count} requests"),
            new(Icons.Material.Outlined.Badge,"ERNIE",wait?"Checking":ernieDown?"Unavailable":"OK",wait?"Checking…":snapshot is null?ProblemFor("ERNIE")??"Unavailable":$"{snapshot.Login} · {(matched?"Matched":ProblemFor("ERNIE")??"Unavailable")}"),
            new(Icons.Material.Outlined.Source,"Git",git?"OK":"Not configured",connections.Recorded?"Recorded observations":git?connections.GitFolder:"No local checkout set"),
            new(Icons.Custom.Brands.GitHub,"GitHub",hub?"OK":"Not configured",connections.Recorded?"Recorded observations":hub?connections.Repository:"No repository set"),
            snapshot is null?new(Icons.Material.Outlined.Schedule,"Snapshot","Unavailable","No data loaded"):new(Icons.Material.Outlined.Schedule,"Snapshot","OK",$"{snapshot.AnchorUtc:u} · Last refresh {updated:T}"),
            new(Icons.Material.Outlined.Info,"Version","OK",VersionDetail),
            new(Icons.Material.Outlined.Description,"Diagnostic log","OK",log)];
    }
    private IAppVersionSource? version;
    // Registered by Desktop (MSIX identity) and DevHost; the fallback keeps test hosts that register nothing working.
    private IAppVersionSource Version=>version??=Services.GetService(typeof(IAppVersionSource)) as IAppVersionSource??new AssemblyVersionSource();
    private string VersionDetail
    {
        get
        {
            var v=Version.Current;
            return $"{v.Label} · {v.Distribution}{(v.ShortCommit is {} c?$" · commit {c}":"")}{(v.BuiltUtc is {} b?$" · built {b:yyyy-MM-dd HH:mm} UTC":"")}";
        }
    }
    private Task ShowAbout()=>Dialogs.ShowAsync<AboutDialog>("About the Workbench",
        new DialogParameters<AboutDialog>{{x=>x.Source,Version}},
        new DialogOptions{MaxWidth=MaxWidth.ExtraSmall,FullWidth=true,CloseButton=true,CloseOnEscapeKey=true});
    private Task ShowFeedback()
    {
        // On phones the drawer's scrim would stay over the page after the dialog closes.
        mobileOpen=false;
        var v=Version.Current;
        var install=v.Distribution.Contains("package",StringComparison.OrdinalIgnoreCase)?"Installed package"
            :v.Distribution.Contains("portable",StringComparison.OrdinalIgnoreCase)?"Portable":"Development host";
        // Source and status word only: the detail column carries server, database and folder names.
        var sources=SourceRows(data).Select(x=>(x.Source,x.Status)).ToList();
        var environment=new FeedbackEnvironment(v.Version,v.Build,v.ShortCommit,install,System.Runtime.InteropServices.RuntimeInformation.OSDescription,connections.Mode,sources);
        return Dialogs.ShowAsync<FeedbackDialog>("Send feedback",
            new DialogParameters<FeedbackDialog>{{x=>x.Environment,environment}},
            new DialogOptions{MaxWidth=MaxWidth.Small,FullWidth=true,FullScreen=isMobile,CloseButton=true,BackdropClick=false,
                // None: the dialog would focus its own container and override the Title field's AutoFocus.
                DefaultFocus=DefaultFocus.None});
    }
    private int Count(string name)=>data is null?0:name switch
    {
        "Dashboard"=>data.ActiveWork.Count,
        "Associated with me"=>data.AssociatedWork.Count,
        "Peer review"=>data.PeerReviewQueue.Count,
        _=>0
    };
    private void ToggleDrawer()
    {
        if(isMobile) mobileOpen=!mobileOpen;
        else mini=!mini;
    }
    private void SetDrawer(bool open)
    {
        if(isMobile) mobileOpen=open;
        else mini=!open;
    }
    private void BreakpointChanged(Breakpoint breakpoint)
    {
        var narrow=breakpoint<Breakpoint.Md;
        if(narrow==isMobile) return;
        isMobile=narrow;
        mobileOpen=false;
    }
    private void Clear()=>query="";
    private Task CloseMobileDrawer()
    {
        mobileOpen=false;
        return Task.CompletedTask;
    }
    private async Task Navigate(string name)
    {
        page=name;
        selected=null;
        if(name=="Diagnostics") _=LoadSetup();
        Clear();
        await CloseMobileDrawer();
        await ScrollTop();
    }
    private void Search(string? value)
    {
        value??="";
        if(value==query) return;
        query=value;
        selected=null;
        page=query.Length>0?"Search":"Dashboard";
    }
    // Suggestions as you type; Enter or "Search" keeps the full results page, picking a suggestion opens that request.
    private Task<IEnumerable<Request>> Suggest(string? text, CancellationToken token)
    {
        var term=(text??"").Trim().Replace("EWCR ","",StringComparison.OrdinalIgnoreCase).TrimStart('#');
        if(term.Length==0||data is null) return Task.FromResult(Enumerable.Empty<Request>());
        return Task.FromResult<IEnumerable<Request>>(data.All
            .Where(r=>r.Id.ToString(System.Globalization.CultureInfo.InvariantCulture).Contains(term,StringComparison.Ordinal)||
                      r.Title.Contains(term,StringComparison.OrdinalIgnoreCase)||r.Developer.Contains(term,StringComparison.OrdinalIgnoreCase)||
                      r.SystemName.Contains(term,StringComparison.OrdinalIgnoreCase))
            .OrderBy(r=>r.Id.ToString(System.Globalization.CultureInfo.InvariantCulture).StartsWith(term,StringComparison.Ordinal)?0:1)
            .ThenByDescending(r=>r.Id)
            .Take(8).ToArray());
    }
    private async Task Pick(Request? request)
    {
        if(request is null) return;
        query="";
        page="Dashboard";
        await Open(request.Id);
    }
    private async Task Open(int id)
    {
        selected=data?.All.Find(r=>r.Id==id);
        if(selected is not null && data is not null) views.Record(data.UserName,selected.Id);
        await CloseMobileDrawer();
        await ScrollTop();
    }
    private async Task ScrollTop()
    {
        try { await JS.InvokeVoidAsync("window.scrollTo",0,0); }
        catch(JSDisconnectedException) { }
    }
    private void Back()=>selected=null;
    protected override async Task OnAfterRenderAsync(bool first)
    {
        if(!first) return;
        reference=DotNetObjectReference.Create(this);
        try
        {
            theme=await JS.InvokeAsync<string>("workbench.start",reference);
            dark=theme=="Dark" || theme=="System" && await provider.GetSystemDarkModeAsync();
            await provider.WatchSystemDarkModeAsync(value=>InvokeAsync(()=>
            {
                if(theme!="System")return;
                dark=value;
                StateHasChanged();
            }));
        }
        catch(JSDisconnectedException) { return; }
        StateHasChanged();
        await ShowWhatsNewIfUpdated();
    }
    private async Task SetTheme(string name)
    {
        theme=name;
        try
        {
            dark=theme=="Dark" || theme=="System" && await provider.GetSystemDarkModeAsync();
            await JS.InvokeVoidAsync("workbench.theme",theme);
        }
        catch(JSDisconnectedException) { }
    }
    [JSInvokable]
    public async Task Toggle(bool escape=false)
    {
        if(escape&&!full)return;
        full=!full;
        if(DesktopBridge.Fullscreen is {} native) native(full);
        else
        {
            try { await JS.InvokeVoidAsync("workbench.screen",full); }
            catch (JSDisconnectedException) { return; }
        }
        StateHasChanged();
    }
    [JSInvokable]
    public void Sync(bool on)
    {
        if(DesktopBridge.Fullscreen!=null||full==on) return;
        full=on;
        StateHasChanged();
    }
    public void Dispose()
    {
        Edit.Written-=HandleWritten;
        shutdown.Cancel();
        shutdown.Dispose();
        reference?.Dispose();
    }
}

