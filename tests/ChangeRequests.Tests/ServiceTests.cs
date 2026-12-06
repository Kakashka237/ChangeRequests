using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace ChangeRequests.Tests;

[CollectionDefinition("api", DisableParallelization = true)]
public class ApiCollection : ICollectionFixture<ApiFactory>;

public class ApiFactory : WebApplicationFactory<Program>
{
    public const string ConnectionString =
        "Host=localhost;Port=5432;Database=change_requests_test;Username=postgres;Password=1325";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Default", ConnectionString);
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = ConnectionString
            });
        });
    }
}

[Collection("api")]
public class ServiceTests
{
    private readonly ApiFactory _factory;

    public ServiceTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Password_is_stored_as_hash()
    {
        await using var connection = new NpgsqlConnection(ApiFactory.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT password_hash FROM users WHERE login = 'admin'", connection);
        var hash = (string)(await command.ExecuteScalarAsync() ?? "");
        Assert.NotEqual("admin123", hash);
        Assert.StartsWith("$2", hash);
    }

    [Fact]
    public async Task Login_roles_export_and_search_are_protected()
    {
        using var admin = await Login("admin", "admin123");
        using var developer = await Login("developer", "developer123");

        var bad = await _factory.CreateClient().PostAsJsonAsync("/api/auth/login", new { login = "admin", password = "no" });
        Assert.Equal(HttpStatusCode.Unauthorized, bad.StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await developer.GetAsync("/api/admin/journal")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await developer.GetAsync("/api/reports/export")).StatusCode);

        var export = await admin.GetAsync("/api/reports/export");
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        var bytes = await export.Content.ReadAsByteArrayAsync();
        Assert.Equal((byte)'P', bytes[0]);
        Assert.Equal((byte)'K', bytes[1]);

        var injected = await admin.GetAsync("/api/tickets?search=" + Uri.EscapeDataString("' OR 1=1 --"));
        var injectedBody = await injected.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, injectedBody.GetProperty("items").GetArrayLength());

        var lookups = await admin.GetFromJsonAsync<JsonElement>("/api/lookups");
        Assert.Contains(lookups.GetProperty("statuses").EnumerateArray(),
            item => item.GetProperty("code").GetString() == "review");
    }

    [Fact]
    public async Task Create_filter_overdue_and_metrics()
    {
        using var manager = await Login("manager", "manager123");
        var lookups = await manager.GetFromJsonAsync<JsonElement>("/api/lookups");
        var statusId = lookups.GetProperty("statuses").EnumerateArray()
            .First(item => item.GetProperty("code").GetString() == "new")
            .GetProperty("id").GetInt32();
        var applicationId = lookups.GetProperty("applications")[0].GetProperty("id").GetInt32();
        var assigneeId = lookups.GetProperty("users").EnumerateArray()
            .First(item => item.GetProperty("login").GetString() == "developer")
            .GetProperty("id").GetInt32();
        var title = "Проверка API " + Guid.NewGuid().ToString("N");

        var created = await manager.PostAsJsonAsync("/api/tickets", new
        {
            title,
            description = "Заявка для регрессионной проверки доработки.",
            applicationId,
            statusId,
            priority = "high",
            requestType = "bug",
            assigneeId,
            dueDate = DateOnly.FromDateTime(DateTime.Today.AddDays(-1)),
            category = "api",
            estimatedHours = 3.5
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var found = await manager.GetAsync("/api/tickets?search=" + Uri.EscapeDataString(title));
        var foundBody = await found.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, foundBody.GetProperty("items").GetArrayLength());
        var id = foundBody.GetProperty("items")[0].GetProperty("id").GetInt32();

        using var developer = await Login("developer", "developer123");
        var denied = await developer.DeleteAsync("/api/tickets/" + id);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        var scan = await manager.PostAsync("/api/notifications/scan", null);
        scan.EnsureSuccessStatusCode();
        var notices = await manager.GetFromJsonAsync<JsonElement>("/api/notifications");
        Assert.Contains(title, notices.ToString());

        var metrics = await manager.GetFromJsonAsync<JsonElement>("/api/metrics");
        Assert.Contains(metrics.GetProperty("indexes").EnumerateArray(),
            item => item.GetString() == "ix_tickets_status");
        Assert.True(metrics.GetProperty("databaseSizeMb").GetDouble() > 0);
    }

    [Fact]
    public async Task Backup_creates_sql_file()
    {
        using var admin = await Login("admin", "admin123");
        var response = await admin.PostAsync("/api/admin/backup", null);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.StartsWith("change_requests_", body.GetProperty("fileName").GetString());
        Assert.True(body.GetProperty("sizeBytes").GetInt64() > 0);
    }

    private async Task<HttpClient> Login(string login, string password)
    {
        var client = _factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/login", new { login, password });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.GetProperty("token").GetString());
        return client;
    }
}
