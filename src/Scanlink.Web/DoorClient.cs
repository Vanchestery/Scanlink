using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Components.WebAssembly.Http;

namespace Scanlink.Web;

public enum DoorResult
{
    Ok,
    Rejected,
    Unconfigured,
    Offline,
}

public enum InviteOutcome
{
    Created,
    Invalid,
    Taken,
    Short,
    Shape,
    Name,
    Offline,
}

public sealed record DoorWho(string Login, string Role, string? Name);

public sealed record SiteDesk(
    int Studies,
    int Waiting,
    int Concluded,
    int PrivateStudies,
    int OrganizationStudies,
    long Bytes,
    bool TelegramToken,
    bool TelegramChat,
    AccountLine[]? Accounts,
    InviteLine[]? Invites,
    OrganizationLine[]? Organizations);

public sealed record AccountLine(string Login, string Name, string Role);

public sealed record InviteLine(string Role, DateTimeOffset Expires);

public sealed record OrganizationLine(
    string Login,
    string Name,
    int Debt,
    int Routine,
    int Day,
    int Night,
    int Full,
    bool Confirmed);

public sealed class DoorClient(HttpClient http)
{
    public async Task<DoorWho?> Current()
    {
        try
        {
            using var response = await Send(HttpMethod.Get, "api/session", null);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                return null;
            if (!response.IsSuccessStatusCode)
                return null;
            return await response.Content.ReadFromJsonAsync<DoorWho>();
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    public async Task<DoorResult> SignIn(string login, string password)
    {
        try
        {
            using var response = await Send(HttpMethod.Post, "api/login", new DoorSignIn(login, password));
            if (response.StatusCode == HttpStatusCode.ServiceUnavailable)
                return DoorResult.Unconfigured;
            return response.IsSuccessStatusCode ? DoorResult.Ok : DoorResult.Rejected;
        }
        catch (HttpRequestException)
        {
            return DoorResult.Offline;
        }
    }

    public async Task SignOut()
    {
        try
        {
            using var response = await Send(HttpMethod.Post, "api/logout", null);
        }
        catch (HttpRequestException)
        {
        }
    }

    public async Task<string?> CreateInvite(bool sending = false)
    {
        try
        {
            var path = sending ? "api/invites/sending" : "api/invites";
            using var response = await Send(HttpMethod.Post, path, null);
            if (!response.IsSuccessStatusCode)
                return null;
            var body = await response.Content.ReadFromJsonAsync<InviteUrl>();
            return string.IsNullOrWhiteSpace(body?.Url) ? null : body.Url;
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    public async Task<string?> InviteKind(string token)
    {
        try
        {
            var url = "api/invites/" + Uri.EscapeDataString(token);
            using var response = await Send(HttpMethod.Get, url, null);
            if (!response.IsSuccessStatusCode)
                return null;
            var body = await response.Content.ReadFromJsonAsync<InviteKindBody>();
            return string.IsNullOrWhiteSpace(body?.Role) ? null : body.Role;
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    public async Task<InviteOutcome> AcceptInvite(string token, string login, string password, string? name = null)
    {
        try
        {
            var url = "api/invites/" + Uri.EscapeDataString(token) + "/accept";
            using var response = await Send(HttpMethod.Post, url, new DoorAccept(login, password, name));
            if (response.IsSuccessStatusCode)
                return InviteOutcome.Created;
            var error = await response.Content.ReadFromJsonAsync<DoorError>();
            return error?.Error switch
            {
                "taken" => InviteOutcome.Taken,
                "short" => InviteOutcome.Short,
                "shape" => InviteOutcome.Shape,
                "name" => InviteOutcome.Name,
                _ => InviteOutcome.Invalid,
            };
        }
        catch (HttpRequestException)
        {
            return InviteOutcome.Offline;
        }
    }

    public async Task<InviteOutcome> Register(string name, string login, string password)
    {
        try
        {
            using var response = await Send(HttpMethod.Post, "api/register", new DoorRegister(name, login, password));
            if (response.IsSuccessStatusCode)
                return InviteOutcome.Created;
            var error = await ReadError(response);
            return error switch
            {
                "taken" => InviteOutcome.Taken,
                "short" => InviteOutcome.Short,
                "shape" => InviteOutcome.Shape,
                "name" => InviteOutcome.Name,
                _ => InviteOutcome.Invalid,
            };
        }
        catch (HttpRequestException)
        {
            return InviteOutcome.Offline;
        }
    }

    public async Task<IReadOnlyList<StudyCard>> Studies()
    {
        try
        {
            using var response = await Send(HttpMethod.Get, "api/studies", null);
            if (!response.IsSuccessStatusCode)
                return [];
            return await response.Content.ReadFromJsonAsync<StudyCard[]>() ?? [];
        }
        catch (HttpRequestException)
        {
            return [];
        }
    }

    public async Task<StudySend> Upload(Stream stream, string fileName, string note, string name, string sex, int ageYears, int? ageMonths, string diagnosis, bool forSelf = false)
    {
        try
        {
            using var content = new MultipartFormDataContent();
            if (forSelf)
                content.Add(new StringContent("true"), "forSelf");
            content.Add(new StreamContent(stream), "file", fileName);
            content.Add(new StringContent(note), "note");
            content.Add(new StringContent(name), "name");
            content.Add(new StringContent(sex), "sex");
            content.Add(new StringContent(ageYears.ToString(System.Globalization.CultureInfo.InvariantCulture)), "ageYears");
            if (ageMonths is int months)
                content.Add(new StringContent(months.ToString(System.Globalization.CultureInfo.InvariantCulture)), "ageMonths");
            content.Add(new StringContent(diagnosis), "diagnosis");
            using var request = new HttpRequestMessage(HttpMethod.Post, "api/studies") { Content = content };
            request.SetBrowserRequestCredentials(BrowserRequestCredentials.Include);
            using var response = await http.SendAsync(request);
            if (response.IsSuccessStatusCode)
                return new StudySend(await response.Content.ReadFromJsonAsync<StudyCard>(), null);
            return new StudySend(null, await ReadError(response) ?? "offline");
        }
        catch (HttpRequestException)
        {
            return new StudySend(null, "offline");
        }
    }

    public async Task<byte[]?> StudyFile(string id)
    {
        try
        {
            using var response = await Send(HttpMethod.Get, "api/studies/" + Uri.EscapeDataString(id) + "/file", null);
            if (!response.IsSuccessStatusCode)
                return null;
            return await response.Content.ReadAsByteArrayAsync();
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    public async Task<string?> Accept(string id, int rubles, int waitMinutes)
    {
        try
        {
            using var response = await Send(HttpMethod.Post, "api/studies/" + Uri.EscapeDataString(id) + "/accept", new DoorAcceptStudy(rubles, waitMinutes));
            if (response.IsSuccessStatusCode)
                return null;
            return await ReadError(response) ?? "offline";
        }
        catch (HttpRequestException)
        {
            return "offline";
        }
    }

    public async Task<string?> SetPrice(string id, int rubles)
    {
        try
        {
            using var response = await Send(HttpMethod.Post, "api/studies/" + Uri.EscapeDataString(id) + "/price", new DoorPrice(rubles));
            if (response.IsSuccessStatusCode)
                return null;
            return await ReadError(response) ?? "offline";
        }
        catch (HttpRequestException)
        {
            return "offline";
        }
    }

    public async Task<IReadOnlyList<OrganizationAccount>> Organizations()
    {
        try
        {
            using var response = await Send(HttpMethod.Get, "api/organizations", null);
            if (!response.IsSuccessStatusCode)
                return [];
            return await response.Content.ReadFromJsonAsync<OrganizationAccount[]>() ?? [];
        }
        catch (HttpRequestException)
        {
            return [];
        }
    }

    public async Task<string?> SavePrices(string login, int routine, int day, int night, int full)
    {
        try
        {
            var url = "api/organizations/" + Uri.EscapeDataString(login) + "/prices";
            using var response = await Send(HttpMethod.Post, url, new DoorPrices(routine, day, night, full));
            if (response.IsSuccessStatusCode)
                return null;
            return await ReadError(response) ?? "offline";
        }
        catch (HttpRequestException)
        {
            return "offline";
        }
    }

    public async Task<string?> Repay(string login, int rubles)
    {
        try
        {
            var url = "api/organizations/" + Uri.EscapeDataString(login) + "/repay";
            using var response = await Send(HttpMethod.Post, url, new DoorRepay(rubles));
            if (response.IsSuccessStatusCode)
                return null;
            return await ReadError(response) ?? "offline";
        }
        catch (HttpRequestException)
        {
            return "offline";
        }
    }

    public async Task<int?> Balance()
    {
        try
        {
            using var response = await Send(HttpMethod.Get, "api/balance", null);
            if (!response.IsSuccessStatusCode)
                return null;
            return (await response.Content.ReadFromJsonAsync<DoorDebt>())?.Debt;
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    public async Task<SiteDesk?> Desk()
    {
        try
        {
            using var response = await Send(HttpMethod.Get, "api/admin", null);
            if (!response.IsSuccessStatusCode)
                return null;
            return await response.Content.ReadFromJsonAsync<SiteDesk>();
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    public async Task<bool> RemoveAccount(string login)
    {
        try
        {
            var url = "api/admin/accounts/" + Uri.EscapeDataString(login);
            using var response = await Send(HttpMethod.Delete, url, null);
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    public async Task<bool> RevokeInvites()
    {
        try
        {
            using var response = await Send(HttpMethod.Post, "api/admin/invites/revoke", null);
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    public async Task<string?> SendConclusion(string id, string text)
    {
        try
        {
            using var response = await Send(HttpMethod.Post, "api/studies/" + Uri.EscapeDataString(id) + "/conclusion", new DoorConclusion(text));
            if (response.IsSuccessStatusCode)
                return null;
            return await ReadError(response) ?? "offline";
        }
        catch (HttpRequestException)
        {
            return "offline";
        }
    }

    private async Task<HttpResponseMessage> Send(HttpMethod method, string url, object? body)
    {
        var request = new HttpRequestMessage(method, url);
        request.SetBrowserRequestCredentials(BrowserRequestCredentials.Include);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        return await http.SendAsync(request);
    }

    private static async Task<string?> ReadError(HttpResponseMessage response)
    {
        try
        {
            return (await response.Content.ReadFromJsonAsync<DoorError>())?.Error;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record DoorSignIn(string Login, string Password);

    private sealed record DoorAccept(string Login, string Password, string? Name);

    private sealed record DoorRegister(string Name, string Login, string Password);

    private sealed record DoorConclusion(string Text);

    private sealed record DoorAcceptStudy(int Rubles, int WaitMinutes);

    private sealed record DoorPrice(int Rubles);

    private sealed record DoorPrices(int Routine, int Day, int Night, int Full);

    private sealed record DoorRepay(int Rubles);

    private sealed record DoorDebt(int Debt);

    private sealed record InviteUrl(string Url);

    private sealed record InviteKindBody(string? Role);

    private sealed record DoorError(string? Error);
}

public sealed record StudyCard(
    string Id,
    string ClientName,
    string FileName,
    string Note,
    DateTimeOffset RequestedAt,
    string? Conclusion,
    DateTimeOffset? ConcludedAt,
    string SenderName = "",
    int? Minutes = null,
    int? Channels = null,
    int? ListRubles = null,
    int? AgreedRubles = null,
    int? WaitMinutes = null,
    int? ChargedRubles = null,
    string? Reply = null,
    string? Reading = null,
    string Sex = "",
    int? AgeYears = null,
    int? AgeMonths = null,
    string Diagnosis = "",
    string VideoName = "",
    bool VideoReady = false);

public sealed record OrganizationAccount(string Login, string Name, int Debt, int Routine, int Day, int Night, int Full, bool Confirmed = false);

public sealed record StudySend(StudyCard? Card, string? Error);
