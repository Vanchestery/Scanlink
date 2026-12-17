using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Components.WebAssembly.Server;
using Microsoft.AspNetCore.Http.Features;
using Scanlink.Edf;
using Scanlink.Host;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = StudyStore.MaxBytes;
});
builder.Services.Configure<FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = StudyStore.MaxBytes;
});
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "scanlink.auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.SlidingExpiration = true;
        options.ExpireTimeSpan = TimeSpan.FromDays(14);
        options.Events.OnRedirectToLogin = context =>
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        };
        options.Events.OnRedirectToAccessDenied = context =>
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };
    });
builder.Services.AddAuthorization();
builder.Services.AddSingleton(CreateDoor);
builder.Services.AddSingleton(CreateTelegram);
builder.Services.AddSingleton<YanDesk>();
builder.Services.AddHostedService<TelegramLink>();

var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
app.Use(async (context, next) =>
{
    var path = context.Request.Path.Value;
    if (path is not null
        && path.StartsWith("/js/trace.", StringComparison.Ordinal)
        && path.EndsWith(".js", StringComparison.Ordinal))
        context.Request.Path = "/js/trace.js";
    context.Response.OnStarting(() =>
    {
        var name = context.Request.Path.Value ?? "";
        if (name is "/" or "/index.html" or "/css/app.css"
            || name.Contains("blazor.boot", StringComparison.Ordinal)
            || name.Contains("blazor.webassembly", StringComparison.Ordinal))
            context.Response.Headers.CacheControl = "no-cache";
        return Task.CompletedTask;
    });
    await next();
});
app.UseBlazorFrameworkFiles();
app.UseStaticFiles();

app.MapGet("/api/session", (ClaimsPrincipal user) =>
{
    if (user.Identity?.IsAuthenticated != true)
        return Results.Unauthorized();
    return Results.Ok(new
    {
        login = user.Identity.Name,
        role = user.FindFirstValue(ClaimTypes.Role),
        name = user.FindFirstValue(ClaimTypes.GivenName) ?? "",
    });
});

app.MapPost("/api/login", async (LoginBody body, PracticeDoor door, HttpContext http) =>
{
    if (!door.IsConfigured)
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

    var account = door.Authenticate(body.Login ?? "", body.Password ?? "");
    if (account is null)
        return Results.Unauthorized();

    await SignIn(http, account);
    return Results.NoContent();
});

app.MapPost("/api/logout", async (HttpContext http) =>
{
    await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.NoContent();
});

app.MapPost("/api/invites", (ClaimsPrincipal user, PracticeDoor door, HttpContext http) =>
    InviteLink(user, door, http, DoorRole.Reader));

app.MapPost("/api/invites/sending", (ClaimsPrincipal user, PracticeDoor door, HttpContext http) =>
    InviteLink(user, door, http, DoorRole.Sender));

app.MapGet("/api/invites/{token}", (string token, PracticeDoor door) =>
{
    var role = door.InviteRole(token, DateTimeOffset.UtcNow);
    return role is null ? Results.NotFound() : Results.Ok(new { role = DoorAccounts.RoleName(role.Value) });
});

app.MapPost("/api/invites/{token}/accept", async (string token, AcceptBody body, PracticeDoor door, HttpContext http) =>
{
    if (!door.IsConfigured)
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

    var acceptance = door.AcceptInvite(token, body.Login ?? "", body.Password ?? "", DateTimeOffset.UtcNow, body.Name ?? "");
    if (acceptance.Fault != InviteFault.None)
        return AsFault(acceptance.Fault);

    var named = door.Named(acceptance.Login!);
    if (named is null)
        return Results.StatusCode(StatusCodes.Status500InternalServerError);
    await SignIn(http, named);
    return Results.NoContent();
});

app.MapPost("/api/register", async (RegisterBody body, PracticeDoor door, HttpContext http) =>
{
    if (!door.IsConfigured)
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

    var acceptance = door.RegisterClient(body.Name ?? "", body.Login ?? "", body.Password ?? "", DateTimeOffset.UtcNow);
    if (acceptance.Fault != InviteFault.None)
        return AsFault(acceptance.Fault);

    await SignIn(http, new DoorAccount(acceptance.Login!, "", DoorRole.Client, (body.Name ?? "").Trim()));
    return Results.NoContent();
});

app.MapGet("/api/studies", (ClaimsPrincipal user, PracticeDoor door) =>
{
    if (RoleOf(user) is not DoorRole.Doctor and not DoorRole.Client and not DoorRole.Sender)
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    return Results.Ok(door.Studies(user.Identity!.Name!, RoleOf(user)!.Value));
});

app.MapPost("/api/studies", async (HttpContext http, PracticeDoor door, TelegramDoor telegram) =>
{
    if (RoleOf(http.User) is not DoorRole.Client and not DoorRole.Sender)
        return Results.StatusCode(StatusCodes.Status403Forbidden);

    var form = await http.Request.ReadFormAsync();
    var file = form.Files.GetFile("file");
    if (file is null)
        return Results.Json(new { error = "empty" }, statusCode: StatusCodes.Status400BadRequest);

    await using var stream = file.OpenReadStream();
    var login = http.User.Identity!.Name!;
    var ageText = form["ageYears"].ToString();
    if (!int.TryParse(ageText.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var ageYears))
        return AsStudyFault(StudyFault.Age);
    int? ageMonths = null;
    if (ageYears < 2)
    {
        var monthText = form["ageMonths"].ToString();
        if (!int.TryParse(monthText.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var months))
            return AsStudyFault(StudyFault.Age);
        ageMonths = months;
    }

    var result = door.SubmitStudy(
        login,
        form["name"].ToString(),
        file.FileName,
        stream,
        form["note"].ToString(),
        DateTimeOffset.UtcNow,
        form["sex"].ToString(),
        ageYears,
        ageMonths,
        form["diagnosis"].ToString(),
        form["forSelf"].ToString() == "true");
    if (result.Fault != StudyFault.None)
        return AsStudyFault(result.Fault);
    if (result.Card is not null)
    {
        try
        {
            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var notice = await telegram.Send(
                door.NoticeFor(result.Card.Id, login, result.Card.Note),
                cancel.Token,
                door.WaitRows(result.Card.Id));
            door.RememberTelegram(result.Card.Id, notice);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            app.Logger.LogWarning("Оповещение в Телеграм не ушло.");
        }
    }

    var named = door.Named(login);
    if (named is not null)
        await SignIn(http, named);
    return Results.Ok(result.Card);
}).DisableAntiforgery();

app.MapGet("/api/studies/{id}/file", (string id, ClaimsPrincipal user, PracticeDoor door) =>
{
    var role = RoleOf(user);
    if (role is not DoorRole.Doctor and not DoorRole.Client and not DoorRole.Sender)
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    var opened = door.OpenStudy(id, user.Identity!.Name!, role.Value);
    if (opened is null)
        return Results.NotFound();
    return Results.File(opened.Value.Stream, "application/octet-stream", opened.Value.FileName, enableRangeProcessing: true);
});

app.MapGet("/api/studies/{id}/preface", (string id, ClaimsPrincipal user, PracticeDoor door) =>
{
    var opened = OpenTape(id, user, door);
    if (opened.Result is not null)
        return opened.Result;
    using (opened.Stream)
        return StudyTape.Preface(opened.Stream!);
});

app.MapGet("/api/studies/{id}/onsets", (string id, ClaimsPrincipal user, PracticeDoor door) =>
{
    var opened = OpenTape(id, user, door);
    if (opened.Result is not null)
        return opened.Result;
    using (opened.Stream)
        return Results.Ok(StudyTape.Onsets(TapeKey(id, opened.Stream!), opened.Stream!));
});

app.MapGet("/api/studies/{id}/samples", (string id, double start, double seconds, ClaimsPrincipal user, PracticeDoor door) =>
{
    var opened = OpenTape(id, user, door);
    if (opened.Result is not null)
        return opened.Result;
    using (opened.Stream)
        return StudyTape.Samples(TapeKey(id, opened.Stream!), opened.Stream!, start, seconds);
});

app.MapGet("/api/studies/{id}/marks", (string id, ClaimsPrincipal user, PracticeDoor door) =>
{
    var opened = OpenTape(id, user, door);
    if (opened.Result is not null)
        return opened.Result;
    using (opened.Stream)
        return StudyTape.Marks(opened.Stream!);
});

app.MapPost("/api/studies/{id}/video", (string id, VideoBody body, ClaimsPrincipal user, PracticeDoor door) =>
{
    var role = RoleOf(user);
    if (role is not DoorRole.Client and not DoorRole.Sender)
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    var login = user.Identity!.Name!;
    var fault = door.StartVideo(id, login, role.Value, body.Name ?? "", body.Total);
    if (fault != StudyFault.None)
        return AsStudyFault(fault);
    return Results.Ok(door.Video(id, login, role.Value));
});

app.MapPut("/api/studies/{id}/video", async (string id, long offset, HttpContext http, PracticeDoor door) =>
{
    var role = RoleOf(http.User);
    if (role is not DoorRole.Client and not DoorRole.Sender)
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    var buffer = new byte[StudyStore.VideoChunkBytes + 1];
    var length = 0;
    int read;
    while (length < buffer.Length && (read = await http.Request.Body.ReadAsync(buffer.AsMemory(length))) > 0)
        length += read;
    var (fault, progress) = door.AppendVideo(id, http.User.Identity!.Name!, role.Value, offset, buffer.AsSpan(0, length));
    return fault switch
    {
        StudyFault.None or StudyFault.Closed => Results.Ok(progress),
        StudyFault.Offset => Results.Json(progress, statusCode: StatusCodes.Status409Conflict),
        _ => AsStudyFault(fault),
    };
});

app.MapGet("/api/studies/{id}/video/progress", (string id, ClaimsPrincipal user, PracticeDoor door) =>
{
    var role = RoleOf(user);
    if (role is not DoorRole.Doctor and not DoorRole.Client and not DoorRole.Sender)
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    var progress = door.Video(id, user.Identity!.Name!, role.Value);
    return progress is null ? Results.NotFound() : Results.Ok(progress);
});

app.MapGet("/api/studies/{id}/video", (string id, ClaimsPrincipal user, PracticeDoor door) =>
{
    var role = RoleOf(user);
    if (role is not DoorRole.Doctor and not DoorRole.Client and not DoorRole.Sender)
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    var opened = door.OpenVideo(id, user.Identity!.Name!, role.Value);
    if (opened is null)
        return Results.NotFound();
    return Results.File(opened.Value.Stream, opened.Value.ContentType, enableRangeProcessing: true);
});

app.MapGet("/api/studies/{id}/shots", (string id, ClaimsPrincipal user, PracticeDoor door) =>
{
    if (RoleOf(user) != DoorRole.Doctor)
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    var shots = door.Shots(id, user.Identity!.Name!, DoorRole.Doctor);
    return shots is null ? Results.NotFound() : Results.Ok(new { ids = shots });
});

app.MapPost("/api/studies/{id}/shots", async (string id, HttpContext http, PracticeDoor door) =>
{
    if (RoleOf(http.User) != DoorRole.Doctor)
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    var buffer = new byte[StudyStore.MaxShotBytes + 1];
    var length = 0;
    int read;
    while (length < buffer.Length && (read = await http.Request.Body.ReadAsync(buffer.AsMemory(length))) > 0)
        length += read;
    var (fault, shotId) = door.AddShot(id, http.User.Identity!.Name!, DoorRole.Doctor, buffer.AsSpan(0, length));
    return fault == StudyFault.None ? Results.Ok(new { id = shotId }) : AsStudyFault(fault);
}).DisableAntiforgery();

app.MapGet("/api/studies/{id}/shots/{shotId}", (string id, string shotId, ClaimsPrincipal user, PracticeDoor door) =>
{
    if (RoleOf(user) != DoorRole.Doctor)
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    var opened = door.OpenShot(id, shotId, user.Identity!.Name!, DoorRole.Doctor);
    if (opened is null)
        return Results.NotFound();
    return Results.File(opened.Value.Stream, "application/pdf");
});

app.MapPost("/api/studies/{id}/protocol", async (string id, HttpContext http, PracticeDoor door) =>
{
    if (RoleOf(http.User) != DoorRole.Doctor)
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    using var buffer = new MemoryStream();
    var chunk = new byte[64 * 1024];
    int read;
    while ((read = await http.Request.Body.ReadAsync(chunk)) > 0)
    {
        if (buffer.Length + read > StudyStore.MaxBytes)
            return AsStudyFault(StudyFault.Size);
        buffer.Write(chunk, 0, read);
    }

    var fault = door.SaveProtocol(id, http.User.Identity!.Name!, DoorRole.Doctor, buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
    return fault == StudyFault.None ? Results.NoContent() : AsStudyFault(fault);
}).DisableAntiforgery();

app.MapGet("/api/studies/{id}/protocol", (string id, ClaimsPrincipal user, PracticeDoor door) =>
    Paper(id, user, door.OpenProtocol));

app.MapPost("/api/studies/{id}/tape", async (string id, HttpContext http, PracticeDoor door) =>
{
    if (RoleOf(http.User) != DoorRole.Doctor)
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    using var buffer = new MemoryStream();
    var chunk = new byte[64 * 1024];
    int read;
    while ((read = await http.Request.Body.ReadAsync(chunk)) > 0)
    {
        if (buffer.Length + read > StudyStore.MaxBytes)
            return AsStudyFault(StudyFault.Size);
        buffer.Write(chunk, 0, read);
    }

    var fault = door.SaveTape(id, http.User.Identity!.Name!, DoorRole.Doctor, buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
    return fault == StudyFault.None ? Results.NoContent() : AsStudyFault(fault);
}).DisableAntiforgery();

app.MapGet("/api/studies/{id}/tape", (string id, ClaimsPrincipal user, PracticeDoor door) =>
    Paper(id, user, door.OpenTape));

app.MapGet("/api/studies/{id}/signed", (string id, ClaimsPrincipal user, PracticeDoor door) =>
    Paper(id, user, door.OpenSigned));

app.MapPost("/api/studies/{id}/signed", async (string id, HttpContext http, PracticeDoor door) =>
{
    if (RoleOf(http.User) != DoorRole.Doctor)
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    using var buffer = new MemoryStream();
    var chunk = new byte[64 * 1024];
    int read;
    while ((read = await http.Request.Body.ReadAsync(chunk)) > 0)
    {
        if (buffer.Length + read > StudyStore.MaxBytes)
            return AsStudyFault(StudyFault.Size);
        buffer.Write(chunk, 0, read);
    }

    var fault = door.SaveSigned(id, http.User.Identity!.Name!, DoorRole.Doctor, buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
    return fault == StudyFault.None ? Results.NoContent() : AsStudyFault(fault);
}).DisableAntiforgery();

app.MapPost("/api/studies/{id}/release", (string id, ClaimsPrincipal user, PracticeDoor door) =>
{
    if (RoleOf(user) != DoorRole.Doctor)
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    var fault = door.ReleaseConclusion(id, user.Identity!.Name!, DoorRole.Doctor);
    return fault == StudyFault.None ? Results.NoContent() : AsStudyFault(fault);
});

app.MapPost("/api/studies/{id}/release-unsigned", (string id, ClaimsPrincipal user, PracticeDoor door) =>
{
    if (RoleOf(user) != DoorRole.Doctor)
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    var fault = door.ReleaseUnsigned(id, user.Identity!.Name!, DoorRole.Doctor);
    return fault == StudyFault.None ? Results.NoContent() : AsStudyFault(fault);
});

app.MapGet("/api/studies/{id}/conclusion.pdf", (string id, ClaimsPrincipal user, PracticeDoor door) =>
{
    var role = RoleOf(user);
    if (role is not (DoorRole.Client or DoorRole.Sender))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    var opened = door.OpenConclusion(id, user.Identity!.Name!, role.Value);
    if (opened is null)
        return Results.NotFound();
    return NamedDownload.Pdf(opened.Value.Stream, opened.Value.FileName);
});

app.MapDelete("/api/studies/{id}/shots/{shotId}", (string id, string shotId, ClaimsPrincipal user, PracticeDoor door) =>
{
    if (RoleOf(user) != DoorRole.Doctor)
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    var fault = door.RemoveShot(id, shotId, user.Identity!.Name!, DoorRole.Doctor);
    return fault == StudyFault.None ? Results.NoContent() : AsStudyFault(fault);
});

app.MapPost("/api/studies/{id}/conclusion", async (string id, ConclusionBody body, ClaimsPrincipal user, PracticeDoor door, TelegramDoor telegram) =>
{
    if (RoleOf(user) != DoorRole.Doctor)
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    var fault = door.Conclude(id, body.Text ?? "", DateTimeOffset.UtcNow);
    if (fault == StudyFault.None)
        await RetireNotice(telegram, door, id);
    return fault == StudyFault.None ? Results.NoContent() : AsStudyFault(fault);
});

app.MapPost("/api/studies/{id}/accept", async (string id, QuoteBody body, ClaimsPrincipal user, PracticeDoor door, TelegramDoor telegram) =>
{
    if (RoleOf(user) != DoorRole.Doctor)
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    var fault = door.AcceptPrivate(id, body.Rubles, body.WaitMinutes, DateTimeOffset.UtcNow);
    if (fault == StudyFault.None)
        await RetireNotice(telegram, door, id);
    return fault == StudyFault.None ? Results.NoContent() : AsStudyFault(fault);
});

app.MapPost("/api/studies/{id}/price", (string id, PriceBody body, ClaimsPrincipal user, PracticeDoor door) =>
{
    if (RoleOf(user) != DoorRole.Doctor)
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    var fault = door.SetHandPrice(id, body.Rubles);
    return fault == StudyFault.None ? Results.NoContent() : AsStudyFault(fault);
});

app.MapGet("/api/admin", (ClaimsPrincipal user, PracticeDoor door, TelegramDoor telegram) =>
{
    if (NotOperator(user) is IResult denied)
        return denied;
    return Results.Ok(door.Desk(telegram.HasToken, telegram.HasChat, DateTimeOffset.UtcNow));
});

app.MapDelete("/api/admin/accounts/{login}", (string login, ClaimsPrincipal user, PracticeDoor door) =>
{
    if (NotOperator(user) is IResult denied)
        return denied;
    return door.RemoveAccount(login, DateTimeOffset.UtcNow)
        ? Results.NoContent()
        : Results.NotFound();
});

app.MapPost("/api/admin/invites/revoke", (ClaimsPrincipal user, PracticeDoor door) =>
{
    if (NotOperator(user) is IResult denied)
        return denied;
    return Results.Ok(new { revoked = door.RevokeInvites(DateTimeOffset.UtcNow) });
});

app.MapGet("/api/organizations", (ClaimsPrincipal user, PracticeDoor door) =>
{
    if (RoleOf(user) != DoorRole.Doctor)
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    return Results.Ok(door.Organizations());
});

app.MapPost("/api/organizations/{login}/prices", (string login, PricesBody body, ClaimsPrincipal user, PracticeDoor door) =>
{
    if (RoleOf(user) != DoorRole.Doctor)
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    var fault = door.SetOrgPrices(login, body.Routine, body.Day, body.Night, body.Full, DateTimeOffset.UtcNow);
    return fault == StudyFault.None ? Results.NoContent() : AsStudyFault(fault);
});

app.MapPost("/api/organizations/{login}/repay", (string login, RepayBody body, ClaimsPrincipal user, PracticeDoor door) =>
{
    if (RoleOf(user) != DoorRole.Doctor)
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    var fault = door.Repay(login, body.Rubles, DateTimeOffset.UtcNow);
    return fault == StudyFault.None ? Results.NoContent() : AsStudyFault(fault);
});

app.MapGet("/api/payments/fresh", (ClaimsPrincipal user, PracticeDoor door) =>
{
    if (RoleOf(user) != DoorRole.Sender)
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    return Results.Ok(door.FreshPayments(user.Identity!.Name!));
});

app.MapPost("/api/payments/{index:int}/seen", (int index, ClaimsPrincipal user, PracticeDoor door) =>
{
    if (RoleOf(user) != DoorRole.Sender)
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    return door.MarkPaymentSeen(user.Identity!.Name!, index) ? Results.NoContent() : Results.NotFound();
});

app.MapGet("/api/balance", (ClaimsPrincipal user, PracticeDoor door) =>
{
    if (RoleOf(user) != DoorRole.Sender)
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    var debt = door.Debt(user.Identity!.Name!);
    return debt is null ? Results.NotFound() : Results.Ok(new { debt });
});

app.MapGet("/api/doctor/desk", (ClaimsPrincipal user, PracticeDoor door) =>
{
    if (RoleOf(user) != DoorRole.Doctor)
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    var desk = door.DoctorDesk(user.Identity!.Name!);
    return Results.Ok(new
    {
        name = desk.Name,
        institution = desk.Institution,
        logoDataUrl = desk.Logo,
        templates = desk.Templates.Select(item => new { name = item.Name, conclusion = item.Conclusion }),
    });
});

app.MapPut("/api/doctor/profile", (DoctorProfileBody body, ClaimsPrincipal user, PracticeDoor door) =>
{
    if (RoleOf(user) != DoorRole.Doctor)
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    var saved = door.SaveDoctorProfile(user.Identity!.Name!, body.Name ?? "", body.Institution ?? "", body.LogoDataUrl, DateTimeOffset.UtcNow);
    return saved ? Results.NoContent() : Results.Json(new { error = "invalid" }, statusCode: StatusCodes.Status400BadRequest);
});

app.MapPost("/api/doctor/templates", (DoctorTemplateBody body, ClaimsPrincipal user, PracticeDoor door) =>
    DoctorTemplate(user, door, body, create: true));

app.MapPut("/api/doctor/templates", (DoctorTemplateBody body, ClaimsPrincipal user, PracticeDoor door) =>
    DoctorTemplate(user, door, body, create: false));

app.MapFallbackToFile("index.html");
app.Run();

static PracticeDoor CreateDoor(IServiceProvider _)
{
    var seeds = DoorAccounts.FromEnvironment(DoorAccounts.ReadVariable);
    return new PracticeDoor(
        seeds,
        PracticeStore.Open(PracticeFile()),
        StudyStore.Open(Path.Combine(ScanlinkDirectory(), "studies")));
}

static TelegramDoor CreateTelegram(IServiceProvider _)
{
    var http = new HttpClient { Timeout = TimeSpan.FromSeconds(40) };
    return new TelegramDoor(
        http,
        DoorAccounts.ReadVariable(TelegramDoor.TokenVariable),
        DoorAccounts.ReadVariable(TelegramDoor.ChatVariable),
        Path.Combine(ScanlinkDirectory(), "telegram.chat"));
}

static string PracticeFile()
{
    var path = DoorAccounts.ReadVariable("SCANLINK_PRACTICE_FILE");
    if (string.IsNullOrWhiteSpace(path))
        path = PracticeStore.DefaultPath();
    return path.Trim();
}

static string ScanlinkDirectory()
{
    var directory = Path.GetDirectoryName(PracticeFile());
    if (string.IsNullOrEmpty(directory))
        directory = Path.GetDirectoryName(PracticeStore.DefaultPath())!;
    return directory;
}

static IResult? NotOperator(ClaimsPrincipal user)
{
    if (user.Identity?.IsAuthenticated != true)
        return Results.Unauthorized();
    return RoleOf(user) == DoorRole.Operator
        ? null
        : Results.StatusCode(StatusCodes.Status403Forbidden);
}

static string TapeKey(string id, Stream stream) => id + ":" + stream.Length;

static TapeOpen OpenTape(string id, ClaimsPrincipal user, PracticeDoor door)
{
    var role = RoleOf(user);
    if (role is not DoorRole.Doctor and not DoorRole.Client and not DoorRole.Sender)
        return new TapeOpen(Results.StatusCode(StatusCodes.Status403Forbidden), null);
    var opened = door.OpenStudy(id, user.Identity!.Name!, role.Value);
    return opened is null
        ? new TapeOpen(Results.NotFound(), null)
        : new TapeOpen(null, opened.Value.Stream);
}

static DoorRole? RoleOf(ClaimsPrincipal user)
{
    if (user.Identity?.IsAuthenticated != true)
        return null;
    return DoorAccounts.ParseRole(user.FindFirstValue(ClaimTypes.Role));
}

static IResult Paper(string id, ClaimsPrincipal user, Func<string, string, DoorRole, (Stream Stream, string FileName)?> open)
{
    var role = RoleOf(user);
    if (role is not (DoorRole.Doctor or DoorRole.Client or DoorRole.Sender))
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    var opened = open(id, user.Identity!.Name!, role.Value);
    return opened is null ? Results.NotFound() : NamedDownload.Pdf(opened.Value.Stream, opened.Value.FileName);
}

static IResult DoctorTemplate(ClaimsPrincipal user, PracticeDoor door, DoctorTemplateBody body, bool create)
{
    if (RoleOf(user) != DoorRole.Doctor)
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    var fault = create
        ? door.CreateDoctorTemplate(user.Identity!.Name!, body.Name ?? "", body.Conclusion ?? "", DateTimeOffset.UtcNow)
        : door.UpdateDoctorTemplate(user.Identity!.Name!, body.Name ?? "", body.Conclusion ?? "", DateTimeOffset.UtcNow);
    return fault switch
    {
        null => Results.NoContent(),
        "taken" => Results.Json(new { error = "taken" }, statusCode: StatusCodes.Status409Conflict),
        "missing" => Results.Json(new { error = "missing" }, statusCode: StatusCodes.Status404NotFound),
        "text" => Results.Json(new { error = "text" }, statusCode: StatusCodes.Status400BadRequest),
        _ => Results.Json(new { error = "name" }, statusCode: StatusCodes.Status400BadRequest),
    };
}

static IResult AsFault(InviteFault fault) => fault switch
{
    InviteFault.Taken => Results.Json(new { error = "taken" }, statusCode: StatusCodes.Status409Conflict),
    InviteFault.Short => Results.Json(new { error = "short" }, statusCode: StatusCodes.Status400BadRequest),
    InviteFault.Name => Results.Json(new { error = "name" }, statusCode: StatusCodes.Status400BadRequest),
    InviteFault.Shape => Results.Json(new { error = "shape" }, statusCode: StatusCodes.Status400BadRequest),
    _ => Results.Json(new { error = "invalid" }, statusCode: StatusCodes.Status404NotFound),
};

static IResult AsStudyFault(StudyFault fault) => fault switch
{
    StudyFault.Type => Results.Json(new { error = "type" }, statusCode: StatusCodes.Status400BadRequest),
    StudyFault.Size => Results.Json(new { error = "size" }, statusCode: StatusCodes.Status400BadRequest),
    StudyFault.Empty => Results.Json(new { error = "empty" }, statusCode: StatusCodes.Status400BadRequest),
    StudyFault.Note => Results.Json(new { error = "note" }, statusCode: StatusCodes.Status400BadRequest),
    StudyFault.Name => Results.Json(new { error = "name" }, statusCode: StatusCodes.Status400BadRequest),
    StudyFault.Text => Results.Json(new { error = "text" }, statusCode: StatusCodes.Status400BadRequest),
    StudyFault.Closed => Results.Json(new { error = "closed" }, statusCode: StatusCodes.Status409Conflict),
    StudyFault.Price => Results.Json(new { error = "price" }, statusCode: StatusCodes.Status400BadRequest),
    StudyFault.Wait => Results.Json(new { error = "wait" }, statusCode: StatusCodes.Status400BadRequest),
    StudyFault.Amount => Results.Json(new { error = "amount" }, statusCode: StatusCodes.Status400BadRequest),
    StudyFault.Sex => Results.Json(new { error = "sex" }, statusCode: StatusCodes.Status400BadRequest),
    StudyFault.Age => Results.Json(new { error = "age" }, statusCode: StatusCodes.Status400BadRequest),
    StudyFault.Diagnosis => Results.Json(new { error = "diagnosis" }, statusCode: StatusCodes.Status400BadRequest),
    _ => Results.NotFound(),
};

static async Task RetireNotice(TelegramDoor telegram, PracticeDoor door, string id)
{
    var messages = door.TakeTelegram(id);
    if (messages.Count == 0)
        return;
    using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(8));
    await telegram.Retire(messages, cancel.Token);
}

static IResult InviteLink(ClaimsPrincipal user, PracticeDoor door, HttpContext http, DoorRole role)
{
    if (user.Identity?.IsAuthenticated != true)
        return Results.Unauthorized();
    if (user.FindFirstValue(ClaimTypes.Role) != DoorAccounts.RoleName(DoorRole.Doctor))
        return Results.StatusCode(StatusCodes.Status403Forbidden);

    var token = door.CreateInvite(DateTimeOffset.UtcNow, role);
    var url = $"{http.Request.Scheme}://{http.Request.Host}/invite/{token}";
    return Results.Ok(new { url });
}

static async Task SignIn(HttpContext http, DoorAccount account)
{
    var claims = new List<Claim>
    {
        new(ClaimTypes.Name, account.Login),
        new(ClaimTypes.Role, DoorAccounts.RoleName(account.Role)),
    };
    if (!string.IsNullOrEmpty(account.Name))
        claims.Add(new Claim(ClaimTypes.GivenName, account.Name));
    var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
    await http.SignInAsync(
        CookieAuthenticationDefaults.AuthenticationScheme,
        new ClaimsPrincipal(identity));
}

internal sealed record LoginBody(string? Login, string? Password);

internal sealed record AcceptBody(string? Login, string? Password, string? Name);

internal sealed record RegisterBody(string? Name, string? Login, string? Password);

internal sealed record ConclusionBody(string? Text);

internal sealed record VideoBody(string? Name, long Total);

internal sealed record QuoteBody(int Rubles, int WaitMinutes);

internal sealed record PriceBody(int Rubles);

internal sealed record PricesBody(int Routine, int Day, int Night, int Full);

internal sealed record RepayBody(int Rubles);

internal sealed record DoctorProfileBody(string? Name, string? Institution, string? LogoDataUrl);

internal sealed record DoctorTemplateBody(string? Name, string? Conclusion);
