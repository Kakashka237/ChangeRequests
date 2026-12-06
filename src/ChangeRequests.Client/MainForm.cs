namespace ChangeRequests.Client;

sealed class MainForm : Form
{
    private readonly ApiClient _api;
    private readonly Session _session;
    private Lookups _lookups = new();
    private readonly DataGridView _grid = new() { Dock = DockStyle.Fill };
    private readonly ComboBox _status = new() { Width = 140, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox _priority = new() { Width = 130, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox _application = new() { Width = 160, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox _search = new() { Width = 180 };
    private readonly CheckBox _overdue = new() { Text = "Только просроченные", AutoSize = true, Margin = new Padding(8, 8, 4, 4) };
    private readonly Label _stats = new() { AutoSize = true, Padding = new Padding(8, 6, 8, 6) };
    private readonly Button _notices;

    public MainForm(ApiClient api)
    {
        _api = api;
        _session = api.Session ?? throw new InvalidOperationException("Нет сессии.");
        Text = "Учёт заявок на доработку ПО — " + _session.FullName;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1180, 720);
        MinimumSize = new Size(980, 640);

        var header = new Panel { Dock = DockStyle.Top, Height = 48 };
        header.Controls.Add(new Label
        {
            Text = "Заявки на доработку ПО",
            Font = new Font("Segoe UI", 14F, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(12, 12)
        });
        header.Controls.Add(new Label
        {
            Text = _session.FullName + " · " + _session.RoleName,
            AutoSize = true,
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            Location = new Point(760, 16)
        });

        var filters = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 48,
            Padding = new Padding(8, 8, 8, 4),
            WrapContents = false
        };
        filters.Controls.Add(_status);
        filters.Controls.Add(_priority);
        filters.Controls.Add(_application);
        filters.Controls.Add(_search);
        filters.Controls.Add(_overdue);
        var find = Theme.MakeButton("Найти");
        find.Click += async (_, _) => await Reload();
        var reset = Theme.MakeButton("Сброс");
        reset.Click += async (_, _) =>
        {
            _status.SelectedIndex = 0;
            _priority.SelectedIndex = 0;
            _application.SelectedIndex = 0;
            _search.Clear();
            _overdue.Checked = false;
            await Reload();
        };
        filters.Controls.Add(find);
        filters.Controls.Add(reset);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 108,
            Padding = new Padding(8, 6, 8, 6),
            WrapContents = true
        };
        buttons.Controls.Add(Action("Обновить", Reload));
        buttons.Controls.Add(Action("Создать", CreateTicket));
        buttons.Controls.Add(Action("Изменить", EditTicket));
        if (_session.Role == "administrator")
        {
            buttons.Controls.Add(Action("Удалить", DeleteTicket));
        }

        if (_session.Role is "manager" or "administrator")
        {
            buttons.Controls.Add(Action("Отчёт по срокам", ShowReport));
            buttons.Controls.Add(Action("Excel", Export));
            buttons.Controls.Add(Action("Проверить просрочку", Scan));
        }

        _notices = Theme.MakeButton("Уведомления");
        _notices.Click += async (_, _) => await ShowNotices();
        buttons.Controls.Add(_notices);
        buttons.Controls.Add(Action("Замер", Measure));
        if (_session.Role == "administrator")
        {
            buttons.Controls.Add(Action("Журнал", ShowJournal));
            buttons.Controls.Add(Action("Пользователи", ShowUsers));
            buttons.Controls.Add(Action("Копия базы", Backup));
            buttons.Controls.Add(Action("Восстановить", Restore));
        }

        var footer = new Panel { Dock = DockStyle.Bottom, Height = 32 };
        footer.Controls.Add(_stats);
        Controls.Add(_grid);
        Controls.Add(footer);
        Controls.Add(buttons);
        Controls.Add(filters);
        Controls.Add(header);
        Theme.Apply(this);
        Load += async (_, _) =>
        {
            try
            {
                await LoadLookups();
            }
            catch (Exception exception)
            {
                MessageBox.Show(this, exception.Message, "Загрузка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        _grid.CellDoubleClick += async (_, _) => await EditTicket();
        _grid.CellFormatting += (_, args) =>
        {
            if (args.RowIndex >= 0 && _grid.Rows[args.RowIndex].DataBoundItem is Row row && row.Overdue)
            {
                args.CellStyle.ForeColor = ColorTranslator.FromHtml("#FCA5A5");
            }
        };
    }

    private Button Action(string text, Func<Task> action)
    {
        var button = Theme.MakeButton(text);
        button.Click += async (_, _) =>
        {
            try
            {
                await action();
            }
            catch (Exception exception)
            {
                MessageBox.Show(this, exception.Message, text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        return button;
    }

    private async Task LoadLookups()
    {
        _lookups = await _api.GetLookups();
        FillFilter(_status, "Все статусы", _lookups.Statuses);
        FillFilter(_priority, "Все приоритеты", _lookups.Priorities);
        FillFilter(_application, "Все приложения", _lookups.Applications);
        await Reload();
        await RefreshNoticeCount();
    }

    private static void FillFilter(ComboBox combo, string first, System.Collections.IEnumerable items)
    {
        combo.Items.Clear();
        combo.Items.Add(first);
        foreach (var item in items)
        {
            combo.Items.Add(item);
        }

        combo.SelectedIndex = 0;
    }

    private async Task Reload()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var list = await _api.GetTickets(
            (_status.SelectedItem as StatusItem)?.Id,
            (_priority.SelectedItem as CodedItem)?.Code,
            (_application.SelectedItem as NamedItem)?.Id,
            _search.Text,
            _overdue.Checked);
        watch.Stop();
        _grid.DataSource = list.Items.Select(ticket => new Row(ticket)).ToList();
        if (_grid.Columns.Count > 0)
        {
            HideColumn(nameof(Row.Id));
            HideColumn(nameof(Row.Overdue));
            var titleColumn = _grid.Columns[nameof(Row.Название)];
            if (titleColumn != null)
            {
                titleColumn.FillWeight = 180;
            }
        }

        _stats.Text = "Всего " + list.Total + "   открытых " + list.OpenCount + "   просрочено " + list.OverdueCount
            + "   SQL " + list.ElapsedMs.ToString("0") + " мс   ответ " + watch.ElapsedMilliseconds + " мс";
    }

    private void HideColumn(string name)
    {
        var column = _grid.Columns[name];
        if (column != null)
        {
            column.Visible = false;
        }
    }

    private async Task CreateTicket()
    {
        using var form = new TicketForm(_api, _lookups, _session, null);
        if (form.ShowDialog(this) == DialogResult.OK)
        {
            await Reload();
        }
    }

    private async Task EditTicket()
    {
        if (Selected() is not Ticket ticket)
        {
            return;
        }

        using var form = new TicketForm(_api, _lookups, _session, ticket);
        if (form.ShowDialog(this) == DialogResult.OK)
        {
            await Reload();
        }
    }

    private async Task DeleteTicket()
    {
        if (Selected() is not Ticket ticket)
        {
            return;
        }

        if (MessageBox.Show(this, "Удалить " + ticket.Number + "?", "Удаление", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        await _api.DeleteTicket(ticket.Id);
        await Reload();
    }

    private async Task ShowReport()
    {
        var rows = await _api.GetReport();
        GridDialog.Show(this, "Отчёт по срокам исполнения", rows.Select(row => new
        {
            Номер = row.Number,
            Название = row.Title,
            Приложение = row.ApplicationName,
            Статус = row.StatusName,
            Срок = row.DueDate?.ToString("dd.MM.yyyy"),
            Дней = row.DaysLeft,
            Просрочена = row.IsOverdue ? "да" : "нет",
            Исполнитель = row.AssigneeName,
            План = row.EstimatedHours,
            Факт = row.SpentHours
        }).ToList());
    }

    private async Task Export()
    {
        using var dialog = new SaveFileDialog
        {
            Filter = "Excel (*.xlsx)|*.xlsx",
            FileName = "sroki.xlsx"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        var bytes = await _api.Export();
        await File.WriteAllBytesAsync(dialog.FileName, bytes);
        MessageBox.Show(this, "Файл сохранён.", "Excel", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private async Task Scan()
    {
        var created = await _api.ScanOverdue();
        await RefreshNoticeCount();
        MessageBox.Show(this, "Новых уведомлений: " + created, "Просрочка", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private async Task ShowNotices()
    {
        var list = await _api.GetNotifications();
        using var form = new NoticeForm(_api, list);
        form.ShowDialog(this);
        await RefreshNoticeCount();
    }

    private async Task RefreshNoticeCount()
    {
        var list = await _api.GetNotifications();
        _notices.Text = list.Unread == 0 ? "Уведомления" : "Уведомления (" + list.Unread + ")";
    }

    private async Task Measure()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 20; i++)
        {
            await _api.GetTickets(null, null, null, null, false);
        }

        watch.Stop();
        var metrics = await _api.GetMetrics();
        var text = "20 запросов списка с клиента: " + watch.ElapsedMilliseconds + " мс\r\n"
            + "Среднее время ответа API за минуту: " + metrics.AverageResponseMs + " мс\r\n"
            + "Запросов в секунду (за последнюю минуту): " + metrics.RequestsPerSecond + "\r\n"
            + "Последний SQL COUNT: " + metrics.CountQueryMs + " мс\r\n"
            + "Память процесса: " + metrics.WorkingSetMb + " МБ\r\n"
            + "Размер базы: " + metrics.DatabaseSizeMb + " МБ, строк заявок: " + metrics.TicketCount + "\r\n\r\n"
            + "Индексы:\r\n" + string.Join("\r\n", metrics.Indexes) + "\r\n\r\n"
            + "План поиска по номеру:\r\n" + string.Join("\r\n", metrics.PlanByNumber) + "\r\n\r\n"
            + "План фильтра по статусу и сроку:\r\n" + string.Join("\r\n", metrics.PlanByStatus);
        TextDialog.Show(this, "Эксплуатационные характеристики", text);
    }

    private async Task ShowJournal()
    {
        var rows = await _api.GetJournal();
        GridDialog.Show(this, "Журнал действий", rows.Select(row => new
        {
            Время = row.CreatedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss"),
            Логин = row.Login,
            Действие = row.Action,
            Объект = row.Entity,
            Номер = row.EntityId,
            Подробности = row.Details
        }).ToList());
    }

    private async Task ShowUsers()
    {
        using var form = new UsersForm(_api, _lookups);
        form.ShowDialog(this);
        _lookups = await _api.GetLookups();
    }

    private async Task Backup()
    {
        var info = await _api.Backup();
        MessageBox.Show(this, "Создан файл " + info.FileName + " (" + (info.SizeBytes / 1024) + " КБ).",
            "Копия базы", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private async Task Restore()
    {
        var files = await _api.Backups();
        if (files.Count == 0)
        {
            MessageBox.Show(this, "Сначала создайте копию.", "Восстановление", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var name = BackupPick.Choose(this, files);
        if (name == null)
        {
            return;
        }

        if (MessageBox.Show(this, "Текущие данные будут заменены файлом " + name + ".", "Восстановление",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            return;
        }

        await _api.Restore(name);
        await Reload();
        MessageBox.Show(this, "База восстановлена.", "Восстановление", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private Ticket? Selected()
    {
        if (_grid.CurrentRow?.DataBoundItem is not Row row)
        {
            return null;
        }

        return _lookups == null ? null : FindTicket(row.Id);
    }

    private Ticket? FindTicket(int id)
    {
        if (_grid.DataSource is not List<Row> rows)
        {
            return null;
        }

        return rows.FirstOrDefault(item => item.Id == id)?.Source;
    }

    private sealed class Row
    {
        public Row(Ticket ticket)
        {
            Source = ticket;
            Id = ticket.Id;
            Номер = ticket.Number;
            Название = ticket.Title;
            Приложение = ticket.ApplicationName;
            Версия = ticket.VersionName ?? "";
            Статус = ticket.StatusName;
            Приоритет = LabelOf(ticket.Priority, "low", "Низкий", "medium", "Средний", "high", "Высокий", "critical", "Критический");
            Тип = LabelOf(ticket.RequestType, "bug", "Ошибка", "improvement", "Доработка", "feature", "Новый функционал");
            Исполнитель = ticket.AssigneeName ?? "";
            Срок = ticket.DueDate?.ToString("dd.MM.yyyy") ?? "";
            Категория = LabelOf(ticket.Category, "interface", "Интерфейс", "api", "API", "database", "База данных", "performance", "Производительность", "security", "Безопасность");
            Overdue = ticket.IsOverdue;
        }

        [System.ComponentModel.Browsable(false)]
        public Ticket Source { get; }
        public int Id { get; }
        public string Номер { get; }
        public string Название { get; }
        public string Приложение { get; }
        public string Версия { get; }
        public string Статус { get; }
        public string Приоритет { get; }
        public string Тип { get; }
        public string Исполнитель { get; }
        public string Срок { get; }
        public string Категория { get; }
        public bool Overdue { get; }

        private static string LabelOf(string? code, params string[] pairs)
        {
            if (string.IsNullOrEmpty(code))
            {
                return "";
            }

            for (var i = 0; i < pairs.Length - 1; i += 2)
            {
                if (pairs[i] == code)
                {
                    return pairs[i + 1];
                }
            }

            return code;
        }
    }
}
