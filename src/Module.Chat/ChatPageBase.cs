using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;
using Microsoft.Extensions.Localization;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.MudTail;
using soft.square.net.WebApi.Modules.Chat.Client;

namespace soft.square.net.Module.Chat;

/// <summary>
/// What every page of this module shares: the API client on the host's "WebApi" HttpClient (the gateway, with the
/// access token), one-call-at-a-time state and readable error messages.
/// </summary>
public abstract class ChatPageBase : ComponentBase
{
    [Inject] protected IHttpClientFactory HttpClients { get; set; } = default!;
    [Inject] protected MudTailRuntime MudTail { get; set; } = default!;
    [Inject] protected NavigationManager Nav { get; set; } = default!;
    [Inject] protected IStringLocalizerFactory Texts { get; set; } = default!;

    private IStringLocalizer? _l;

    /// <summary>
    /// This module's texts: its embedded i18n/{culture}.json (ar.json, en.json), found by the host's localizer in the
    /// user's language. The keys are the English texts, so a missing translation shows English, never a key.
    /// </summary>
    protected IStringLocalizer L => _l ??= Texts.Create(GetType());

    /// <summary>The module's routes (/api/chat/...) reach the pool that runs the module through the gateway.</summary>
    protected ChatClient Api => new(HttpClients.CreateClient(HttpClientNames.WebApi));

    protected bool Busy { get; private set; }
    protected string? Error { get; set; }

    /// <summary>Runs one API call: busy flag, error message and toast, and <paramref name="then"/> when it succeeded.</summary>
    protected async Task<bool> RunAsync(Func<Task> call, Func<Task>? then = null, bool toast = true)
    {
        Busy = true;
        Error = null;
        StateHasChanged();
        try
        {
            await call();
        }
        catch (AccessTokenNotAvailableException ex)
        {
            ex.Redirect(); // the session ended: sign in again and come back
            return false;
        }
        catch (Exception ex)
        {
            Error = Describe(ex);
            if (toast) await MudTail.ToastAsync(Error, "error");
            return false;
        }
        finally
        {
            Busy = false;
            StateHasChanged();
        }

        if (then is not null) await then();
        StateHasChanged();
        return true;
    }

    /// <summary>The page's message for an error: the server's own sentence translated through the module's texts (the key is the English text), without a status code in front.</summary>
    protected string Describe(Exception ex) => ex switch
    {
        ChatApiException { StatusCode: 400 } api when Mentions(api, "tenant") =>
            L["Chat belongs to a tenant: sign in to one (your organisation) to use it."].Value,
        ChatApiException { StatusCode: 401 } => L["Your session is no longer valid. Sign in again."].Value,
        ChatApiException { StatusCode: 403 } api => Translate(ProblemDetail(api)) ?? L["Your account lacks the permission for this."].Value,
        ChatApiException { StatusCode: 404 } api => Translate(ProblemDetail(api)) ?? L["Not found."].Value,
        ChatApiException { StatusCode: 409 } api => Translate(ProblemDetail(api)) ?? L["Two changes raced. Try again."].Value,
        ChatApiException api => Translate(ProblemDetail(api)) ?? $"{api.StatusCode}: {FirstLine(api.Response) ?? FirstLine(api.Message)}",
        HttpRequestException http => $"{L["The gateway is not reachable"].Value} ({http.Message})",
        _ => ex.Message,
    };

    private string? Translate(string? detail) => detail is null ? null : L[detail].Value;

    /// <summary>The "detail" (else "title") of a problem-details response body, if it is one.</summary>
    private static string? ProblemDetail(ChatApiException api)
    {
        if (string.IsNullOrWhiteSpace(api.Response) || !api.Response.TrimStart().StartsWith('{')) return null;
        try
        {
            using var json = System.Text.Json.JsonDocument.Parse(api.Response);
            foreach (var name in new[] { "detail", "title" })
                if (json.RootElement.TryGetProperty(name, out var value) && value.GetString() is { Length: > 0 } text)
                    return text;
        }
        catch (System.Text.Json.JsonException) { }
        return null;
    }

    private static bool Mentions(ChatApiException api, string word) =>
        (api.Response ?? "").Contains(word, StringComparison.OrdinalIgnoreCase);

    private static string? FirstLine(string? text)
        => string.IsNullOrWhiteSpace(text) ? null : text.Split('\n', 2)[0].Trim();

    protected static string When(DateTimeOffset? at) => at?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "";
}
