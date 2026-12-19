using System.Text.RegularExpressions;
namespace Workbench;

public static class CommitLinks
{
    /// <summary>Links for recorded sample evidence, whose commits are real commits in the sample repository.</summary>
    public static Dictionary<string,string> Recorded(IEnumerable<CommitInfo> commits, string repository = Evidence.SampleRepository)
    {
        var urls = new Dictionary<string,string>();
        foreach (var commit in commits)
            if (Regex.IsMatch(commit.Sha, "^[a-f0-9]{40}$"))
                urls[commit.Raw] = commit.Url(repository);
        return urls;
    }

    public static string BranchUrl(string repository, string branch) => CommitInfo.BranchUrl(repository, branch);

    public static async Task<Dictionary<string,string>> ResolveAsync(Connections options,int id,
        List<string> commits,CancellationToken token)
    {
        if (options.Repository.Length == 0 || commits.Count == 0) return [];
        var prefixes = commits.Distinct().ToDictionary(line=>line,
            line=>Regex.Match(line,@"^(?:(?:On origin/master|Branch only|Ancestry unknown) · )?([0-9a-f]{8,40}) · ").Groups[1].Value);
        var urls = await GitHubEvidence.ResolveCommitsAsync(options.Repository,prefixes.Values.Where(v=>v.Length>0),token);
        return prefixes.Where(pair=>pair.Value.Length>0 && urls.ContainsKey(pair.Value))
            .ToDictionary(pair=>pair.Key,pair=>urls[pair.Value]);
    }
}
