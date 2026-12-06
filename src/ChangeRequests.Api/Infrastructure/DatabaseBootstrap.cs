using Npgsql;

namespace ChangeRequests.Api.Infrastructure;

public static class DatabaseBootstrap
{
    private static readonly string[] Files =
    [
        "01_schema.sql",
        "02_seed.sql",
        "02_tickets.sql",
        "03_indexes.sql",
        "04_modification.sql"
    ];

    public static async Task ApplyAsync(IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException("Не задана строка подключения ConnectionStrings:Default.");

        await EnsureDatabaseAsync(connectionString);

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();

        var folder = FindDbFolder();
        await ApplyFileAsync(connection, folder, "01_schema.sql");
        await ApplyFileAsync(connection, folder, "02_seed.sql");
        await EnsureUsersAsync(connection);
        foreach (var file in Files.Skip(2))
        {
            await ApplyFileAsync(connection, folder, file);
        }

        const string sequenceSql = """
            SELECT setval(
                'ticket_number_seq',
                (SELECT COALESCE(MAX((substring(number FROM 4))::int), 1) FROM tickets))
            """;
        await using var sequence = new NpgsqlCommand(sequenceSql, connection);
        await sequence.ExecuteScalarAsync();
    }

    private static async Task EnsureDatabaseAsync(string connectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        var databaseName = builder.Database ?? throw new InvalidOperationException("В строке подключения нет имени базы.");
        if (!System.Text.RegularExpressions.Regex.IsMatch(databaseName, "^[a-z0-9_]+$"))
        {
            throw new InvalidOperationException("Имя базы содержит недопустимые символы.");
        }

        builder.Database = "postgres";
        await using var connection = new NpgsqlConnection(builder.ConnectionString);
        await connection.OpenAsync();

        await using var check = new NpgsqlCommand("SELECT 1 FROM pg_database WHERE datname = @name", connection);
        check.Parameters.AddWithValue("name", databaseName);
        if (await check.ExecuteScalarAsync() != null)
        {
            return;
        }

        await using var create = new NpgsqlCommand($"CREATE DATABASE {databaseName}", connection);
        await create.ExecuteNonQueryAsync();
    }

    private static async Task ApplyFileAsync(NpgsqlConnection connection, string folder, string fileName)
    {
        if (await IsAppliedAsync(connection, fileName))
        {
            return;
        }

        var sql = await File.ReadAllTextAsync(Path.Combine(folder, fileName));
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();

        await using var mark = new NpgsqlCommand(
            "INSERT INTO schema_migrations (file_name) VALUES (@file)", connection);
        mark.Parameters.AddWithValue("file", fileName);
        await mark.ExecuteNonQueryAsync();
    }

    private static async Task<bool> IsAppliedAsync(NpgsqlConnection connection, string fileName)
    {
        const string tableSql = """
            SELECT EXISTS (
                SELECT 1 FROM information_schema.tables
                WHERE table_schema = 'public' AND table_name = 'schema_migrations')
            """;
        await using var table = new NpgsqlCommand(tableSql, connection);
        var exists = (bool)(await table.ExecuteScalarAsync() ?? false);
        if (!exists)
        {
            return false;
        }

        await using var command = new NpgsqlCommand(
            "SELECT 1 FROM schema_migrations WHERE file_name = @file", connection);
        command.Parameters.AddWithValue("file", fileName);
        return await command.ExecuteScalarAsync() != null;
    }

    private static async Task EnsureUsersAsync(NpgsqlConnection connection)
    {
        await InsertUserAsync(connection, "admin", "admin123", "Соколов", "Андрей", "administrator");
        await InsertUserAsync(connection, "manager", "manager123", "Орлова", "Мария", "manager");
        await InsertUserAsync(connection, "developer", "developer123", "Иванов", "Пётр", "developer");
        await InsertUserAsync(connection, "developer2", "developer123", "Кузнецова", "Елена", "developer");
    }

    private static async Task InsertUserAsync(
        NpgsqlConnection connection,
        string login,
        string password,
        string lastName,
        string firstName,
        string roleCode)
    {
        const string sql = """
            INSERT INTO users (login, password_hash, last_name, first_name, role_id)
            SELECT @login, @hash, @lastName, @firstName, id
            FROM roles
            WHERE code = @role
            ON CONFLICT (login) DO NOTHING
            """;

        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("login", login);
        command.Parameters.AddWithValue("hash", BCrypt.Net.BCrypt.HashPassword(password));
        command.Parameters.AddWithValue("lastName", lastName);
        command.Parameters.AddWithValue("firstName", firstName);
        command.Parameters.AddWithValue("role", roleCode);
        await command.ExecuteNonQueryAsync();
    }

    private static string FindDbFolder()
    {
        var besideApp = Path.Combine(AppContext.BaseDirectory, "db");
        if (File.Exists(Path.Combine(besideApp, "01_schema.sql")))
        {
            return besideApp;
        }

        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null)
        {
            var candidate = Path.Combine(directory.FullName, "db");
            if (File.Exists(Path.Combine(candidate, "01_schema.sql")))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Не найдена папка db со скриптами базы.");
    }
}
