using System.Diagnostics;
using System.Text.Json;
using Xunit;

namespace Workbench.Checks;

public sealed class LocalGitTests
{
    [Fact]
    public async Task ReadsGeneratedRepository()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var token = timeout.Token;
        var sandbox = Directory.CreateTempSubdirectory("ewcr-git-");
        try
        {
            var expectedFile = Path.Combine(sandbox.FullName, "expected.json");
            var clone = Path.Combine(sandbox.FullName, "repo", "work");
            await RunAsync("pwsh", token, "-NoProfile", "-File",
                Path.Combine(Fixtures.Root, "git", "New-MockRepo.ps1"),
                "-Path", Path.GetDirectoryName(clone)!, "-ExpectedOut", expectedFile, "-Quiet");
            using var expected = JsonDocument.Parse(await File.ReadAllTextAsync(expectedFile, token));
            var commits = expected.RootElement.GetProperty("commits").EnumerateArray().ToArray();
            var refsBefore = await RunAsync("git", token, "-C", clone, "show-ref");
            var index = await File.ReadAllBytesAsync(Path.Combine(clone, ".git", "index"), token);

            foreach (var item in expected.RootElement.GetProperty("byEwcr").EnumerateObject())
            {
                var actual = await LocalGit.ReadAsync(clone, int.Parse(item.Name), token);
                var expectedRefs = item.Value.GetProperty("commitRefs").EnumerateArray().ToArray();
                Assert.Equal(expectedRefs.Length, actual.Count);
                foreach (var reference in expectedRefs)
                {
                    var commit = commits.Single(row => row.GetProperty("ref").GetString() == reference.GetString());
                    var onMaster = commit.GetProperty("onMaster").GetBoolean();
                    var prefix = onMaster ? LocalGit.OnMasterPrefix : LocalGit.OffMasterPrefix;
                    var sha = commit.GetProperty("sha").GetString()!;
                    var row = Assert.Single(actual, line => line.StartsWith(prefix + sha[..8], StringComparison.Ordinal));
                    Assert.Contains(commit.GetProperty("subject").GetString()!, row);
                    Assert.Contains(commit.GetProperty("authorDate").GetString()!, row);
                    Assert.Equal(commit.GetProperty("isMerge").GetBoolean(), row.Contains(" · Merge commit"));
                    foreach (var branch in commit.GetProperty("branches").EnumerateArray())
                        Assert.Contains(branch.GetString()!, row);
                    var submodule = commit.GetProperty("submoduleChange");
                    if (submodule.ValueKind == JsonValueKind.Object)
                    {
                        Assert.Contains("Submodule " + submodule.GetProperty("path").GetString(), row);
                        Assert.Contains(submodule.GetProperty("oldSha").GetString()!, row);
                        Assert.Contains(submodule.GetProperty("newSha").GetString()!, row);
                    }
                }
            }
            Assert.Empty(await LocalGit.ReadAsync(clone, 20500, token));
            Assert.Equal(refsBefore, await RunAsync("git", token, "-C", clone, "show-ref"));
            Assert.Equal(index, await File.ReadAllBytesAsync(Path.Combine(clone, ".git", "index"), token));

            var noOrigin = Path.Combine(sandbox.FullName, "repo", "work2");
            await RunAsync("git", token, "-C", noOrigin, "remote", "remove", "origin");
            var unknown = Assert.Single(await LocalGit.ReadAsync(noOrigin, 90001, token));
            Assert.StartsWith(LocalGit.UnknownMasterPrefix, unknown);
        }
        finally
        {
            foreach (var file in sandbox.EnumerateFiles("*", SearchOption.AllDirectories))
                file.IsReadOnly = false;
            sandbox.Delete(recursive: true);
        }
    }

    private static async Task<string> RunAsync(string executable, CancellationToken token, params string[] arguments)
    {
        var start = new ProcessStartInfo(executable)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync(token);
        var error = process.StandardError.ReadToEndAsync(token);
        try
        {
            await process.WaitForExitAsync(token);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
            throw;
        }
        Assert.True(process.ExitCode == 0, await error);
        return await output;
    }
}

