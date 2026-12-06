using System.Diagnostics;
using System.Text.RegularExpressions;
using ChangeRequests.Api.Infrastructure;
using ChangeRequests.Api.Models;
using Npgsql;
using NpgsqlTypes;

namespace ChangeRequests.Api.Services;

public sealed class AdminService
{
    private static readonly Regex BackupName = new(@"^change_requests_\d{8}_\d{6}\.sql$", RegexOptions.Compiled);
    private static readonly Regex LoginPattern = new(@"^[a-zA-Z0-9_.]{3,32}$", RegexOptions.Compiled);

    private readonly Db _db;

    public AdminService(Db db)
    {
        _db = db;
    }

    public async Task<List<JournalRow>> GetJournalAsync()
    {
        const string sql = """
            SELECT l.created_at, u.login, l.action_name, l.entity_name, l.entity_id, l.details
            FROM action_log l
            LEFT JOIN users u ON u.id = l.user_id
            ORDER BY l.id DESC
            LIMIT 200
            """;

        var rows = new List<JournalRow>();
        await using var connection = await _db.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows.Add(new JournalRow
            {
                CreatedAt = reader.GetDateTime(0),
                Login = reader.IsDBNull(1) ? null : reader.GetString(1),
                Action = reader.GetString(2),
                Entity = reader.GetString(3),
                EntityId = reader.IsDBNull(4) ? null : reader.GetInt32(4),
                Details = reader.IsDBNull(5) ? null : reader.GetString(5)
            });
        }

        return rows;
    }

    public async Task<UserItem> CreateUserAsync(int actorId, UserWrite input)
    {
        var login = (input.Login ?? "").Trim();
        var lastName = (input.LastName ?? "").Trim();
        var firstName = (input.FirstName ?? "").Trim();
        var role = (input.Role ?? "").Trim();
        var password = input.Password ?? "";
        if (!LoginPattern.IsMatch(login))
        {
            throw new AppException(400, "Логин: 3–32 символа, латиница, цифры, точка или подчёркивание.");
        }

        if (password.Length < 6)
        {
            throw new AppException(400, "Пароль должен быть не короче 6 символов.");
        }

        if (lastName.Length == 0 || firstName.Length == 0)
        {
            throw new AppException(400, "Укажите фамилию и имя.");
        }

        await using var connection = await _db.OpenAsync();
        const string sql = """
            INSERT INTO users (login, password_hash, last_name, first_name, role_id)
            SELECT @login, @hash, @lastName, @firstName, id
            FROM roles
            WHERE code = @role
            RETURNING id
            """;

        int id;
        try
        {
            await using var command = new NpgsqlCommand(sql, connection);
            command.Parameters.Add("login", NpgsqlDbType.Text).Value = login;
            command.Parameters.Add("hash", NpgsqlDbType.Text).Value = BCrypt.Net.BCrypt.HashPassword(password);
            command.Parameters.Add("lastName", NpgsqlDbType.Text).Value = lastName;
            command.Parameters.Add("firstName", NpgsqlDbType.Text).Value = firstName;
            command.Parameters.Add("role", NpgsqlDbType.Text).Value = role;
            var created = await command.ExecuteScalarAsync();
            if (created == null)
            {
                throw new AppException(400, "Неизвестная роль.");
            }

            id = (int)created;
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            throw new AppException(400, "Такой логин уже есть.");
        }

        await Audit.WriteAsync(connection, actorId, "create_user", "user", id, login);
        return await ReadUserAsync(connection, id);
    }

    public async Task<UserItem> UpdateUserAsync(int actorId, int id, UserUpdate input)
    {
        if (actorId == id && !input.IsActive)
        {
            throw new AppException(400, "Нельзя отключить свою учётную запись.");
        }

        var password = string.IsNullOrWhiteSpace(input.Password) ? null : input.Password;
        if (password != null && password.Length < 6)
        {
            throw new AppException(400, "Пароль должен быть не короче 6 символов.");
        }

        await using var connection = await _db.OpenAsync();
        const string sql = """
            UPDATE users SET
                role_id = (SELECT id FROM roles WHERE code = @role),
                is_active = @active,
                password_hash = COALESCE(@hash, password_hash)
            WHERE id = @id
              AND EXISTS (SELECT 1 FROM roles WHERE code = @role)
            """;

        await using (var command = new NpgsqlCommand(sql, connection))
        {
            command.Parameters.Add("role", NpgsqlDbType.Text).Value = (input.Role ?? "").Trim();
            command.Parameters.Add("active", NpgsqlDbType.Boolean).Value = input.IsActive;
            command.Parameters.Add("hash", NpgsqlDbType.Text).Value =
                password == null ? DBNull.Value : BCrypt.Net.BCrypt.HashPassword(password);
            command.Parameters.Add("id", NpgsqlDbType.Integer).Value = id;
            if (await command.ExecuteNonQueryAsync() == 0)
            {
                throw new AppException(400, "Пользователь не найден или роль указана неверно.");
            }
        }

        await Audit.WriteAsync(connection, actorId, "update_user", "user", id, input.IsActive ? "активен" : "отключён");
        return await ReadUserAsync(connection, id);
    }

    public async Task<BackupInfo> CreateBackupAsync(int userId)
    {
        var directory = BackupDirectory();
        Directory.CreateDirectory(directory);
        var fileName = "change_requests_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".sql";
        var path = Path.Combine(directory, fileName);
        await RunToolAsync("pg_dump.exe", arguments =>
        {
            AddConnection(arguments);
            arguments.Add("--clean");
            arguments.Add("--if-exists");
            arguments.Add("-f");
            arguments.Add(path);
        });

        var info = new FileInfo(path);
        await using var connection = await _db.OpenAsync();
        await Audit.WriteAsync(connection, userId, "backup", "database", null, fileName);
        return new BackupInfo
        {
            FileName = fileName,
            SizeBytes = info.Length,
            CreatedAt = info.CreationTime
        };
    }

    public List<BackupInfo> ListBackups()
    {
        var directory = BackupDirectory();
        if (!Directory.Exists(directory))
        {
            return [];
        }

        return Directory.GetFiles(directory, "change_requests_*.sql")
            .Select(path => new FileInfo(path))
            .Where(file => BackupName.IsMatch(file.Name))
            .OrderByDescending(file => file.CreationTime)
            .Select(file => new BackupInfo
            {
                FileName = file.Name,
                SizeBytes = file.Length,
                CreatedAt = file.CreationTime
            })
            .ToList();
    }

    public async Task RestoreAsync(int userId, string fileName)
    {
        if (string.IsNullOrEmpty(fileName) || !BackupName.IsMatch(fileName))
        {
            throw new AppException(400, "Некорректное имя файла копии.");
        }

        var path = Path.Combine(BackupDirectory(), fileName);
        if (!File.Exists(path))
        {
            throw new AppException(404, "Файл копии не найден.");
        }

        NpgsqlConnection.ClearAllPools();
        await RunToolAsync("psql.exe", arguments =>
        {
            AddConnection(arguments);
            arguments.Add("-v");
            arguments.Add("ON_ERROR_STOP=1");
            arguments.Add("-f");
            arguments.Add(path);
        });
        NpgsqlConnection.ClearAllPools();

        await using var connection = await _db.OpenAsync();
        await Audit.WriteAsync(connection, userId, "restore", "database", null, fileName);
    }

    private async Task<UserItem> ReadUserAsync(NpgsqlConnection connection, int id)
    {
        const string sql = """
            SELECT u.id, u.login, u.last_name || ' ' || u.first_name, r.code, r.name, u.is_active
            FROM users u
            JOIN roles r ON r.id = u.role_id
            WHERE u.id = @id
            """;
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.Add("id", NpgsqlDbType.Integer).Value = id;
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
        {
            throw new AppException(404, "Пользователь не найден.");
        }

        return new UserItem
        {
            Id = reader.GetInt32(0),
            Login = reader.GetString(1),
            FullName = reader.GetString(2),
            Role = reader.GetString(3),
            RoleName = reader.GetString(4),
            IsActive = reader.GetBoolean(5)
        };
    }

    private void AddConnection(List<string> arguments)
    {
        var builder = new NpgsqlConnectionStringBuilder(_db.ConnectionString);
        arguments.Add("-h");
        arguments.Add(string.IsNullOrEmpty(builder.Host) ? "localhost" : builder.Host);
        arguments.Add("-p");
        arguments.Add(builder.Port.ToString());
        arguments.Add("-U");
        arguments.Add(builder.Username ?? "postgres");
        arguments.Add("-d");
        arguments.Add(builder.Database ?? "change_requests");
    }

    private async Task RunToolAsync(string exeName, Action<List<string>> fill)
    {
        var arguments = new List<string>();
        fill(arguments);
        var start = new ProcessStartInfo(FindTool(exeName))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        var builder = new NpgsqlConnectionStringBuilder(_db.ConnectionString);
        if (!string.IsNullOrEmpty(builder.Password))
        {
            start.Environment["PGPASSWORD"] = builder.Password;
        }

        using var process = Process.Start(start) ?? throw new AppException(500, "Не удалось запустить " + exeName);
        var errorTask = process.StandardError.ReadToEndAsync();
        var outputTask = process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        var error = await errorTask;
        var output = await outputTask;
        if (process.ExitCode != 0)
        {
            var message = string.IsNullOrWhiteSpace(error) ? output : error;
            throw new AppException(500, exeName + " завершился с ошибкой: " + message.Trim());
        }
    }

    private static string FindTool(string exeName)
    {
        foreach (var version in new[] { "18", "17", "16" })
        {
            var path = Path.Combine(@"C:\Program Files\PostgreSQL", version, "bin", exeName);
            if (File.Exists(path))
            {
                return path;
            }
        }

        return exeName;
    }

    private static string BackupDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "ChangeRequests.slnx"))
                || File.Exists(Path.Combine(directory.FullName, "ChangeRequests.sln")))
            {
                return Path.Combine(directory.FullName, "backups");
            }

            directory = directory.Parent;
        }

        return Path.Combine(AppContext.BaseDirectory, "backups");
    }
}
