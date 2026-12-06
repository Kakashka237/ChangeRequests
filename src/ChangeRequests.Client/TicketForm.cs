namespace ChangeRequests.Client;

sealed class TicketForm : Form
{
    private readonly ApiClient _api;
    private readonly Lookups _lookups;
    private readonly Session _session;
    private readonly Ticket? _ticket;
    private readonly TextBox _title = new() { Width = 420 };
    private readonly TextBox _description = new() { Width = 420, Height = 80, Multiline = true, ScrollBars = ScrollBars.Vertical };
    private readonly ComboBox _application = new() { Width = 200, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox _version = new() { Width = 200, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox _status = new() { Width = 200, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox _priority = new() { Width = 200, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox _type = new() { Width = 200, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox _category = new() { Width = 200, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox _assignee = new() { Width = 200, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly DateTimePicker _due = new() { Width = 200, Format = DateTimePickerFormat.Short, ShowCheckBox = true };
    private readonly TextBox _estimated = new() { Width = 80 };
    private readonly TextBox _spent = new() { Width = 80 };

    public TicketForm(ApiClient api, Lookups lookups, Session session, Ticket? ticket)
    {
        _api = api;
        _lookups = lookups;
        _session = session;
        _ticket = ticket;
        Text = ticket == null ? "Новая заявка" : ticket.Number;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(500, 620);

        var y = 16;
        AddLabel("Название", 16, y);
        _title.Location = new Point(16, y + 20);
        y += 56;
        AddLabel("Описание", 16, y);
        _description.Location = new Point(16, y + 20);
        y += 110;
        AddLabel("Приложение", 16, y);
        AddLabel("Версия", 250, y);
        _application.Location = new Point(16, y + 20);
        _version.Location = new Point(250, y + 20);
        y += 52;
        AddLabel("Статус", 16, y);
        AddLabel("Приоритет", 250, y);
        _status.Location = new Point(16, y + 20);
        _priority.Location = new Point(250, y + 20);
        y += 52;
        AddLabel("Тип", 16, y);
        AddLabel("Категория", 250, y);
        _type.Location = new Point(16, y + 20);
        _category.Location = new Point(250, y + 20);
        y += 52;
        AddLabel("Исполнитель", 16, y);
        AddLabel("Срок", 250, y);
        _assignee.Location = new Point(16, y + 20);
        _due.Location = new Point(250, y + 20);
        y += 52;
        AddLabel("План, ч", 16, y);
        AddLabel("Факт, ч", 120, y);
        _estimated.Location = new Point(16, y + 20);
        _spent.Location = new Point(120, y + 20);

        var save = Theme.MakeButton("Сохранить");
        save.Location = new Point(16, 570);
        save.Click += async (_, _) => await Save();
        var cancel = Theme.MakeButton("Отмена");
        cancel.Location = new Point(130, 570);
        cancel.Click += (_, _) => Close();

        Controls.AddRange([
            _title, _description, _application, _version, _status, _priority, _type, _category,
            _assignee, _due, _estimated, _spent, save, cancel
        ]);

        _application.Items.AddRange(_lookups.Applications.Cast<object>().ToArray());
        _priority.Items.AddRange(_lookups.Priorities.Cast<object>().ToArray());
        _type.Items.AddRange(_lookups.RequestTypes.Cast<object>().ToArray());
        _category.Items.Add("—");
        _category.Items.AddRange(_lookups.Categories.Cast<object>().ToArray());
        _assignee.Items.Add("Не назначен");
        foreach (var user in _lookups.Users.Where(item => item.IsActive))
        {
            _assignee.Items.Add(user);
        }

        _application.SelectedIndexChanged += (_, _) => FillVersions();
        FillFromTicket();
        ApplyRoleLimits();
        Theme.Apply(this);
        AcceptButton = save;
    }

    private void AddLabel(string text, int x, int y)
    {
        Controls.Add(new Label { Text = text, AutoSize = true, Location = new Point(x, y) });
    }

    private void FillFromTicket()
    {
        if (_ticket == null)
        {
            _application.SelectedIndex = 0;
            _priority.SelectedIndex = 1;
            _type.SelectedIndex = 1;
            _category.SelectedIndex = 0;
            _assignee.SelectedIndex = 0;
            _due.Checked = false;
            SelectStatus(_lookups.Statuses.First(item => item.Code == "new").Id);
            return;
        }

        _title.Text = _ticket.Title;
        _description.Text = _ticket.Description;
        SelectById(_application, _ticket.ApplicationId);
        FillVersions();
        if (_ticket.VersionId != null)
        {
            SelectById(_version, _ticket.VersionId.Value);
        }

        SelectStatus(_ticket.StatusId);
        SelectCode(_priority, _ticket.Priority);
        SelectCode(_type, _ticket.RequestType);
        if (string.IsNullOrEmpty(_ticket.Category))
        {
            _category.SelectedIndex = 0;
        }
        else
        {
            SelectCode(_category, _ticket.Category);
        }

        _assignee.SelectedIndex = 0;
        if (_ticket.AssigneeId != null)
        {
            for (var i = 0; i < _assignee.Items.Count; i++)
            {
                if (_assignee.Items[i] is UserRow user && user.Id == _ticket.AssigneeId)
                {
                    _assignee.SelectedIndex = i;
                }
            }
        }

        _due.Checked = _ticket.DueDate != null;
        if (_ticket.DueDate != null)
        {
            _due.Value = _ticket.DueDate.Value.ToDateTime(TimeOnly.MinValue);
        }

        _estimated.Text = _ticket.EstimatedHours?.ToString() ?? "";
        _spent.Text = _ticket.SpentHours?.ToString() ?? "";
    }

    private void ApplyRoleLimits()
    {
        var developer = _session.Role == "developer";
        if (!developer)
        {
            return;
        }

        _assignee.Enabled = false;
        if (_ticket == null)
        {
            _status.Enabled = false;
            return;
        }

        var ownNew = _ticket.AuthorId == _session.UserId && _ticket.StatusCode == "new" && _ticket.AssigneeId == null;
        var assignee = _ticket.AssigneeId == _session.UserId;
        var content = ownNew;
        _title.ReadOnly = !content;
        _description.ReadOnly = !content;
        _application.Enabled = content;
        _version.Enabled = content;
        _priority.Enabled = content;
        _type.Enabled = content;
        _category.Enabled = content;
        _due.Enabled = content;
        _estimated.ReadOnly = !content;
        _spent.ReadOnly = !assignee && !content;
        _status.Enabled = assignee;
        if (assignee)
        {
            var allowed = _lookups.Statuses
                .Where(item => item.Id == _ticket.StatusId || item.Code is "in_progress" or "review" or "done")
                .Cast<object>()
                .ToArray();
            _status.Items.Clear();
            _status.Items.AddRange(allowed);
            SelectStatus(_ticket.StatusId);
        }
    }

    private void FillVersions()
    {
        var selected = _version.SelectedItem is VersionItem current ? current.Id : _ticket?.VersionId;
        _version.Items.Clear();
        _version.Items.Add("—");
        if (_application.SelectedItem is NamedItem application)
        {
            foreach (var version in _lookups.Versions.Where(item => item.ApplicationId == application.Id))
            {
                _version.Items.Add(version);
            }
        }

        _version.SelectedIndex = 0;
        if (selected != null)
        {
            SelectById(_version, selected.Value);
        }
    }

    private void SelectStatus(int id)
    {
        if (_status.Items.Count == 0)
        {
            _status.Items.AddRange(_lookups.Statuses.Cast<object>().ToArray());
        }

        SelectById(_status, id);
    }

    private static void SelectById(ComboBox combo, int id)
    {
        for (var i = 0; i < combo.Items.Count; i++)
        {
            var itemId = combo.Items[i] switch
            {
                NamedItem named => named.Id,
                VersionItem version => version.Id,
                StatusItem status => status.Id,
                _ => -1
            };
            if (itemId == id)
            {
                combo.SelectedIndex = i;
                return;
            }
        }
    }

    private static void SelectCode(ComboBox combo, string code)
    {
        for (var i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is CodedItem item && item.Code == code)
            {
                combo.SelectedIndex = i;
                return;
            }
        }
    }

    private async Task Save()
    {
        try
        {
            var input = new TicketWrite
            {
                Title = _title.Text,
                Description = _description.Text,
                ApplicationId = (_application.SelectedItem as NamedItem)?.Id ?? 0,
                VersionId = (_version.SelectedItem as VersionItem)?.Id,
                StatusId = (_status.SelectedItem as StatusItem)?.Id ?? 0,
                Priority = (_priority.SelectedItem as CodedItem)?.Code ?? "",
                RequestType = (_type.SelectedItem as CodedItem)?.Code ?? "",
                Category = (_category.SelectedItem as CodedItem)?.Code,
                AssigneeId = (_assignee.SelectedItem as UserRow)?.Id,
                DueDate = _due.Checked ? DateOnly.FromDateTime(_due.Value) : null,
                EstimatedHours = ParseHours(_estimated.Text),
                SpentHours = ParseHours(_spent.Text)
            };

            if (_ticket == null)
            {
                await _api.CreateTicket(input);
            }
            else
            {
                await _api.UpdateTicket(_ticket.Id, input);
            }

            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "Заявка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private static decimal? ParseHours(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        if (!decimal.TryParse(text.Replace('.', ','), out var value) && !decimal.TryParse(text.Replace(',', '.'), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out value))
        {
            throw new InvalidOperationException("Часы нужно указать числом.");
        }

        return value;
    }
}
