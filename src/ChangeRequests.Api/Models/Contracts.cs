namespace ChangeRequests.Api.Models;

public static class RoleCodes
{
    public const string Developer = "developer";
    public const string Manager = "manager";
    public const string Administrator = "administrator";

    public static bool IsManager(string role) => role is Manager or Administrator;
}

public sealed class LoginRequest
{
    public string Login { get; set; } = "";
    public string Password { get; set; } = "";
}

public sealed class LoginResponse
{
    public string Token { get; set; } = "";
    public int UserId { get; set; }
    public string FullName { get; set; } = "";
    public string Role { get; set; } = "";
    public string RoleName { get; set; } = "";
}

public sealed class NamedItem
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

public sealed class VersionItem
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public string Name { get; set; } = "";
}

public sealed class UserItem
{
    public int Id { get; set; }
    public string Login { get; set; } = "";
    public string FullName { get; set; } = "";
    public string Role { get; set; } = "";
    public string RoleName { get; set; } = "";
    public bool IsActive { get; set; }
}

public sealed class CodedItem
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
}

public sealed class StatusItem
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsClosed { get; set; }
}

public sealed class LookupsDto
{
    public List<StatusItem> Statuses { get; set; } = [];
    public List<NamedItem> Applications { get; set; } = [];
    public List<VersionItem> Versions { get; set; } = [];
    public List<UserItem> Users { get; set; } = [];
    public List<CodedItem> Priorities { get; set; } = [];
    public List<CodedItem> RequestTypes { get; set; } = [];
    public List<CodedItem> Categories { get; set; } = [];
}

public sealed class TicketFilter
{
    public int? StatusId { get; set; }
    public string? Priority { get; set; }
    public int? ApplicationId { get; set; }
    public string? Search { get; set; }
    public bool Overdue { get; set; }
}

public sealed class TicketDto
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
    public DateTime? ClosedAt { get; set; }
    public string? Category { get; set; }
    public decimal? EstimatedHours { get; set; }
    public decimal? SpentHours { get; set; }
    public bool IsOverdue { get; set; }
}

public sealed class TicketListDto
{
    public List<TicketDto> Items { get; set; } = [];
    public int Total { get; set; }
    public int OpenCount { get; set; }
    public int OverdueCount { get; set; }
    public double ElapsedMs { get; set; }
}

public sealed class TicketWrite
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

public sealed class ReportRow
{
    public int Id { get; set; }
    public string Number { get; set; } = "";
    public string Title { get; set; } = "";
    public string ApplicationName { get; set; } = "";
    public string StatusName { get; set; } = "";
    public bool IsClosed { get; set; }
    public DateOnly? DueDate { get; set; }
    public int? DaysLeft { get; set; }
    public bool IsOverdue { get; set; }
    public string? AssigneeName { get; set; }
    public string? Category { get; set; }
    public decimal? EstimatedHours { get; set; }
    public decimal? SpentHours { get; set; }
}

public sealed class NotificationDto
{
    public long Id { get; set; }
    public int? TicketId { get; set; }
    public string? Number { get; set; }
    public string Message { get; set; } = "";
    public bool IsRead { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class NotificationListDto
{
    public int Unread { get; set; }
    public List<NotificationDto> Items { get; set; } = [];
}

public sealed class UserWrite
{
    public string Login { get; set; } = "";
    public string Password { get; set; } = "";
    public string LastName { get; set; } = "";
    public string FirstName { get; set; } = "";
    public string Role { get; set; } = "";
}

public sealed class UserUpdate
{
    public string Role { get; set; } = "";
    public bool IsActive { get; set; }
    public string? Password { get; set; }
}

public sealed class JournalRow
{
    public DateTime CreatedAt { get; set; }
    public string? Login { get; set; }
    public string Action { get; set; } = "";
    public string Entity { get; set; } = "";
    public int? EntityId { get; set; }
    public string? Details { get; set; }
}

public sealed class BackupInfo
{
    public string FileName { get; set; } = "";
    public long SizeBytes { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class RestoreRequest
{
    public string FileName { get; set; } = "";
}

public sealed class MetricsDto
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
