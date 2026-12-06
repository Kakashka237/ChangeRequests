using Npgsql;
using NpgsqlTypes;

namespace ChangeRequests.Api.Infrastructure;

public static class Audit
{
    public static async Task WriteAsync(
        NpgsqlConnection connection,
        int? userId,
        string action,
        string entity,
        int? entityId,
        string? details)
    {
        const string sql = """
            INSERT INTO action_log (user_id, action_name, entity_name, entity_id, details)
            VALUES (@userId, @action, @entity, @entityId, @details)
            """;

        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.Add("userId", NpgsqlDbType.Integer).Value = (object?)userId ?? DBNull.Value;
        command.Parameters.Add("action", NpgsqlDbType.Text).Value = action;
        command.Parameters.Add("entity", NpgsqlDbType.Text).Value = entity;
        command.Parameters.Add("entityId", NpgsqlDbType.Integer).Value = (object?)entityId ?? DBNull.Value;
        command.Parameters.Add("details", NpgsqlDbType.Text).Value = (object?)details ?? DBNull.Value;
        await command.ExecuteNonQueryAsync();
    }
}
