using System.Globalization;
using System.Security.Claims;
using System.Text;
using ChangeRequests.Api.Infrastructure;
using ChangeRequests.Api.Models;
using ChangeRequests.Api.Security;
using ChangeRequests.Api.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

// Сервис учёта заявок на доработку ПО (ООО «ВК-ИТ»).
// Клиент WinForms ходит только в этот API и не открывает базу напрямую.

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var jwtKey = builder.Configuration["Jwt:Key"] ?? throw new InvalidOperationException("Не задан ключ JWT.");
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidAudience = builder.Configuration["Jwt:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
            ClockSkew = TimeSpan.FromMinutes(1)
        };
        options.Events = new JwtBearerEvents
        {
            OnChallenge = async context =>
            {
                context.HandleResponse();
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(new { error = "Требуется вход в систему." });
            },
            OnForbidden = async context =>
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new { error = "Недостаточно прав." });
            }
        };
    });
builder.Services.AddAuthorization();
builder.Services.AddSingleton<Db>();
builder.Services.AddSingleton<MetricsStore>();
builder.Services.AddSingleton<AuthService>();
builder.Services.AddSingleton<TicketRepository>();
builder.Services.AddSingleton<ReportService>();
builder.Services.AddSingleton<AdminService>();

var app = builder.Build();
var metrics = app.Services.GetRequiredService<MetricsStore>();
var development = app.Environment.IsDevelopment();

app.Use(async (context, next) =>
{
    var watch = System.Diagnostics.Stopwatch.StartNew();
    context.Response.OnStarting(() =>
    {
        context.Response.Headers["X-Elapsed-Ms"] = watch.Elapsed.TotalMilliseconds.ToString("0.###", CultureInfo.InvariantCulture);
        return Task.CompletedTask;
    });
    try
    {
        await next();
    }
    catch (AppException exception)
    {
        if (context.Response.HasStarted)
        {
            throw;
        }

        context.Response.StatusCode = exception.Status;
        await context.Response.WriteAsJsonAsync(new { error = exception.Message });
    }
    catch (Exception exception)
    {
        if (context.Response.HasStarted)
        {
            throw;
        }

        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await context.Response.WriteAsJsonAsync(new { error = development ? exception.Message : "Внутренняя ошибка сервера." });
    }
    finally
    {
        watch.Stop();
        metrics.AddRequest(context.Request.Method + " " + context.Request.Path, watch.Elapsed.TotalMilliseconds);
    }
});

app.UseSwagger();
app.UseSwaggerUI(options =>
{
    options.DocumentTitle = "Заявки на доработку ПО";
});
app.UseAuthentication();
app.UseAuthorization();

DatabaseBootstrap.ApplyAsync(app.Configuration).GetAwaiter().GetResult();

var api = app.MapGroup("/api");
api.MapGet("/health", () => Results.Ok(new { status = "ok" }));
api.MapPost("/auth/login", async (LoginRequest request, AuthService auth) =>
    Results.Ok(await auth.LoginAsync(request)));

var secured = api.MapGroup("").RequireAuthorization();
secured.MapGet("/lookups", async (TicketRepository repository) => Results.Ok(await repository.GetLookupsAsync()));
secured.MapGet("/tickets", async (
    int? statusId, string? priority, int? applicationId, string? search, bool? overdue,
    ClaimsPrincipal user, TicketRepository repository) =>
{
    var list = await repository.GetListAsync(new TicketFilter
    {
        StatusId = statusId,
        Priority = priority,
        ApplicationId = applicationId,
        Search = search,
        Overdue = overdue ?? false
    }, UserClaims.Id(user), UserClaims.Role(user));
    return Results.Ok(list);
});
secured.MapGet("/tickets/{id:int}", async (int id, ClaimsPrincipal user, TicketRepository repository) =>
    Results.Ok(await repository.GetAsync(id, UserClaims.Id(user), UserClaims.Role(user))));
secured.MapPost("/tickets", async (TicketWrite input, ClaimsPrincipal user, TicketRepository repository) =>
{
    var created = await repository.CreateAsync(UserClaims.Id(user), UserClaims.Role(user), input);
    return Results.Created("/api/tickets/" + created.Id, created);
});
secured.MapPut("/tickets/{id:int}", async (int id, TicketWrite input, ClaimsPrincipal user, TicketRepository repository) =>
    Results.Ok(await repository.UpdateAsync(id, UserClaims.Id(user), UserClaims.Role(user), input)));
secured.MapDelete("/tickets/{id:int}", async (int id, ClaimsPrincipal user, TicketRepository repository) =>
{
    await repository.DeleteAsync(id, UserClaims.Id(user), UserClaims.Role(user));
    return Results.NoContent();
});

secured.MapGet("/reports/deadlines", async (ClaimsPrincipal user, ReportService reports) =>
    Results.Ok(await reports.GetDeadlinesAsync(UserClaims.Role(user))));
secured.MapGet("/reports/export", async (ClaimsPrincipal user, ReportService reports) =>
{
    var bytes = await reports.ExportAsync(UserClaims.Id(user), UserClaims.Role(user));
    return Results.File(
        bytes,
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        "sroki.xlsx");
});

secured.MapGet("/notifications", async (ClaimsPrincipal user, TicketRepository repository) =>
    Results.Ok(await repository.GetNotificationsAsync(UserClaims.Id(user))));
secured.MapPost("/notifications/scan", async (ClaimsPrincipal user, TicketRepository repository) =>
{
    var created = await repository.ScanOverdueAsync(UserClaims.Id(user), UserClaims.Role(user));
    return Results.Ok(new { created });
});
secured.MapPost("/notifications/{id:long}/read", async (long id, ClaimsPrincipal user, TicketRepository repository) =>
{
    await repository.MarkReadAsync(id, UserClaims.Id(user));
    return Results.NoContent();
});

secured.MapGet("/metrics", async (TicketRepository repository) => Results.Ok(await repository.GetMetricsAsync()));

var admin = secured.MapGroup("/admin").RequireAuthorization(policy => policy.RequireRole(RoleCodes.Administrator));
admin.MapGet("/journal", async (AdminService adminService) => Results.Ok(await adminService.GetJournalAsync()));
admin.MapPost("/users", async (UserWrite input, ClaimsPrincipal user, AdminService adminService) =>
    Results.Ok(await adminService.CreateUserAsync(UserClaims.Id(user), input)));
admin.MapPut("/users/{id:int}", async (int id, UserUpdate input, ClaimsPrincipal user, AdminService adminService) =>
    Results.Ok(await adminService.UpdateUserAsync(UserClaims.Id(user), id, input)));
admin.MapPost("/backup", async (ClaimsPrincipal user, AdminService adminService) =>
    Results.Ok(await adminService.CreateBackupAsync(UserClaims.Id(user))));
admin.MapGet("/backups", (AdminService adminService) => Results.Ok(adminService.ListBackups()));
admin.MapPost("/restore", async (RestoreRequest request, ClaimsPrincipal user, AdminService adminService) =>
{
    await adminService.RestoreAsync(UserClaims.Id(user), request.FileName);
    return Results.Ok(new { restored = request.FileName });
});

app.Run();

public partial class Program
{
}

static class UserClaims
{
    public static int Id(ClaimsPrincipal user)
    {
        var value = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!int.TryParse(value, out var id))
        {
            throw new AppException(401, "Требуется вход в систему.");
        }

        return id;
    }

    public static string Role(ClaimsPrincipal user) =>
        user.FindFirstValue(ClaimTypes.Role) ?? throw new AppException(401, "Требуется вход в систему.");
}
