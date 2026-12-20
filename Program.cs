using System;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

internal sealed class MainForm : Form
{
    readonly TextBox host = new TextBox();
    readonly CheckBox current = new CheckBox();
    readonly TextBox login = new TextBox();
    readonly TextBox password = new TextBox();
    readonly Button read = new Button();
    readonly DataGridView table = new DataGridView();
    readonly Label status = new Label();
    readonly BackgroundWorker worker = new BackgroundWorker();

    [STAThread]
    static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm());
    }

    MainForm()
    {
        Text = "Просмотр оборудования";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(920, 542);
        MinimumSize = new Size(590, 382);
        Label label = new Label();
        label.Text = "DNS-имя или IPv4";
        label.SetBounds(12, 16, 120, 22);
        host.SetBounds(134, 13, 614, 24);
        host.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        host.MaxLength = 254;
        host.Text = Environment.MachineName;
        read.Text = "Получить сведения";
        read.SetBounds(760, 10, 148, 26);
        read.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        read.Click += Start;
        AcceptButton = read;

        current.Text = "Использовать текущую учётную запись Windows";
        current.SetBounds(12, 40, 440, 23);
        current.CheckedChanged += delegate { UpdateCredentials(); };
        current.Checked = true;
        Label userLabel = new Label();
        userLabel.Text = "Логин";
        userLabel.SetBounds(12, 73, 52, 22);
        login.SetBounds(66, 70, 235, 22);
        Label passLabel = new Label();
        passLabel.Text = "Пароль";
        passLabel.SetBounds(313, 73, 62, 22);
        password.SetBounds(377, 70, 200, 22);
        password.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        password.UseSystemPasswordChar = true;
        host.TextChanged += delegate { password.Clear(); };
        login.TextChanged += delegate { password.Clear(); };

        table.SetBounds(12, 110, 896, 390);
        table.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        table.AllowUserToAddRows = false;
        table.AllowUserToDeleteRows = false;
        table.ReadOnly = true;
        table.RowHeadersVisible = false;
        table.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        table.BackgroundColor = SystemColors.Window;
        table.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        table.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;
        table.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
        table.AlternatingRowsDefaultCellStyle.BackColor = Color.AliceBlue;
        table.Columns.Add("category", "Оборудование");
        table.Columns.Add("maker", "Производитель");
        table.Columns.Add("model", "Модель");
        table.Columns.Add("details", "Основные характеристики");
        table.Columns[2].FillWeight = 150;
        table.Columns[3].FillWeight = 175;

        status.SetBounds(12, 508, 896, 30);
        status.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        status.Text = "Для проверки на этом компьютере оставьте его имя в поле ввода.";
        Controls.AddRange(new Control[] { host, current, login, password, read, table, label, userLabel, passLabel, status });
        worker.DoWork += Collect;
        worker.RunWorkerCompleted += Finish;
    }

    void UpdateCredentials()
    {
        login.Enabled = password.Enabled = current.Enabled && !current.Checked;
        if (!password.Enabled) password.Clear();
    }

    void Start(object sender, EventArgs e)
    {
        string address = host.Text.Trim();
        if (!Inventory.ValidHost(address))
        {
            MessageBox.Show(this, "Введите имя компьютера, например PC-01 или pc01.test.local, либо IPv4-адрес, например 192.168.1.10.");
            host.Focus();
            return;
        }
        WmiRequest request = new WmiRequest(address);
        if (!current.Checked)
        {
            string error = request.SetCredentials(login.Text, password.Text);
            if (error != null)
            {
                MessageBox.Show(this, error, "Параметры подключения");
                if (login.Text.Trim().Length == 0) login.Focus();
                else password.Focus();
                return;
            }
        }
        host.Text = address;
        host.Enabled = read.Enabled = current.Enabled = false;
        UpdateCredentials();
        table.Rows.Clear();
        status.Text = "Запрашиваются сведения с " + address + "…";
        worker.RunWorkerAsync(request);
    }

    static void Collect(object sender, DoWorkEventArgs e)
    {
        Inventory inventory = new Inventory();
        inventory.Read((WmiRequest)e.Argument);
        e.Result = inventory;
    }

    void Finish(object sender, RunWorkerCompletedEventArgs e)
    {
        if (IsDisposed || Disposing) return;
        host.Enabled = read.Enabled = current.Enabled = true;
        UpdateCredentials();
        if (e.Error != null)
        {
            status.Text = "Не удалось получить сведения с " + host.Text;
            MessageBox.Show(this, Inventory.Explain(e.Error), status.Text,
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        Inventory result = (Inventory)e.Result;
        foreach (string[] row in result.Rows) table.Rows.Add(row);
        status.Text = host.Text + "   |   Получено записей " + result.Rows.Count +
            "   |   Недоступных категорий " + result.Errors.Count;
        if (result.Errors.Count > 0)
            MessageBox.Show(this, String.Join(Environment.NewLine, result.Errors.ToArray()),
                "Часть данных недоступна", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }
}
