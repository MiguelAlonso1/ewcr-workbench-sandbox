using System.Text.RegularExpressions;
namespace Workbench;

public static class CommitLinks
{
    public static Dictionary<string,string> Recorded(List<string> commits)
    {
        var urls = new Dictionary<string,string>();
        const string repository = "MiguelAlonso1/ewcr-workbench-sandbox";
        if (Connections.Sandbox?.Repository != repository) return urls;
        foreach (var commit in commits)
        {
            var match=Regex.Match(commit,@"^[a-f0-9]{8}(?= · )");
            if (match.Success) urls[commit]=$"https://github.com/{repository}/commit/{match.Value}";
        }
        return urls;
    }

    public static async Task<Dictionary<string,string>> ResolveAsync(Connections options,int id,
        List<string> commits,CancellationToken token)
    {
        if (options.Repository.Length == 0 || commits.Count == 0) return [];
        var prefixes = commits.Distinct().ToDictionary(line=>line,
            line=>Regex.Match(line,@"^(?:On origin/master|Branch only|Ancestry unknown) · ([0-9a-f]{8,40}) · ").Groups[1].Value);
        var urls = await GitHubEvidence.ResolveCommitsAsync(options.Repository,prefixes.Values,token);
        return prefixes.Where(pair=>urls.ContainsKey(pair.Value))
            .ToDictionary(pair=>pair.Key,pair=>urls[pair.Value]);
    }
}
