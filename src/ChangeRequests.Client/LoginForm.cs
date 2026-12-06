namespace ChangeRequests.Client;

sealed class LoginForm : Form
{
    private readonly ApiClient _api = new();
    private readonly TextBox _login = new() { Width = 260 };
    private readonly TextBox _password = new() { Width = 260, UseSystemPasswordChar = true };
    private readonly Label _status = new() { AutoSize = true, ForeColor = Theme.Muted };

    public LoginForm()
    {
        Text = "Вход — учёт заявок ВК-ИТ";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(460, 390);

        var title = new Label
        {
            Text = "Заявки на доработку ПО",
            Font = new Font("Segoe UI", 16F, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(28, 24)
        };
        var subtitle = new Label
        {
            Text = "ООО «ВК-ИТ»",
            AutoSize = true,
            Location = new Point(28, 58)
        };
        var loginLabel = new Label { Text = "Логин", AutoSize = true, Location = new Point(28, 100) };
        _login.Location = new Point(28, 122);
        _login.Text = "admin";
        var passwordLabel = new Label { Text = "Пароль", AutoSize = true, Location = new Point(28, 158) };
        _password.Location = new Point(28, 180);
        _password.Text = "admin123";

        var enter = Theme.MakeButton("Войти");
        enter.Location = new Point(28, 224);
        enter.Click += async (_, _) => await SignIn();
        AcceptButton = enter;

        var swagger = new LinkLabel
        {
            Text = "Описание API (Swagger)",
            AutoSize = true,
            Location = new Point(140, 232),
            LinkColor = Theme.Header
        };
        swagger.Click += (_, _) =>
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ApiClient.BaseUrl + "/swagger")
            {
                UseShellExecute = true
            });
        };

        _status.Location = new Point(28, 268);
        var hint = new Label
        {
            AutoSize = true,
            Location = new Point(28, 300),
            ForeColor = Theme.Muted,
            Text = "admin / admin123 — администратор\r\nmanager / manager123 — руководитель\r\ndeveloper / developer123 — разработчик"
        };

        Controls.AddRange([title, subtitle, loginLabel, _login, passwordLabel, _password, enter, swagger, _status, hint]);
        Theme.Apply(this);
        hint.ForeColor = Theme.Muted;
        _status.ForeColor = Theme.Muted;
        Load += async (_, _) => await EnsureServer();
        FormClosed += (_, _) => _api.Dispose();
    }

    private async Task EnsureServer()
    {
        _status.Text = "Проверка сервера...";
        if (await _api.IsUp())
        {
            _status.Text = "Сервер доступен: " + ApiClient.BaseUrl;
            return;
        }

        _status.Text = "Запуск сервера API...";
        try
        {
            ApiClient.TryStartServer();
        }
        catch (Exception exception)
        {
            _status.Text = exception.Message;
            return;
        }

        for (var attempt = 0; attempt < 40 && !await _api.IsUp(); attempt++)
        {
            await Task.Delay(500);
        }

        _status.Text = await _api.IsUp()
            ? "Сервер доступен: " + ApiClient.BaseUrl
            : "Сервер не запустился. Запустите проект ChangeRequests.Api.";
    }

    private async Task SignIn()
    {
        try
        {
            await _api.Login(_login.Text, _password.Text);
            Hide();
            using var main = new MainForm(_api);
            main.ShowDialog(this);
            Show();
            _password.Clear();
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, exception.Message, "Вход", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
