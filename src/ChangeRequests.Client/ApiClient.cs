using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace ChangeRequests.Client;

sealed class ApiException : Exception
{
    public int Status { get; }

    public ApiException(int status, string message) : base(message)
    {
        Status = status;
    }
}

sealed class ApiClient : IDisposable
{
    public const string BaseUrl = "http://localhost:5080";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _http = new() { BaseAddress = new Uri(BaseUrl), Timeout = TimeSpan.FromSeconds(30) };

    public Session? Session { get; private set; }

    public async Task<bool> IsUp()
    {
        try
        {
            using var source = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            var response = await _http.GetAsync("/api/health", source.Token);
            return response.IsSuccessStatusCode;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static void TryStartServer()
    {
        var project = FindApiProject();
        if (project == null)
        {
            return;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = "dotnet",
            Arguments = "run --project \"" + project + "\" --launch-profile http",
            WorkingDirectory = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(project)))!,
            UseShellExecute = true
        });
    }

    public async Task Login(string login, string password)
    {
        var response = await _http.PostAsJsonAsync("/api/auth/login", new { login, password }, Json);
        Session = await Read<Session>(response);
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Session.Token);
    }

    public Task<Lookups> GetLookups() => Get<Lookups>("/api/lookups");

    public Task<TicketList> GetTickets(int? statusId, string? priority, int? applicationId, string? search, bool overdue)
    {
        var parts = new List<string> { "overdue=" + (overdue ? "true" : "false") };
        if (statusId != null) parts.Add("statusId=" + statusId.Value);
        if (!string.IsNullOrWhiteSpace(priority)) parts.Add("priority=" + Uri.EscapeDataString(priority));
        if (applicationId != null) parts.Add("applicationId=" + applicationId.Value);
        if (!string.IsNullOrWhiteSpace(search)) parts.Add("search=" + Uri.EscapeDataString(search));
        return Get<TicketList>("/api/tickets?" + string.Join("&", parts));
    }

    public Task<Ticket> CreateTicket(TicketWrite input) => Send<Ticket>(HttpMethod.Post, "/api/tickets", input);
    public Task<Ticket> UpdateTicket(int id, TicketWrite input) => Send<Ticket>(HttpMethod.Put, "/api/tickets/" + id, input);

    public async Task DeleteTicket(int id)
    {
        var response = await _http.DeleteAsync("/api/tickets/" + id);
        await Ensure(response);
    }

    public Task<List<ReportRow>> GetReport() => Get<List<ReportRow>>("/api/reports/deadlines");

    public async Task<byte[]> Export()
    {
        var response = await _http.GetAsync("/api/reports/export");
        await Ensure(response);
        return await response.Content.ReadAsByteArrayAsync();
    }

    public Task<NotificationList> GetNotifications() => Get<NotificationList>("/api/notifications");

    public async Task<int> ScanOverdue()
    {
        var response = await _http.PostAsync("/api/notifications/scan", null);
        var body = await Read<JsonElement>(response);
        return body.GetProperty("created").GetInt32();
    }

    public async Task MarkRead(long id)
    {
        var response = await _http.PostAsync("/api/notifications/" + id + "/read", null);
        await Ensure(response);
    }

    public Task<Metrics> GetMetrics() => Get<Metrics>("/api/metrics");
    public Task<List<JournalRow>> GetJournal() => Get<List<JournalRow>>("/api/admin/journal");
    public Task<UserRow> CreateUser(object input) => Send<UserRow>(HttpMethod.Post, "/api/admin/users", input);
    public Task<UserRow> UpdateUser(int id, object input) => Send<UserRow>(HttpMethod.Put, "/api/admin/users/" + id, input);
    public Task<BackupInfo> Backup() => Send<BackupInfo>(HttpMethod.Post, "/api/admin/backup", new { });
    public Task<List<BackupInfo>> Backups() => Get<List<BackupInfo>>("/api/admin/backups");

    public async Task Restore(string fileName)
    {
        var response = await _http.PostAsJsonAsync("/api/admin/restore", new { fileName }, Json);
        await Ensure(response);
    }

    public void Dispose() => _http.Dispose();

    private async Task<T> Get<T>(string url)
    {
        var response = await _http.GetAsync(url);
        return await Read<T>(response);
    }

    private async Task<T> Send<T>(HttpMethod method, string url, object body)
    {
        var response = await _http.SendAsync(new HttpRequestMessage(method, url)
        {
            Content = JsonContent.Create(body, options: Json)
        });
        return await Read<T>(response);
    }

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
        {
            var message = body;
            try
            {
                using var document = JsonDocument.Parse(body);
                if (document.RootElement.TryGetProperty("error", out var error))
                {
                    message = error.GetString() ?? body;
                }
            }
            catch (Exception)
            {
                // Ответ не JSON — показываем как есть.
            }

            throw new ApiException((int)response.StatusCode, message);
        }

        if (string.IsNullOrWhiteSpace(body))
        {
            return default!;
        }

        return JsonSerializer.Deserialize<T>(body, Json)!;
    }

    private static async Task Ensure(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        await Read<JsonElement>(response);
    }

    private static string? FindApiProject()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null)
        {
            var path = Path.Combine(directory.FullName, "src", "ChangeRequests.Api", "ChangeRequests.Api.csproj");
            if (File.Exists(path))
            {
                return path;
            }

            directory = directory.Parent;
        }

        return null;
    }
}

sealed class Session
{
    public string Token { get; set; } = "";
    public int UserId { get; set; }
    public string FullName { get; set; } = "";
    public string Role { get; set; } = "";
    public string RoleName { get; set; } = "";
}

sealed class Lookups
{
    public List<StatusItem> Statuses { get; set; } = [];
    public List<NamedItem> Applications { get; set; } = [];
    public List<VersionItem> Versions { get; set; } = [];
    public List<UserRow> Users { get; set; } = [];
    public List<CodedItem> Priorities { get; set; } = [];
    public List<CodedItem> RequestTypes { get; set; } = [];
    public List<CodedItem> Categories { get; set; } = [];
}

sealed class NamedItem
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public override string ToString() => Name;
}

sealed class VersionItem
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public string Name { get; set; } = "";
    public override string ToString() => Name;
}

sealed class UserRow
{
    public int Id { get; set; }
    public string Login { get; set; } = "";
    public string FullName { get; set; } = "";
    public string Role { get; set; } = "";
    public string RoleName { get; set; } = "";
    public bool IsActive { get; set; }
    public override string ToString() => FullName + " (" + RoleName + ")";
}

sealed class CodedItem
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public override string ToString() => Name;
}

sealed class StatusItem
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsClosed { get; set; }
    public override string ToString() => Name;
}

sealed class TicketList
{
    public List<Ticket> Items { get; set; } = [];
    public int Total { get; set; }
    public int OpenCount { get; set; }
    public int OverdueCount { get; set; }
    public double ElapsedMs { get; set; }
}

sealed class Ticket
{
    public int Id { get; set; }
    public string Number { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public int ApplicationId { get; set; }
    public string ApplicationName { get; set; } = "";
    public int? VersionId { get; set; }
    public string? VersionName { get; set; }
    public int StatusId { get; set; }
    public string StatusCode { get; set; } = "";
    public string StatusName { get; set; } = "";
    public bool IsClosed { get; set; }
    public string Priority { get; set; } = "";
    public string RequestType { get; set; } = "";
    public int AuthorId { get; set; }
    public string AuthorName { get; set; } = "";
    public int? AssigneeId { get; set; }
    public string? AssigneeName { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateOnly? DueDate { get; set; }
    public string? Category { get; set; }
    public decimal? EstimatedHours { get; set; }
    public decimal? SpentHours { get; set; }
    public bool IsOverdue { get; set; }
}

sealed class TicketWrite
{
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public int ApplicationId { get; set; }
    public int? VersionId { get; set; }
    public int StatusId { get; set; }
    public string Priority { get; set; } = "medium";
    public string RequestType { get; set; } = "improvement";
    public int? AssigneeId { get; set; }
    public DateOnly? DueDate { get; set; }
    public string? Category { get; set; }
    public decimal? EstimatedHours { get; set; }
    public decimal? SpentHours { get; set; }
}

sealed class ReportRow
{
    public string Number { get; set; } = "";
    public string Title { get; set; } = "";
    public string ApplicationName { get; set; } = "";
    public string StatusName { get; set; } = "";
    public DateOnly? DueDate { get; set; }
    public int? DaysLeft { get; set; }
    public bool IsOverdue { get; set; }
    public string? AssigneeName { get; set; }
    public string? Category { get; set; }
    public decimal? EstimatedHours { get; set; }
    public decimal? SpentHours { get; set; }
}

sealed class NotificationList
{
    public int Unread { get; set; }
    public List<Notice> Items { get; set; } = [];
}

sealed class Notice
{
    public long Id { get; set; }
    public string? Number { get; set; }
    public string Message { get; set; } = "";
    public bool IsRead { get; set; }
    public DateTime CreatedAt { get; set; }
}

sealed class JournalRow
{
    public DateTime CreatedAt { get; set; }
    public string? Login { get; set; }
    public string Action { get; set; } = "";
    public string Entity { get; set; } = "";
    public int? EntityId { get; set; }
    public string? Details { get; set; }
}

sealed class BackupInfo
{
    public string FileName { get; set; } = "";
    public long SizeBytes { get; set; }
    public DateTime CreatedAt { get; set; }
}

sealed class Metrics
{
    public int RequestsLastMinute { get; set; }
    public double RequestsPerSecond { get; set; }
    public double AverageResponseMs { get; set; }
    public double LastResponseMs { get; set; }
    public double LastSqlMs { get; set; }
    public double CountQueryMs { get; set; }
    public double WorkingSetMb { get; set; }
    public double DatabaseSizeMb { get; set; }
    public long TicketCount { get; set; }
    public List<string> Indexes { get; set; } = [];
    public List<string> PlanByNumber { get; set; } = [];
    public List<string> PlanByStatus { get; set; } = [];
}
