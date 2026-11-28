using System.Net;
using System.Net.Sockets;
using ChatApp.Core;

namespace ChatApp.Server;

/// <summary>
/// Sunucu penceresi: sunucuyu başlatıp durdurur, bağlı istemcileri ve sunucu günlüğünü gösterir.
/// </summary>
public class MainForm : Form
{
    private readonly ChatServer _server = new();

    private readonly NumericUpDown _portBox = new() { Minimum = 1, Maximum = 65535, Value = ChatProtocol.DefaultPort, Width = 80 };
    private readonly Button _startButton = new() { Text = "Sunucuyu Başlat", AutoSize = true };
    private readonly Button _stopButton = new() { Text = "Sunucuyu Durdur", AutoSize = true, Enabled = false };

    private readonly Label _statusLabel = new()
    {
        AutoSize = true,
        Font = new Font("Segoe UI", 10F, FontStyle.Bold),
        Anchor = AnchorStyles.Left,
        Margin = new Padding(16, 6, 3, 3)
    };

    private readonly ListView _clientList = new()
    {
        Dock = DockStyle.Fill,
        View = View.Details,
        FullRowSelect = true,
        GridLines = true,
        HideSelection = false
    };

    private readonly ListBox _logBox = new()
    {
        Dock = DockStyle.Fill,
        Font = new Font("Consolas", 9.5F),
        IntegralHeight = false,
        HorizontalScrollbar = true
    };

    private readonly Label _ipLabel = new()
    {
        Dock = DockStyle.Fill,
        AutoSize = true,
        ForeColor = SystemColors.GrayText
    };

    private readonly ToolStripStatusLabel _countLabel = new() { Text = "Bağlı istemci: 0" };

    public MainForm()
    {
        Text = "Chat Sunucusu";
        ClientSize = new Size(860, 540);
        MinimumSize = new Size(700, 420);
        StartPosition = FormStartPosition.CenterScreen;

        BuildLayout();
        WireEvents();
        UpdateState();
        _ipLabel.Text = "Bu bilgisayarın IP adresleri (istemci başka bilgisayardaysa bunlardan birini girsin): " + GetLocalAddresses();
    }

    // ---------------------------------------------------------------- Arayüz

    private void BuildLayout()
    {
        _clientList.Columns.Add("Kullanıcı", 150);
        _clientList.Columns.Add("Adres", 170);
        _clientList.Columns.Add("Bağlanma zamanı", 130);

        var topBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 8, 8, 4), WrapContents = false };
        topBar.Controls.Add(new Label { Text = "Port:", AutoSize = true, Margin = new Padding(3, 7, 3, 3) });
        topBar.Controls.AddRange(new Control[] { _portBox, _startButton, _stopButton, _statusLabel });

        var clientsGroup = new GroupBox { Text = "Bağlı istemciler", Dock = DockStyle.Fill, Padding = new Padding(6) };
        clientsGroup.Controls.Add(_clientList);
        var logGroup = new GroupBox { Text = "Sunucu günlüğü", Dock = DockStyle.Fill, Padding = new Padding(6) };
        logGroup.Controls.Add(_logBox);

        var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1 };
        Load += (_, _) => split.SplitterDistance = 400; // Boyut belli olduktan sonra ayarlanmalıdır
        split.Panel1.Controls.Add(clientsGroup);
        split.Panel2.Controls.Add(logGroup);

        var bottomPanel = new Panel { Dock = DockStyle.Bottom, Height = 40, Padding = new Padding(10, 4, 10, 4) };
        bottomPanel.Controls.Add(_ipLabel);

        var statusStrip = new StatusStrip();
        statusStrip.Items.Add(_countLabel);

        // Eklenme sırası: Fill önce, kenara yaslananlar sonra.
        Controls.Add(split);
        Controls.Add(bottomPanel);
        Controls.Add(statusStrip);
        Controls.Add(topBar);
    }

    private void WireEvents()
    {
        _startButton.Click += (_, _) => StartServer();
        _stopButton.Click += async (_, _) => await StopServerAsync();

        // Sunucu olayları thread-pool'dan gelir; arayüze UI iş parçacığında dokunulur.
        _server.LogEntry += text => RunOnUi(() => AddLog(text));
        _server.ClientsChanged += () => RunOnUi(RefreshClients);

        // Pencere kapanırken sunucu düzgünce durdurulsun.
        FormClosing += (_, _) => Task.Run(() => _server.StopAsync()).Wait(TimeSpan.FromSeconds(2));
    }

    // ------------------------------------------------------------- İşlemler

    private void StartServer()
    {
        try
        {
            _server.Start((int)_portBox.Value);
        }
        catch (ChatException ex)
        {
            MessageBox.Show(this, ex.Message, "Sunucu başlatılamadı", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        UpdateState();
        RefreshClients();
    }

    private async Task StopServerAsync()
    {
        _stopButton.Enabled = false;
        await _server.StopAsync();
        UpdateState();
        RefreshClients();
    }

    private void UpdateState()
    {
        bool running = _server.IsRunning;
        _startButton.Enabled = !running;
        _stopButton.Enabled = running;
        _portBox.Enabled = !running;

        _statusLabel.Text = running ? $"● ÇALIŞIYOR (port {_server.Port})" : "■ DURDU";
        _statusLabel.ForeColor = running ? Color.ForestGreen : Color.Gray;
    }

    private void RefreshClients()
    {
        IReadOnlyList<ClientInfo> clients = _server.GetClients();

        _clientList.BeginUpdate();
        _clientList.Items.Clear();
        foreach (ClientInfo client in clients)
        {
            var item = new ListViewItem(client.UserName);
            item.SubItems.Add(client.EndPoint);
            item.SubItems.Add(client.ConnectedAt.ToString("dd.MM.yyyy HH:mm:ss"));
            _clientList.Items.Add(item);
        }
        _clientList.EndUpdate();

        _countLabel.Text = $"Bağlı istemci: {clients.Count}";
        UpdateState();
    }

    private void AddLog(string text)
    {
        _logBox.Items.Add(text);
        _logBox.TopIndex = Math.Max(0, _logBox.Items.Count - 1);
    }

    // --------------------------------------------------------------- Yardımcı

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

    private static string GetLocalAddresses()
    {
        try
        {
            string[] addresses = Dns.GetHostEntry(Dns.GetHostName()).AddressList
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork)
                .Select(a => a.ToString())
                .ToArray();
            return addresses.Length > 0 ? string.Join(", ", addresses) : "bulunamadı";
        }
        catch (SocketException)
        {
            return "bulunamadı";
        }
    }
}
