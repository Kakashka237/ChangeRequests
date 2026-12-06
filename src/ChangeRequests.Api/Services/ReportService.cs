using ChangeRequests.Api.Infrastructure;
using ChangeRequests.Api.Models;
using ClosedXML.Excel;
using Npgsql;

namespace ChangeRequests.Api.Services;

public sealed class ReportService
{
    private readonly Db _db;

    public ReportService(Db db)
    {
        _db = db;
    }

    public async Task<List<ReportRow>> GetDeadlinesAsync(string role)
    {
        if (!RoleCodes.IsManager(role))
        {
            throw new AppException(403, "Отчёт доступен руководителю и администратору.");
        }

        const string sql = """
            SELECT id, number, title, application_name, status_name, is_closed,
                   due_date, days_left, is_overdue, assignee_name, category,
                   estimated_hours, spent_hours
            FROM v_deadline_report
            ORDER BY is_overdue DESC, due_date NULLS LAST, number
            """;

        var rows = new List<ReportRow>();
        await using var connection = await _db.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            rows.Add(new ReportRow
            {
                Id = reader.GetInt32(0),
                Number = reader.GetString(1),
                Title = reader.GetString(2),
                ApplicationName = reader.GetString(3),
                StatusName = reader.GetString(4),
                IsClosed = reader.GetBoolean(5),
                DueDate = reader.IsDBNull(6) ? null : reader.GetFieldValue<DateOnly>(6),
                DaysLeft = reader.IsDBNull(7) ? null : reader.GetInt32(7),
                IsOverdue = reader.GetBoolean(8),
                AssigneeName = reader.IsDBNull(9) ? null : reader.GetString(9),
                Category = reader.IsDBNull(10) ? null : reader.GetString(10),
                EstimatedHours = reader.IsDBNull(11) ? null : reader.GetDecimal(11),
                SpentHours = reader.IsDBNull(12) ? null : reader.GetDecimal(12)
            });
        }

        return rows;
    }

    public async Task<byte[]> ExportAsync(int userId, string role)
    {
        var rows = await GetDeadlinesAsync(role);
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Сроки");
        string[] headers =
        [
            "Номер", "Название", "Приложение", "Статус", "Срок", "Дней осталось",
            "Просрочена", "Исполнитель", "Категория", "План, ч", "Факт, ч"
        ];
        for (var column = 0; column < headers.Length; column++)
        {
            sheet.Cell(1, column + 1).Value = headers[column];
        }

        sheet.Row(1).Style.Font.Bold = true;
        var line = 2;
        foreach (var row in rows)
        {
            sheet.Cell(line, 1).Value = row.Number;
            sheet.Cell(line, 2).Value = row.Title;
            sheet.Cell(line, 3).Value = row.ApplicationName;
            sheet.Cell(line, 4).Value = row.StatusName;
            sheet.Cell(line, 5).Value = row.DueDate?.ToString("dd.MM.yyyy") ?? "";
            if (row.DaysLeft != null)
            {
                sheet.Cell(line, 6).Value = row.DaysLeft.Value;
            }

            sheet.Cell(line, 7).Value = row.IsOverdue ? "да" : "нет";
            sheet.Cell(line, 8).Value = row.AssigneeName ?? "";
            sheet.Cell(line, 9).Value = CategoryName(row.Category);
            if (row.EstimatedHours != null)
            {
                sheet.Cell(line, 10).Value = row.EstimatedHours.Value;
            }

            if (row.SpentHours != null)
            {
                sheet.Cell(line, 11).Value = row.SpentHours.Value;
            }

            line++;
        }

        sheet.Columns().AdjustToContents();
        await using var connection = await _db.OpenAsync();
        await Audit.WriteAsync(connection, userId, "export", "report", null, "Строк: " + rows.Count);

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static string CategoryName(string? code) => code switch
    {
        "interface" => "Интерфейс",
        "api" => "API",
        "database" => "База данных",
        "performance" => "Производительность",
        "security" => "Безопасность",
        _ => ""
    };
}
