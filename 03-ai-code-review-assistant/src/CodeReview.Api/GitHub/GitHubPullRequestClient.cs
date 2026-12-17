using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CodeReview.Api.GitHub;

public sealed class GitHubOptions
{
    public const string SectionName = "GitHub";

    /// <summary>Fine-grained token with "Pull requests: read/write" on the target repositories.</summary>
    public string? Token { get; set; }

    public string ApiBaseUrl { get; set; } = "https://api.github.com/";
}

/// <summary>Minimal GitHub REST client: fetch a PR as a unified diff and post the review as a comment.</summary>
public sealed partial class GitHubPullRequestClient(HttpClient http)
{
    public async Task<string> GetPullRequestDiffAsync(string owner, string repo, int number, CancellationToken ct)
    {
        Validate(owner, repo, number);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"repos/{owner}/{repo}/pulls/{number}");
        request.Headers.Accept.Clear();
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github.diff"));

        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct);
    }

    public async Task<string?> PostCommentAsync(string owner, string repo, int number, string markdown, CancellationToken ct)
    {
        Validate(owner, repo, number);
        using var response = await http.PostAsJsonAsync($"repos/{owner}/{repo}/issues/{number}/comments", new { body = markdown }, ct);
        response.EnsureSuccessStatusCode();

        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        return json.RootElement.TryGetProperty("html_url", out var url) ? url.GetString() : null;
    }

    private static void Validate(string owner, string repo, int number)
    {
        if (!NamePattern().IsMatch(owner) || !NamePattern().IsMatch(repo) || number <= 0)
        {
            throw new ArgumentException("Owner and repo may contain only letters, digits, '-', '_' and '.', and the PR number must be positive.");
        }
    }

    [GeneratedRegex(@"^[A-Za-z0-9_.\-]{1,100}$")]
    private static partial Regex NamePattern();
}
