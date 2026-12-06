namespace ChangeRequests.Client;

static class GridDialog
{
    public static void Show(IWin32Window owner, string title, object data)
    {
        using var form = new Form
        {
            Text = title,
            StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(900, 480)
        };
        var grid = new DataGridView { Dock = DockStyle.Fill, DataSource = data };
        form.Controls.Add(grid);
        Theme.Apply(form);
        form.ShowDialog(owner);
    }
}

static class TextDialog
{
    public static void Show(IWin32Window owner, string title, string text)
    {
        using var form = new Form
        {
            Text = title,
            StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(760, 520)
        };
        var box = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            Text = text,
            Font = new Font("Consolas", 9F)
        };
        form.Controls.Add(box);
        Theme.Apply(form);
        box.BackColor = Theme.Card;
        box.ForeColor = Theme.Text;
        form.ShowDialog(owner);
    }
}

static class BackupPick
{
    public static string? Choose(IWin32Window owner, List<BackupInfo> files)
    {
        using var form = new Form
        {
            Text = "Выбор копии",
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(420, 280),
            MaximizeBox = false,
            MinimizeBox = false
        };
        var list = new ListBox { Dock = DockStyle.Fill };
        foreach (var file in files)
        {
            list.Items.Add(file.FileName + "  (" + (file.SizeBytes / 1024) + " КБ)");
        }

        list.SelectedIndex = 0;
        var ok = Theme.MakeButton("Восстановить");
        ok.Dock = DockStyle.Bottom;
        string? chosen = null;
        ok.Click += (_, _) =>
        {
            if (list.SelectedIndex >= 0)
            {
                chosen = files[list.SelectedIndex].FileName;
                form.DialogResult = DialogResult.OK;
            }
        };
        form.Controls.Add(list);
        form.Controls.Add(ok);
        Theme.Apply(form);
        return form.ShowDialog(owner) == DialogResult.OK ? chosen : null;
    }
}

sealed class NoticeForm : Form
{
    private readonly ApiClient _api;
    private readonly DataGridView _grid = new() { Dock = DockStyle.Fill };

    public NoticeForm(ApiClient api, NotificationList list)
    {
        _api = api;
        Text = "Уведомления";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(760, 420);
        var read = Theme.MakeButton("Отметить прочитанным");
        read.Dock = DockStyle.Bottom;
        read.Click += async (_, _) =>
        {
            if (_grid.CurrentRow?.DataBoundItem is NoticeRow row && !row.Прочитано)
            {
                await _api.MarkRead(row.Id);
                row.Прочитано = true;
                _grid.Refresh();
            }
        };
        _grid.DataSource = list.Items.Select(item => new NoticeRow(item)).ToList();
        Controls.Add(_grid);
        Controls.Add(read);
        Theme.Apply(this);
        if (_grid.Columns.Count > 0)
        {
            var idColumn = _grid.Columns[nameof(NoticeRow.Id)];
            if (idColumn != null)
            {
                idColumn.Visible = false;
            }
        }
    }

    private sealed class NoticeRow
    {
        public NoticeRow(Notice notice)
        {
            Id = notice.Id;
            Время = notice.CreatedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm");
            Заявка = notice.Number ?? "";
            Текст = notice.Message;
            Прочитано = notice.IsRead;
        }

        [System.ComponentModel.Browsable(false)]
        public long Id { get; }
        public string Время { get; }
        public string Заявка { get; }
        public string Текст { get; }
        public bool Прочитано { get; set; }
    }
}

sealed class UsersForm : Form
{
    private readonly ApiClient _api;
    private readonly DataGridView _grid = new() { Dock = DockStyle.Fill };
    private List<UserRow> _users;

    public UsersForm(ApiClient api, Lookups lookups)
    {
        _api = api;
        _users = lookups.Users;
        Text = "Пользователи";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(720, 420);
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, Padding = new Padding(8) };
        var add = Theme.MakeButton("Добавить");
        add.Click += async (_, _) => await AddUser();
        var toggle = Theme.MakeButton("Вкл / выкл");
        toggle.Click += async (_, _) => await Toggle();
        bar.Controls.Add(add);
        bar.Controls.Add(toggle);
        Controls.Add(_grid);
        Controls.Add(bar);
        Theme.Apply(this);
        Bind();
    }

    private void Bind()
    {
        _grid.DataSource = _users.Select(user => new
        {
            user.Id,
            Логин = user.Login,
            Имя = user.FullName,
            Роль = user.RoleName,
            Активен = user.IsActive ? "да" : "нет"
        }).ToList();
        if (_grid.Columns.Count > 0)
        {
            var idColumn = _grid.Columns["Id"];
            if (idColumn != null)
            {
                idColumn.Visible = false;
            }
        }
    }

    private async Task AddUser()
    {
        using var form = new Form
        {
            Text = "Новый пользователь",
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(360, 280),
            MaximizeBox = false,
            MinimizeBox = false
        };
        var login = new TextBox { Location = new Point(140, 16), Width = 180 };
        var password = new TextBox { Location = new Point(140, 48), Width = 180, UseSystemPasswordChar = true };
        var lastName = new TextBox { Location = new Point(140, 80), Width = 180 };
        var firstName = new TextBox { Location = new Point(140, 112), Width = 180 };
        var role = new ComboBox { Location = new Point(140, 144), Width = 180, DropDownStyle = ComboBoxStyle.DropDownList };
        role.Items.AddRange(new object[] { "Разработчик", "Руководитель", "Администратор" });
        role.SelectedIndex = 0;
        form.Controls.AddRange([
            new Label { Text = "Логин", Location = new Point(16, 18), AutoSize = true }, login,
            new Label { Text = "Пароль", Location = new Point(16, 50), AutoSize = true }, password,
            new Label { Text = "Фамилия", Location = new Point(16, 82), AutoSize = true }, lastName,
            new Label { Text = "Имя", Location = new Point(16, 114), AutoSize = true }, firstName,
            new Label { Text = "Роль", Location = new Point(16, 146), AutoSize = true }, role
        ]);
        var save = Theme.MakeButton("Сохранить");
        save.Location = new Point(140, 200);
        save.Click += async (_, _) =>
        {
            var code = role.SelectedIndex switch { 1 => "manager", 2 => "administrator", _ => "developer" };
            try
            {
                await _api.CreateUser(new
                {
                    login = login.Text,
                    password = password.Text,
                    lastName = lastName.Text,
                    firstName = firstName.Text,
                    role = code
                });
                form.DialogResult = DialogResult.OK;
            }
            catch (Exception exception)
            {
                MessageBox.Show(form, exception.Message, "Пользователь", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        form.Controls.Add(save);
        Theme.Apply(form);
        if (form.ShowDialog(this) == DialogResult.OK)
        {
            _users = (await _api.GetLookups()).Users;
            Bind();
        }
    }

    private async Task Toggle()
    {
        if (_grid.CurrentRow == null)
        {
            return;
        }

        if (_grid.CurrentRow.Cells["Id"].Value is not int id)
        {
            return;
        }
        var user = _users.First(item => item.Id == id);
        await _api.UpdateUser(id, new { role = user.Role, isActive = !user.IsActive, password = (string?)null });
        _users = (await _api.GetLookups()).Users;
        Bind();
    }
}
