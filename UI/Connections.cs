using System.Text.Json;

namespace Workbench;

public sealed record Connections
{
    public string Mode {get;set;}="Sample";
    public string AcrsServer {get;set;}="";
    public string AcrsDatabase {get;set;}="";
    public string ErnieServer {get;set;}="";
    public string ErnieDatabase {get;set;}="";
    public string GitFolder {get;set;}="";
    public string Repository {get;set;}="";
    public string Label => Mode switch { "Sandbox"=>"Local SQL · mock data", "Live"=>"SQL · Windows login", _=>"Sample data" };
    public bool Recorded => Mode=="Sample" && GitFolder=="" && Repository=="";
    public static string SettingsPath => Path.Combine(Account.Folder,"connections.json");
    public static Connections? Read(string path)
    {
        if (!File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<Connections>(File.ReadAllText(path)); }
        catch(Exception ex) when(ex is IOException or JsonException or UnauthorizedAccessException){ return null; }
    }
    // What Retry loads: the settings saved on disk, else the last settings that loaded (never a failed, unsaved attempt).
    public static Connections ForRetry(Connections committed,Connections? saved)=>saved??committed;
    public static Connections? Sandbox => Read(Path.Combine(Account.Folder,"sandbox.json"));

    public async Task<SqlSourceResult> Load(CancellationToken token)
    {
        var sandbox=Mode=="Sandbox";
        string login=sandbox ? @"AETH\N900001" : $"{Environment.UserDomainName}\\{Environment.UserName}";
        DateTime? anchor=sandbox ? new DateTime(2026,12,18,13,0,0,DateTimeKind.Utc) : null;
        var acrs=new SqlSourceOptions(AcrsServer,AcrsDatabase,sandbox);
        var ernie=new SqlSourceOptions(ErnieServer,ErnieDatabase,sandbox);
        if(sandbox && (!SqlSources.IsSandbox(acrs,"Acrs") || !SqlSources.IsSandbox(ernie,"Ernie")))
            throw new InvalidOperationException("Invalid sandbox.");
        return await SqlSources.LoadAsync(acrs,ernie,
            login,token,asOfUtc:anchor,includeSandboxReports:sandbox);
    }
}
