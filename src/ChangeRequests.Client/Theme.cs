namespace ChangeRequests.Client;

static class Theme
{
    public static readonly Color Background = ColorTranslator.FromHtml("#0F0F13");
    public static readonly Color Panel = ColorTranslator.FromHtml("#1A1A23");
    public static readonly Color Card = ColorTranslator.FromHtml("#232330");
    public static readonly Color Accent = ColorTranslator.FromHtml("#6366F1");
    public static readonly Color AccentHover = ColorTranslator.FromHtml("#818CF8");
    public static readonly Color Danger = ColorTranslator.FromHtml("#EF4444");
    public static readonly Color Text = ColorTranslator.FromHtml("#F3F4F6");
    public static readonly Color Muted = ColorTranslator.FromHtml("#9CA3AF");
    public static readonly Color Line = ColorTranslator.FromHtml("#2D2D3A");
    public static readonly Color Header = ColorTranslator.FromHtml("#A78BFA");

    public static void Apply(Control root)
    {
        root.BackColor = Background;
        root.ForeColor = Text;
        root.Font = new Font("Segoe UI", 9F);
        ApplyTo(root);
    }

    public static Button MakeButton(string text, bool danger = false)
    {
        var button = new Button
        {
            Text = text,
            AutoSize = true,
            MinimumSize = new Size(90, 32),
            Margin = new Padding(4),
            Padding = new Padding(10, 4, 10, 4)
        };
        StyleButton(button, danger);
        return button;
    }

    private static void ApplyTo(Control parent)
    {
        foreach (Control control in parent.Controls)
        {
            switch (control)
            {
                case Button button:
                    StyleButton(button, button.Tag as string == "danger");
                    break;
                case TextBox textBox:
                    textBox.BackColor = Card;
                    textBox.ForeColor = Text;
                    textBox.BorderStyle = BorderStyle.FixedSingle;
                    break;
                case ComboBox combo:
                    combo.BackColor = Card;
                    combo.ForeColor = Text;
                    combo.FlatStyle = FlatStyle.Flat;
                    break;
                case CheckBox check:
                    check.ForeColor = Text;
                    break;
                case Label label:
                    label.ForeColor = label.Font.Size >= 14 ? Header : Text;
                    break;
                case DataGridView grid:
                    StyleGrid(grid);
                    break;
                case System.Windows.Forms.Panel or FlowLayoutPanel or GroupBox:
                    control.BackColor = Panel;
                    control.ForeColor = Text;
                    break;
            }

            if (control.HasChildren)
            {
                ApplyTo(control);
            }
        }
    }

    private static void StyleButton(Button button, bool danger)
    {
        button.BackColor = danger ? Danger : Accent;
        button.ForeColor = Color.White;
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 0;
        button.Cursor = Cursors.Hand;
        button.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
    }

    private static void StyleGrid(DataGridView grid)
    {
        grid.BackgroundColor = Background;
        grid.BorderStyle = BorderStyle.None;
        grid.EnableHeadersVisualStyles = false;
        grid.ColumnHeadersDefaultCellStyle.BackColor = Card;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = Header;
        grid.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        grid.ColumnHeadersHeight = 36;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        grid.DefaultCellStyle.BackColor = Panel;
        grid.DefaultCellStyle.ForeColor = Text;
        grid.DefaultCellStyle.SelectionBackColor = Accent;
        grid.DefaultCellStyle.SelectionForeColor = Color.White;
        grid.AlternatingRowsDefaultCellStyle.BackColor = Card;
        grid.GridColor = Line;
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.RowHeadersVisible = false;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.MultiSelect = false;
        grid.ReadOnly = true;
        grid.AllowUserToAddRows = false;
        grid.AllowUserToResizeRows = false;
        grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grid.RowTemplate.Height = 30;
    }
}
