using System.ComponentModel;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MainframeHarness.Core.Claude;
using MainframeHarness.Core.Process;

namespace MainframeHarness.Core.Codex;

public sealed record CodexModel(string Id, string Name, string Description, bool IsDefault);

/// <summary>
/// What the model menu offers. <paramref name="Account"/> is the ChatGPT plan ("Plus"), or how else Codex is logged in; null when Codex
/// has no login, and then there are no models.
/// </summary>
public sealed record CodexCatalog(bool Installed, string? Account, IReadOnlyList<CodexModel> Models);

/// <summary>Questions to Codex outside a session: a short-lived <c>codex app-server</c> per call.</summary>
public static class CodexClient
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    public static async Task<CodexCatalog> CatalogAsync(string codexPath)
    {
        if (await AskAsync(codexPath, ("account/read", new JsonObject()), ("model/list", new JsonObject { ["limit"] = 100 }))
                .ConfigureAwait(false) is not [var account, var models])
            return new CodexCatalog(false, null, []);
        var name = AccountName(account);
        return new CodexCatalog(true, name, name is null ? [] :
        [
            .. models.Each("data").Where(m => m.Get("hidden")?.ValueKind != JsonValueKind.True && m.Str("model") is not null)
                .Select(m => new CodexModel(m.Str("model")!, m.Str("displayName") ?? m.Str("model")!, m.Str("description") ?? "",
                    m.Get("isDefault")?.ValueKind == JsonValueKind.True)),
        ]);
    }

    /// <summary>The newest rows of a stored thread, oldest first; empty when Codex does not have it.</summary>
    public static async Task<IReadOnlyList<TranscriptItem>> TranscriptAsync(string codexPath, string threadId)
    {
        var page = await AskAsync(codexPath,
            ("thread/items/list", new JsonObject { ["threadId"] = threadId, ["sortDirection"] = "desc", ["limit"] = 200 })).ConfigureAwait(false);
        if (page is [{ ValueKind: JsonValueKind.Object } listed])
            return CodexItems.Transcript(listed.Each("data").Select(e => e.Get("item")).OfType<JsonElement>().Reverse());

        // Threads from before Codex paged its history.
        var whole = await AskAsync(codexPath,
            ("thread/read", new JsonObject { ["threadId"] = threadId, ["includeTurns"] = true })).ConfigureAwait(false);
        return whole is [var read] && read.Get("thread") is { } thread
            ? CodexItems.Transcript(thread.Each("turns").SelectMany(t => t.Each("items"))) : [];
    }

    private static string? AccountName(JsonElement result)
    {
        if (result.Get("account") is not { } account)
            return result.Get("requiresOpenaiAuth")?.ValueKind == JsonValueKind.False ? "Codex" : null;
        return account.Str("type") switch
        {
            "chatgpt" => account.Str("planType") is { Length: > 0 } plan ? char.ToUpperInvariant(plan[0]) + plan[1..] : "logged in",
            "apiKey" => "API key, billed per use",
            var other => other,
        };
    }

    /// <summary>
    /// Starts Codex, sends the calls and returns their results in order (an undefined element for one that failed);
    /// null when Codex cannot be started or does not answer.
    /// </summary>
    private static async Task<JsonElement[]?> AskAsync(string codexPath, params (string Method, JsonObject Params)[] questions)
    {
        var info = ProcessRunner.CreateStartInfo(codexPath, ["app-server"], Path.GetTempPath());
        info.RedirectStandardInput = true;
        info.StandardInputEncoding = new UTF8Encoding(false);
        using var process = new System.Diagnostics.Process { StartInfo = info };
        using var timeout = new CancellationTokenSource(Timeout);
        var started = false;
        try
        {
            started = process.Start();
            process.BeginErrorReadLine(); // read and dropped, so a chatty Codex never blocks on a full pipe
            await process.StandardInput.WriteLineAsync(CodexJson.Request(0, "initialize", CodexJson.InitializeParams())).ConfigureAwait(false);
            await process.StandardInput.FlushAsync(timeout.Token).ConfigureAwait(false);
            var answers = new JsonElement[questions.Length];
            var left = questions.Length;
            while (left > 0 && await process.StandardOutput.ReadLineAsync(timeout.Token).ConfigureAwait(false) is { } line)
            {
                if (CodexJson.Parse(line) is not { } m || m.Str("method") is not null || m.Get("id") is null)
                    continue;
                var id = (int)m.Long("id");
                if (id == 0)
                {
                    await process.StandardInput.WriteLineAsync(CodexJson.Initialized).ConfigureAwait(false);
                    for (var i = 0; i < questions.Length; i++)
                        await process.StandardInput.WriteLineAsync(CodexJson.Request(i + 1, questions[i].Method, questions[i].Params)).ConfigureAwait(false);
                    await process.StandardInput.FlushAsync(timeout.Token).ConfigureAwait(false);
                }
                else if (id <= questions.Length)
                {
                    answers[id - 1] = m.Get("result") ?? default;
                    left--;
                }
            }

            return left == 0 ? answers : null;
        }
        catch (Exception e) when (e is Win32Exception or IOException or InvalidOperationException or OperationCanceledException)
        {
            return null;
        }
        finally
        {
            try
            {
                if (started && !process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch (Exception e) when (e is InvalidOperationException or Win32Exception)
            {
            }
        }
    }
}
