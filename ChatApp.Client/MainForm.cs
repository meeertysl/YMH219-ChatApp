using ChatApp.Core;

namespace ChatApp.Client;

/// <summary>
/// İstemci penceresi: sunucuya kullanıcı adıyla bağlanır, mesaj gönderir ve alır.
/// </summary>
public class MainForm : Form
{
    private ChatClient? _client;

    private readonly TextBox _hostBox = new() { Text = "127.0.0.1", Width = 120 };
    private readonly NumericUpDown _portBox = new() { Minimum = 1, Maximum = 65535, Value = ChatProtocol.DefaultPort, Width = 70 };
    private readonly TextBox _userBox = new() { Width = 110, MaxLength = ChatProtocol.MaxUserNameLength, PlaceholderText = "kullanıcı adı" };
    private readonly Button _connectButton = new() { Text = "Bağlan", AutoSize = true };
    private readonly Button _disconnectButton = new() { Text = "Bağlantıyı Kes", AutoSize = true, Enabled = false };

    private readonly RichTextBox _chatBox = new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        BackColor = Color.White,
        Font = new Font("Segoe UI", 10F),
        DetectUrls = false
    };

    private readonly ListBox _userList = new() { Dock = DockStyle.Fill, IntegralHeight = false };

    private readonly TextBox _inputBox = new()
    {
        Dock = DockStyle.Fill,
        MaxLength = ChatProtocol.MaxMessageLength,
        PlaceholderText = "Mesajınızı yazın (özel mesaj: /w kullanıcı mesaj)",
        Enabled = false
    };

    private readonly Button _sendButton = new() { Text = "Gönder", AutoSize = true, Enabled = false };
    private readonly ToolStripStatusLabel _statusLabel = new() { Text = "Bağlı değil", Spring = true, TextAlign = ContentAlignment.MiddleLeft };

    public MainForm()
    {
        Text = "Chat İstemcisi";
        ClientSize = new Size(820, 560);
        MinimumSize = new Size(640, 420);
        StartPosition = FormStartPosition.CenterScreen;

        BuildLayout();
        WireEvents();
        UpdateConnectionState(false);
    }

    // ---------------------------------------------------------------- Arayüz

    private void BuildLayout()
    {
        var topBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 8, 8, 4), WrapContents = false };
        topBar.Controls.Add(NewLabel("Sunucu:"));
        topBar.Controls.Add(_hostBox);
        topBar.Controls.Add(NewLabel("Port:"));
        topBar.Controls.Add(_portBox);
        topBar.Controls.Add(NewLabel("Ad:"));
        topBar.Controls.Add(_userBox);
        topBar.Controls.Add(_connectButton);
        topBar.Controls.Add(_disconnectButton);

        var usersGroup = new GroupBox { Text = "Çevrimiçi", Dock = DockStyle.Fill, Padding = new Padding(6) };
        usersGroup.Controls.Add(_userList);

        var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel2 };
        Load += (_, _) => split.SplitterDistance = split.Width - 180; // Boyut belli olduktan sonra ayarlanmalıdır
        split.Panel1.Controls.Add(_chatBox);
        split.Panel2.Controls.Add(usersGroup);

        var inputRow = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 40, ColumnCount = 2, Padding = new Padding(8, 4, 8, 4) };
        inputRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        inputRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        inputRow.Controls.Add(_inputBox, 0, 0);
        inputRow.Controls.Add(_sendButton, 1, 0);

        var statusStrip = new StatusStrip();
        statusStrip.Items.Add(_statusLabel);

        // Eklenme sırası: Fill önce, kenara yaslananlar sonra.
        Controls.Add(split);
        Controls.Add(inputRow);
        Controls.Add(statusStrip);
        Controls.Add(topBar);
    }

    private static Label NewLabel(string text) =>
        new() { Text = text, AutoSize = true, Margin = new Padding(8, 7, 3, 3) };

    private void WireEvents()
    {
        _connectButton.Click += async (_, _) => await ConnectAsync();
        _disconnectButton.Click += (_, _) => _client?.Disconnect();
        _sendButton.Click += async (_, _) => await SendAsync();
        FormClosing += (_, _) => _client?.Disconnect();
    }

    // ------------------------------------------------------------- Bağlantı

    private async Task ConnectAsync()
    {
        var client = new ChatClient();
        client.MessageReceived += message => RunOnUi(() => { if (client == _client) HandleMessage(message); });
        client.Disconnected += reason => RunOnUi(() => { if (client == _client) HandleDisconnected(reason); });

        _connectButton.Enabled = false;
        SetStatus("Bağlanılıyor...");
        try
        {
            _client = client;
            await client.ConnectAsync(_hostBox.Text, (int)_portBox.Value, _userBox.Text);
        }
        catch (ChatException ex)
        {
            _client = null;
            _connectButton.Enabled = true;
            SetStatus("Bağlantı kurulamadı.");
            MessageBox.Show(this, ex.Message, "Bağlantı hatası", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _chatBox.Clear();
        UpdateConnectionState(true);
        AppendLine($"[{DateTime.Now:HH:mm:ss}] {_hostBox.Text}:{_portBox.Value} sunucusuna \"{client.UserName}\" olarak bağlandınız.", Color.DimGray, italic: true);
        _inputBox.Focus();
    }

    private void HandleDisconnected(string? reason)
    {
        _client = null;
        UpdateConnectionState(false);
        _userList.Items.Clear();

        if (reason == null)
        {
            AppendLine($"[{DateTime.Now:HH:mm:ss}] Bağlantı kesildi.", Color.DimGray, italic: true);
        }
        else
        {
            // Beklenmedik kopma: uygulama kapanmaz, kullanıcı bilgilendirilir ve yeniden bağlanabilir.
            AppendLine($"[{DateTime.Now:HH:mm:ss}] {reason}", Color.Firebrick, italic: true);
            SetStatus(reason);
        }
    }

    private void UpdateConnectionState(bool connected)
    {
        _hostBox.Enabled = !connected;
        _portBox.Enabled = !connected;
        _userBox.Enabled = !connected;
        _connectButton.Enabled = !connected;
        _disconnectButton.Enabled = connected;
        _inputBox.Enabled = connected;
        _sendButton.Enabled = connected;
        AcceptButton = connected ? _sendButton : _connectButton; // Enter tuşu duruma göre çalışsın

        if (connected)
        {
            SetStatus($"● Bağlı: {_hostBox.Text}:{_portBox.Value} ({_client?.UserName})");
        }
        else
        {
            SetStatus("Bağlı değil");
        }
    }

    // --------------------------------------------------------------- Mesajlar

    private async Task SendAsync()
    {
        string text = _inputBox.Text.Trim();
        if (text.Length == 0 || _client == null)
        {
            return;
        }

        try
        {
            await _client.SendInputAsync(text);
            _inputBox.Clear();
        }
        catch (ChatException ex)
        {
            SetStatus(ex.Message);
            MessageBox.Show(this, ex.Message, "Mesaj gönderilemedi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void HandleMessage(ChatMessage message)
    {
        string time = message.Time.ToString("HH:mm:ss");
        bool mine = string.Equals(message.Sender, _client?.UserName, StringComparison.OrdinalIgnoreCase);

        switch (message.Type)
        {
            case MessageType.Chat:
                AppendLine($"[{time}] {message.Sender}: {message.Text}", mine ? Color.RoyalBlue : Color.Black);
                break;

            case MessageType.Private:
                string direction = mine ? $"Ben → {message.Recipient}" : $"{message.Sender} → Ben";
                AppendLine($"[{time}] (özel) {direction}: {message.Text}", Color.DarkMagenta);
                break;

            case MessageType.System:
                AppendLine($"[{time}] {message.Text}", Color.DimGray, italic: true);
                break;

            case MessageType.Error:
                AppendLine($"[{time}] Hata: {message.Text}", Color.Firebrick, italic: true);
                break;

            case MessageType.UserList:
                _userList.Items.Clear();
                _userList.Items.AddRange((message.Users ?? new List<string>()).Cast<object>().ToArray());
                break;
        }
    }

    private void AppendLine(string text, Color color, bool italic = false)
    {
        _chatBox.SelectionStart = _chatBox.TextLength;
        _chatBox.SelectionLength = 0;
        _chatBox.SelectionColor = color;
        _chatBox.SelectionFont = new Font(_chatBox.Font, italic ? FontStyle.Italic : FontStyle.Regular);
        _chatBox.AppendText(text + Environment.NewLine);
        _chatBox.SelectionColor = _chatBox.ForeColor;
        _chatBox.ScrollToCaret();
    }

    // --------------------------------------------------------------- Yardımcı

    private void SetStatus(string text) => _statusLabel.Text = text;

    private void RunOnUi(Action action)
    {
        if (IsDisposed || !IsHandleCreated)
        {
            return;
        }

        try
        {
            BeginInvoke(action);
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException)
        {
            // Pencere kapanırken gelen olaylar yok sayılır.
        }
    }
}
