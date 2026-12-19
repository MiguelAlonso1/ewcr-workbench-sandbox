namespace Workbench;

internal static class LiveEvidence
{
    public static async Task<EvidenceResult> Read(Connections options, Request item, EvidenceResult? recorded, CancellationToken token)
    {
        var git=ReadGit(options.GitFolder,item.Id,token);
        var github=ReadGitHub(options.Repository,item.Id,token);
        await Task.WhenAll(git,github);
        var commits=await git;
        var reviews=await github;
        var reasons=new Dictionary<string,string>();
        if (commits.Any(c=>c.StartsWith(LocalGit.OnMasterPrefix)) && !item.Closed && !item.Implemented.HasValue)
            reasons["MERGED_ACRS_ACTIVE"]="Code is on origin/master while the ACRS request remains active.";
        if (commits.Any(c=>c.StartsWith(LocalGit.OffMasterPrefix)))
            reasons["COMMIT_NOT_ON_MASTER"]="A matching commit is only on a branch.";
        if (commits.Any(c=>c.StartsWith(LocalGit.UnknownMasterPrefix)))
            reasons["ANCESTRY_UNKNOWN"]="The local checkout cannot establish ancestry.";
        if (commits.Any(c=>c.StartsWith("Git unavailable")) || reviews.Any(r=>r.StartsWith("GitHub ",StringComparison.OrdinalIgnoreCase)))
            reasons["SOURCE_UNAVAILABLE"]="Some source checks could not finish. See the source details below.";
        if (reviews.Any(r=>(r.Contains(" check · ") || r.Contains(" workflow · ")) && r.Contains(" · failure · ")))
            reasons["CHECKS_FAILED"]="A recorded GitHub check failed.";
        if (item.PeerReview)
            reasons["PEER_REVIEW_PENDING"]="ACRS is waiting for peer review.";
        return new(reasons.Count==0?"No findings from available sources":string.Join(", ",reasons.Keys),
            $"Checked {DateTime.Now:g} · {string.Join(" ",reasons.Values)}",
            recorded?.Tracker??"No tracker connected", recorded?.Links??[], commits, reviews);
    }

    private static async Task<List<string>> ReadGit(string folder,int id,CancellationToken token)
    {
        if (folder.Length==0) return [];
        try { return await LocalGit.ReadAsync(folder,id,token); }
        catch(Exception ex) when (ex is not OperationCanceledException)
        { return ["Git unavailable · Check the checkout path, Git installation and local refs."]; }
    }

    private static async Task<List<string>> ReadGitHub(string repository,int id,CancellationToken token)
    {
        if (repository.Length==0) return [];
        try { return await GitHubEvidence.ReadAsync(repository,id,token); }
        catch(Exception ex) when (ex is not OperationCanceledException)
        { return ["GitHub unavailable · Check your GitHub CLI session."]; }
    }
}
