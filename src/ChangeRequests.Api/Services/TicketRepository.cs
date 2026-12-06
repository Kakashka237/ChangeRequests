using System.Diagnostics;
using ChangeRequests.Api.Infrastructure;
using ChangeRequests.Api.Models;
using Npgsql;
using NpgsqlTypes;

namespace ChangeRequests.Api.Services;

public sealed class TicketRepository
{
    private const string SelectSql = """
        SELECT
            t.id, t.number, t.title, t.description,
            t.application_id, a.name AS application_name,
            t.version_id, v.version_name,
            t.status_id, s.code AS status_code, s.name AS status_name, s.is_closed,
            t.priority, t.request_type,
            t.author_id, author.last_name || ' ' || author.first_name AS author_name,
            t.assignee_id,
            CASE WHEN assignee.id IS NULL THEN NULL ELSE assignee.last_name || ' ' || assignee.first_name END AS assignee_name,
            t.created_at, t.due_date, t.closed_at,
            t.category, t.estimated_hours, t.spent_hours,
            (s.is_closed = false AND t.due_date < CURRENT_DATE) AS is_overdue
        FROM tickets t
        JOIN applications a ON a.id = t.application_id
        JOIN statuses s ON s.id = t.status_id
        LEFT JOIN app_versions v ON v.id = t.version_id
        JOIN users author ON author.id = t.author_id
        LEFT JOIN users assignee ON assignee.id = t.assignee_id
        """;

    private static readonly HashSet<string> Priorities = ["low", "medium", "high", "critical"];
    private static readonly HashSet<string> Types = ["bug", "improvement", "feature"];
    private static readonly HashSet<string> Categories = ["interface", "api", "database", "performance", "security"];
    private static readonly HashSet<string> DeveloperStatuses = ["in_progress", "review", "done"];

    private readonly Db _db;
    private readonly MetricsStore _metrics;

    public TicketRepository(Db db, MetricsStore metrics)
    {
        _db = db;
        _metrics = metrics;
    }

    public async Task<LookupsDto> GetLookupsAsync()
    {
        var result = new LookupsDto
        {
            Priorities =
            [
                new CodedItem { Code = "low", Name = "Низкий" },
                new CodedItem { Code = "medium", Name = "Средний" },
                new CodedItem { Code = "high", Name = "Высокий" },
                new CodedItem { Code = "critical", Name = "Критический" }
            ],
            RequestTypes =
            [
                new CodedItem { Code = "bug", Name = "Ошибка" },
                new CodedItem { Code = "improvement", Name = "Доработка" },
                new CodedItem { Code = "feature", Name = "Новый функционал" }
            ],
            Categories =
            [
                new CodedItem { Code = "interface", Name = "Интерфейс" },
                new CodedItem { Code = "api", Name = "API" },
                new CodedItem { Code = "database", Name = "База данных" },
                new CodedItem { Code = "performance", Name = "Производительность" },
                new CodedItem { Code = "security", Name = "Безопасность" }
            ]
        };

        await using var connection = await _db.OpenAsync();
        await using (var command = new NpgsqlCommand(
            "SELECT id, code, name, is_closed FROM statuses ORDER BY id", connection))
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                result.Statuses.Add(new StatusItem
                {
                    Id = reader.GetInt32(0),
                    Code = reader.GetString(1),
                    Name = reader.GetString(2),
                    IsClosed = reader.GetBoolean(3)
                });
            }
        }

        await using (var command = new NpgsqlCommand("SELECT id, name FROM applications ORDER BY name", connection))
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                result.Applications.Add(new NamedItem { Id = reader.GetInt32(0), Name = reader.GetString(1) });
            }
        }

        await using (var command = new NpgsqlCommand(
            "SELECT id, application_id, version_name FROM app_versions ORDER BY version_name", connection))
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                result.Versions.Add(new VersionItem
                {
                    Id = reader.GetInt32(0),
                    ApplicationId = reader.GetInt32(1),
                    Name = reader.GetString(2)
                });
            }
        }

        const string usersSql = """
            SELECT u.id, u.login, u.last_name || ' ' || u.first_name, r.code, r.name, u.is_active
            FROM users u
            JOIN roles r ON r.id = u.role_id
            ORDER BY u.last_name, u.first_name
            """;
        await using (var command = new NpgsqlCommand(usersSql, connection))
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                result.Users.Add(new UserItem
                {
                    Id = reader.GetInt32(0),
                    Login = reader.GetString(1),
                    FullName = reader.GetString(2),
                    Role = reader.GetString(3),
                    RoleName = reader.GetString(4),
                    IsActive = reader.GetBoolean(5)
                });
            }
        }

        return result;
    }

    public async Task<TicketListDto> GetListAsync(TicketFilter filter, int userId, string role)
    {
        var search = NormalizeSearch(filter.Search);
        var priority = string.IsNullOrWhiteSpace(filter.Priority) ? null : filter.Priority.Trim();
        await using var connection = await _db.OpenAsync();

        var counts = new TicketListDto();
        const string countSql = """
            SELECT
                COUNT(*),
                COUNT(*) FILTER (WHERE s.is_closed = false),
                COUNT(*) FILTER (WHERE s.is_closed = false AND t.due_date < CURRENT_DATE)
            FROM tickets t
            JOIN statuses s ON s.id = t.status_id
            WHERE t.title NOT LIKE 'Нагрузочная заявка%'
              AND (@restrict = false OR t.author_id = @userId OR t.assignee_id = @userId)
            """;
        await using (var command = new NpgsqlCommand(countSql, connection))
        {
            AddVisibility(command, role, userId);
            await using var reader = await command.ExecuteReaderAsync();
            await reader.ReadAsync();
            counts.Total = reader.GetInt32(0);
            counts.OpenCount = reader.GetInt32(1);
            counts.OverdueCount = reader.GetInt32(2);
        }

        var sql = SelectSql + """
             WHERE t.title NOT LIKE 'Нагрузочная заявка%'
               AND (@restrict = false OR t.author_id = @userId OR t.assignee_id = @userId)
               AND (@statusId IS NULL OR t.status_id = @statusId)
               AND (@priority IS NULL OR t.priority = @priority)
               AND (@applicationId IS NULL OR t.application_id = @applicationId)
               AND (@search IS NULL OR t.title ILIKE @search OR t.number ILIKE @search OR t.description ILIKE @search)
               AND (@overdue = false OR (s.is_closed = false AND t.due_date < CURRENT_DATE))
             ORDER BY t.created_at DESC, t.id DESC
            """;

        var watch = Stopwatch.StartNew();
        await using (var command = new NpgsqlCommand(sql, connection))
        {
            AddVisibility(command, role, userId);
            Add(command, "statusId", NpgsqlDbType.Integer, filter.StatusId);
            Add(command, "priority", NpgsqlDbType.Text, priority);
            Add(command, "applicationId", NpgsqlDbType.Integer, filter.ApplicationId);
            Add(command, "search", NpgsqlDbType.Text, search == null ? null : "%" + search + "%");
            command.Parameters.Add("overdue", NpgsqlDbType.Boolean).Value = filter.Overdue;
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                counts.Items.Add(ReadTicket(reader));
            }
        }

        watch.Stop();
        counts.ElapsedMs = Math.Round(watch.Elapsed.TotalMilliseconds, 2);
        _metrics.SetSql(counts.ElapsedMs);
        return counts;
    }

    public async Task<TicketDto> GetAsync(int id, int userId, string role)
    {
        await using var connection = await _db.OpenAsync();
        var ticket = await FindVisibleAsync(connection, id, userId, role);
        return ticket ?? throw new AppException(404, "Заявка не найдена.");
    }

    public async Task<TicketDto> CreateAsync(int userId, string role, TicketWrite input)
    {
        Validate(input);
        await using var connection = await _db.OpenAsync();
        await EnsureReferencesAsync(connection, input);

        if (role == RoleCodes.Developer)
        {
            if (input.AssigneeId != null)
            {
                throw new AppException(403, "Назначать исполнителя может руководитель или администратор.");
            }

            var newStatusId = await ScalarIntAsync(connection, "SELECT id FROM statuses WHERE code = 'new'");
            if (input.StatusId != newStatusId)
            {
                throw new AppException(403, "Разработчик создаёт заявку только в статусе «Новая».");
            }
        }

        const string sql = """
            INSERT INTO tickets (
                number, title, description, application_id, version_id, status_id,
                priority, request_type, author_id, assignee_id, due_date,
                category, estimated_hours, spent_hours, closed_at)
            VALUES (
                'CR-' || lpad(nextval('ticket_number_seq')::text, 4, '0'),
                @title, @description, @applicationId, @versionId, @statusId,
                @priority, @requestType, @authorId, @assigneeId, @dueDate,
                @category, @estimatedHours, @spentHours,
                CASE WHEN (SELECT is_closed FROM statuses WHERE id = @statusId) THEN now() ELSE NULL END)
            RETURNING id
            """;

        int id;
        await using (var command = new NpgsqlCommand(sql, connection))
        {
            BindWrite(command, input);
            command.Parameters.Add("authorId", NpgsqlDbType.Integer).Value = userId;
            id = (int)(await command.ExecuteScalarAsync() ?? 0);
        }

        await Audit.WriteAsync(connection, userId, "create", "ticket", id, input.Title);
        return await FindVisibleAsync(connection, id, userId, role)
            ?? throw new AppException(500, "Заявка создана, но не прочиталась.");
    }

    public async Task<TicketDto> UpdateAsync(int id, int userId, string role, TicketWrite input)
    {
        Validate(input);
        await using var connection = await _db.OpenAsync();
        var current = await FindVisibleAsync(connection, id, userId, role)
            ?? throw new AppException(404, "Заявка не найдена.");
        await EnsureReferencesAsync(connection, input);
        await EnsureCanUpdateAsync(connection, current, input, userId, role);

        const string sql = """
            UPDATE tickets SET
                title = @title,
                description = @description,
                application_id = @applicationId,
                version_id = @versionId,
                status_id = @statusId,
                priority = @priority,
                request_type = @requestType,
                assignee_id = @assigneeId,
                due_date = @dueDate,
                category = @category,
                estimated_hours = @estimatedHours,
                spent_hours = @spentHours,
                closed_at = CASE
                    WHEN (SELECT is_closed FROM statuses WHERE id = @statusId) THEN COALESCE(closed_at, now())
                    ELSE NULL
                END
            WHERE id = @id
            """;

        await using (var command = new NpgsqlCommand(sql, connection))
        {
            BindWrite(command, input);
            command.Parameters.Add("id", NpgsqlDbType.Integer).Value = id;
            await command.ExecuteNonQueryAsync();
        }

        await Audit.WriteAsync(connection, userId, "update", "ticket", id,
            current.Number + ": " + current.StatusName + " → " + input.StatusId);
        return (await FindVisibleAsync(connection, id, userId, role))!;
    }

    public async Task DeleteAsync(int id, int userId, string role)
    {
        if (role != RoleCodes.Administrator)
        {
            throw new AppException(403, "Удалять заявки может только администратор.");
        }

        await using var connection = await _db.OpenAsync();
        var current = await FindVisibleAsync(connection, id, userId, role)
            ?? throw new AppException(404, "Заявка не найдена.");

        await using (var command = new NpgsqlCommand("DELETE FROM notifications WHERE ticket_id = @id", connection))
        {
            command.Parameters.Add("id", NpgsqlDbType.Integer).Value = id;
            await command.ExecuteNonQueryAsync();
        }

        await using (var command = new NpgsqlCommand("DELETE FROM tickets WHERE id = @id", connection))
        {
            command.Parameters.Add("id", NpgsqlDbType.Integer).Value = id;
            await command.ExecuteNonQueryAsync();
        }

        await Audit.WriteAsync(connection, userId, "delete", "ticket", id, current.Number + " " + current.Title);
    }

    public async Task<NotificationListDto> GetNotificationsAsync(int userId)
    {
        const string sql = """
            SELECT n.id, n.ticket_id, t.number, n.message, n.is_read, n.created_at
            FROM notifications n
            LEFT JOIN tickets t ON t.id = n.ticket_id
            WHERE n.user_id = @userId
            ORDER BY n.is_read, n.id DESC
            LIMIT 100
            """;

        var result = new NotificationListDto();
        await using var connection = await _db.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.Add("userId", NpgsqlDbType.Integer).Value = userId;
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var item = new NotificationDto
            {
                Id = reader.GetInt64(0),
                TicketId = reader.IsDBNull(1) ? null : reader.GetInt32(1),
                Number = reader.IsDBNull(2) ? null : reader.GetString(2),
                Message = reader.GetString(3),
                IsRead = reader.GetBoolean(4),
                CreatedAt = reader.GetDateTime(5)
            };
            result.Items.Add(item);
            if (!item.IsRead)
            {
                result.Unread++;
            }
        }

        return result;
    }

    public async Task MarkReadAsync(long id, int userId)
    {
        const string sql = """
            UPDATE notifications SET is_read = true
            WHERE id = @id AND user_id = @userId
            """;
        await using var connection = await _db.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.Add("id", NpgsqlDbType.Bigint).Value = id;
        command.Parameters.Add("userId", NpgsqlDbType.Integer).Value = userId;
        var updated = await command.ExecuteNonQueryAsync();
        if (updated == 0)
        {
            throw new AppException(404, "Уведомление не найдено.");
        }
    }

    public async Task<int> ScanOverdueAsync(int userId, string role)
    {
        if (!RoleCodes.IsManager(role))
        {
            throw new AppException(403, "Проверку просрочки запускает руководитель или администратор.");
        }

        await using var connection = await _db.OpenAsync();
        var tickets = new List<(int Id, string Number, string Title, int? AssigneeId)>();
        const string ticketSql = """
            SELECT t.id, t.number, t.title, t.assignee_id
            FROM tickets t
            JOIN statuses s ON s.id = t.status_id
            WHERE s.is_closed = false
              AND t.due_date < CURRENT_DATE
              AND t.title NOT LIKE 'Нагрузочная заявка%'
            """;
        await using (var command = new NpgsqlCommand(ticketSql, connection))
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                tickets.Add((
                    reader.GetInt32(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetInt32(3)));
            }
        }

        var recipients = new List<int>();
        const string staffSql = """
            SELECT u.id
            FROM users u
            JOIN roles r ON r.id = u.role_id
            WHERE u.is_active AND r.code IN ('manager', 'administrator')
            """;
        await using (var command = new NpgsqlCommand(staffSql, connection))
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                recipients.Add(reader.GetInt32(0));
            }
        }

        var created = 0;
        const string insertSql = """
            INSERT INTO notifications (user_id, ticket_id, message)
            SELECT @userId, @ticketId, @message
            WHERE NOT EXISTS (
                SELECT 1 FROM notifications
                WHERE user_id = @userId AND ticket_id = @ticketId AND created_at::date = CURRENT_DATE)
            """;

        foreach (var ticket in tickets)
        {
            var targets = new HashSet<int>(recipients);
            if (ticket.AssigneeId != null)
            {
                targets.Add(ticket.AssigneeId.Value);
            }

            foreach (var target in targets)
            {
                await using var command = new NpgsqlCommand(insertSql, connection);
                command.Parameters.Add("userId", NpgsqlDbType.Integer).Value = target;
                command.Parameters.Add("ticketId", NpgsqlDbType.Integer).Value = ticket.Id;
                command.Parameters.Add("message", NpgsqlDbType.Text).Value =
                    "Заявка " + ticket.Number + " просрочена: " + ticket.Title;
                created += await command.ExecuteNonQueryAsync();
            }
        }

        await Audit.WriteAsync(connection, userId, "scan_overdue", "notification", null,
            "Новых уведомлений: " + created);
        return created;
    }

    public async Task<MetricsDto> GetMetricsAsync()
    {
        await using var connection = await _db.OpenAsync();
        var result = new MetricsDto();
        var snapshot = _metrics.Snapshot();
        result.RequestsLastMinute = snapshot.RequestsLastMinute;
        result.RequestsPerSecond = snapshot.RequestsPerSecond;
        result.AverageResponseMs = snapshot.AverageResponseMs;
        result.LastResponseMs = snapshot.LastResponseMs;
        result.LastSqlMs = snapshot.LastSqlMs;
        result.WorkingSetMb = Math.Round(Process.GetCurrentProcess().WorkingSet64 / 1024d / 1024d, 2);

        var watch = Stopwatch.StartNew();
        await using (var command = new NpgsqlCommand("SELECT COUNT(*) FROM tickets", connection))
        {
            result.TicketCount = (long)(await command.ExecuteScalarAsync() ?? 0L);
        }

        watch.Stop();
        result.CountQueryMs = Math.Round(watch.Elapsed.TotalMilliseconds, 2);
        _metrics.SetSql(result.CountQueryMs);

        await using (var command = new NpgsqlCommand("SELECT pg_database_size(current_database())", connection))
        {
            var size = (long)(await command.ExecuteScalarAsync() ?? 0L);
            result.DatabaseSizeMb = Math.Round(size / 1024d / 1024d, 2);
        }

        await using (var command = new NpgsqlCommand(
            "SELECT indexname FROM pg_indexes WHERE tablename = 'tickets' ORDER BY 1", connection))
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                result.Indexes.Add(reader.GetString(0));
            }
        }

        result.PlanByNumber = await ExplainAsync(connection, """
            EXPLAIN (ANALYZE, BUFFERS)
            SELECT id FROM tickets WHERE number = 'CR-2500'
            """);
        result.PlanByStatus = await ExplainAsync(connection, """
            EXPLAIN (ANALYZE, BUFFERS)
            SELECT t.id
            FROM tickets t
            WHERE t.status_id = (SELECT id FROM statuses WHERE code = 'new')
              AND t.due_date < CURRENT_DATE
            """);
        return result;
    }

    private static async Task<List<string>> ExplainAsync(NpgsqlConnection connection, string sql)
    {
        var lines = new List<string>();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            lines.Add(reader.GetString(0));
        }

        return lines;
    }

    private async Task EnsureCanUpdateAsync(
        NpgsqlConnection connection,
        TicketDto current,
        TicketWrite input,
        int userId,
        string role)
    {
        if (RoleCodes.IsManager(role))
        {
            return;
        }

        var isAssignee = current.AssigneeId == userId;
        var canEditContent = current.AuthorId == userId && current.StatusCode == "new" && current.AssigneeId == null;
        if (!isAssignee && !canEditContent)
        {
            throw new AppException(403, "Эту заявку может менять исполнитель, руководитель или администратор.");
        }

        if (!canEditContent && ContentChanged(current, input))
        {
            throw new AppException(403, "Разработчик может менять только статус и фактические часы назначенной ему заявки.");
        }

        if (!isAssignee && input.StatusId != current.StatusId)
        {
            throw new AppException(403, "Менять статус может исполнитель заявки.");
        }

        if (isAssignee && input.StatusId != current.StatusId)
        {
            var code = await ScalarStringAsync(connection,
                "SELECT code FROM statuses WHERE id = @id",
                ("id", NpgsqlDbType.Integer, (object)input.StatusId));
            if (code == null || !DeveloperStatuses.Contains(code))
            {
                throw new AppException(403, "Разработчик переводит заявку в статусы «В работе», «На проверке» или «Выполнена».");
            }
        }
    }

    private static bool ContentChanged(TicketDto current, TicketWrite input)
    {
        return input.Title != current.Title
            || input.Description != current.Description
            || input.ApplicationId != current.ApplicationId
            || input.VersionId != current.VersionId
            || input.Priority != current.Priority
            || input.RequestType != current.RequestType
            || input.AssigneeId != current.AssigneeId
            || input.DueDate != current.DueDate
            || input.Category != current.Category
            || input.EstimatedHours != current.EstimatedHours
            || (input.SpentHours != current.SpentHours && current.AssigneeId == null);
    }

    private static async Task EnsureReferencesAsync(NpgsqlConnection connection, TicketWrite input)
    {
        var status = await ScalarStringAsync(connection, "SELECT code FROM statuses WHERE id = @id",
            ("id", NpgsqlDbType.Integer, (object)input.StatusId));
        if (status == null)
        {
            throw new AppException(400, "Неизвестный статус.");
        }

        var application = await ScalarIntNullableAsync(connection, "SELECT id FROM applications WHERE id = @id", input.ApplicationId);
        if (application == null)
        {
            throw new AppException(400, "Неизвестное приложение.");
        }

        if (input.VersionId != null)
        {
            const string sql = "SELECT 1 FROM app_versions WHERE id = @id AND application_id = @app";
            await using var command = new NpgsqlCommand(sql, connection);
            command.Parameters.Add("id", NpgsqlDbType.Integer).Value = input.VersionId.Value;
            command.Parameters.Add("app", NpgsqlDbType.Integer).Value = input.ApplicationId;
            if (await command.ExecuteScalarAsync() == null)
            {
                throw new AppException(400, "Версия не относится к выбранному приложению.");
            }
        }

        if (input.AssigneeId != null)
        {
            const string sql = "SELECT 1 FROM users WHERE id = @id AND is_active";
            await using var command = new NpgsqlCommand(sql, connection);
            command.Parameters.Add("id", NpgsqlDbType.Integer).Value = input.AssigneeId.Value;
            if (await command.ExecuteScalarAsync() == null)
            {
                throw new AppException(400, "Исполнитель не найден или отключён.");
            }
        }
    }

    private static async Task<TicketDto?> FindVisibleAsync(NpgsqlConnection connection, int id, int userId, string role)
    {
        var sql = SelectSql + """
             WHERE t.id = @id
               AND (@restrict = false OR t.author_id = @userId OR t.assignee_id = @userId)
            """;
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.Add("id", NpgsqlDbType.Integer).Value = id;
        AddVisibility(command, role, userId);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
        {
            return null;
        }

        return ReadTicket(reader);
    }

    private static void Validate(TicketWrite input)
    {
        input.Title = (input.Title ?? "").Trim();
        input.Description = (input.Description ?? "").Trim();
        input.Priority = (input.Priority ?? "").Trim();
        input.RequestType = (input.RequestType ?? "").Trim();
        input.Category = string.IsNullOrWhiteSpace(input.Category) ? null : input.Category.Trim();

        if (input.Title.Length < 3 || input.Title.Length > 200)
        {
            throw new AppException(400, "Название заявки должно быть от 3 до 200 символов.");
        }

        if (input.Description.Length < 3)
        {
            throw new AppException(400, "Опишите заявку подробнее.");
        }

        if (!Priorities.Contains(input.Priority))
        {
            throw new AppException(400, "Неизвестный приоритет.");
        }

        if (!Types.Contains(input.RequestType))
        {
            throw new AppException(400, "Неизвестный тип заявки.");
        }

        if (input.Category != null && !Categories.Contains(input.Category))
        {
            throw new AppException(400, "Неизвестная категория.");
        }

        if (input.EstimatedHours is < 0 or > 999 || input.SpentHours is < 0 or > 999)
        {
            throw new AppException(400, "Часы заданы неверно.");
        }
    }

    private static string? NormalizeSearch(string? search)
    {
        if (string.IsNullOrWhiteSpace(search))
        {
            return null;
        }

        var value = search.Trim();
        if (value.Length > 100)
        {
            throw new AppException(400, "Строка поиска слишком длинная.");
        }

        return value;
    }

    private static void BindWrite(NpgsqlCommand command, TicketWrite input)
    {
        Add(command, "title", NpgsqlDbType.Text, input.Title);
        Add(command, "description", NpgsqlDbType.Text, input.Description);
        Add(command, "applicationId", NpgsqlDbType.Integer, input.ApplicationId);
        Add(command, "versionId", NpgsqlDbType.Integer, input.VersionId);
        Add(command, "statusId", NpgsqlDbType.Integer, input.StatusId);
        Add(command, "priority", NpgsqlDbType.Text, input.Priority);
        Add(command, "requestType", NpgsqlDbType.Text, input.RequestType);
        Add(command, "assigneeId", NpgsqlDbType.Integer, input.AssigneeId);
        Add(command, "dueDate", NpgsqlDbType.Date, input.DueDate);
        Add(command, "category", NpgsqlDbType.Text, input.Category);
        Add(command, "estimatedHours", NpgsqlDbType.Numeric, input.EstimatedHours);
        Add(command, "spentHours", NpgsqlDbType.Numeric, input.SpentHours);
    }

    private static void AddVisibility(NpgsqlCommand command, string role, int userId)
    {
        command.Parameters.Add("restrict", NpgsqlDbType.Boolean).Value = role == RoleCodes.Developer;
        command.Parameters.Add("userId", NpgsqlDbType.Integer).Value = userId;
    }

    private static void Add(NpgsqlCommand command, string name, NpgsqlDbType type, object? value)
    {
        command.Parameters.Add(name, type).Value = value ?? DBNull.Value;
    }

    private static async Task<int> ScalarIntAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return (int)(await command.ExecuteScalarAsync() ?? 0);
    }

    private static async Task<int?> ScalarIntNullableAsync(NpgsqlConnection connection, string sql, int id)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.Add("id", NpgsqlDbType.Integer).Value = id;
        var value = await command.ExecuteScalarAsync();
        return value == null ? null : (int)value;
    }

    private static async Task<string?> ScalarStringAsync(
        NpgsqlConnection connection,
        string sql,
        params (string Name, NpgsqlDbType Type, object Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var parameter in parameters)
        {
            command.Parameters.Add(parameter.Name, parameter.Type).Value = parameter.Value;
        }

        var value = await command.ExecuteScalarAsync();
        return value == null || value is DBNull ? null : (string)value;
    }

    private static TicketDto ReadTicket(NpgsqlDataReader reader)
    {
        return new TicketDto
        {
            Id = reader.GetInt32(reader.GetOrdinal("id")),
            Number = reader.GetString(reader.GetOrdinal("number")),
            Title = reader.GetString(reader.GetOrdinal("title")),
            Description = reader.GetString(reader.GetOrdinal("description")),
            ApplicationId = reader.GetInt32(reader.GetOrdinal("application_id")),
            ApplicationName = reader.GetString(reader.GetOrdinal("application_name")),
            VersionId = NullableInt(reader, "version_id"),
            VersionName = NullableString(reader, "version_name"),
            StatusId = reader.GetInt32(reader.GetOrdinal("status_id")),
            StatusCode = reader.GetString(reader.GetOrdinal("status_code")),
            StatusName = reader.GetString(reader.GetOrdinal("status_name")),
            IsClosed = reader.GetBoolean(reader.GetOrdinal("is_closed")),
            Priority = reader.GetString(reader.GetOrdinal("priority")),
            RequestType = reader.GetString(reader.GetOrdinal("request_type")),
            AuthorId = reader.GetInt32(reader.GetOrdinal("author_id")),
            AuthorName = reader.GetString(reader.GetOrdinal("author_name")),
            AssigneeId = NullableInt(reader, "assignee_id"),
            AssigneeName = NullableString(reader, "assignee_name"),
            CreatedAt = reader.GetDateTime(reader.GetOrdinal("created_at")),
            DueDate = reader.IsDBNull(reader.GetOrdinal("due_date"))
                ? null
                : reader.GetFieldValue<DateOnly>(reader.GetOrdinal("due_date")),
            ClosedAt = reader.IsDBNull(reader.GetOrdinal("closed_at"))
                ? null
                : reader.GetDateTime(reader.GetOrdinal("closed_at")),
            Category = NullableString(reader, "category"),
            EstimatedHours = NullableDecimal(reader, "estimated_hours"),
            SpentHours = NullableDecimal(reader, "spent_hours"),
            IsOverdue = reader.GetBoolean(reader.GetOrdinal("is_overdue"))
        };
    }

    private static int? NullableInt(NpgsqlDataReader reader, string name)
    {
        var ordinal = reader.GetOrdinal(name);
        return reader.IsDBNull(ordinal) ? null : reader.GetInt32(ordinal);
    }

    private static string? NullableString(NpgsqlDataReader reader, string name)
    {
        var ordinal = reader.GetOrdinal(name);
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }

    private static decimal? NullableDecimal(NpgsqlDataReader reader, string name)
    {
        var ordinal = reader.GetOrdinal(name);
        return reader.IsDBNull(ordinal) ? null : reader.GetDecimal(ordinal);
    }
}
