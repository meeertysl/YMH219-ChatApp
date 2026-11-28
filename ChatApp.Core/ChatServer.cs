using System.Net;
using System.Net.Sockets;
using System.Text;

namespace ChatApp.Core;

/// <summary>Sunucuya bağlı bir istemcinin temel bilgileri.</summary>
public record ClientInfo(string UserName, string EndPoint, DateTime ConnectedAt);

/// <summary>
/// TcpListener tabanlı sohbet sunucusu. Her istemci kendi async döngüsünde çalışır;
/// gelen mesajlar bağlı tüm istemcilere (veya özel mesajsa tek kişiye) iletilir.
/// Olaylar thread-pool iş parçacıklarında tetiklenir; arayüz kendisi UI iş parçacığına geçmelidir.
/// </summary>
public class ChatServer
{
    private static readonly TimeSpan JoinTimeout = TimeSpan.FromSeconds(10);

    private readonly object _sync = new();
    private readonly List<ClientSession> _sessions = new();
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptTask;

    public bool IsRunning { get; private set; }

    /// <summary>Dinlenen port (0 verilirse sistemin seçtiği port).</summary>
    public int Port { get; private set; }

    /// <summary>Bir istemci katıldı.</summary>
    public event Action<ClientInfo>? ClientConnected;

    /// <summary>Bir istemci ayrıldı.</summary>
    public event Action<ClientInfo>? ClientDisconnected;

    /// <summary>Bağlı istemci listesi değişti.</summary>
    public event Action? ClientsChanged;

    /// <summary>Sunucu günlüğüne eklenecek satır (zaman bilgisiyle).</summary>
    public event Action<string>? LogEntry;

    /// <summary>Bağlı istemcilerin anlık listesi.</summary>
    public IReadOnlyList<ClientInfo> GetClients()
    {
        lock (_sync)
        {
            return _sessions.Select(s => s.ToInfo()).ToList();
        }
    }

    /// <summary>Verilen portta dinlemeye başlar. Port kullanımdaysa <see cref="ChatException"/> fırlatır.</summary>
    public void Start(int port)
    {
        if (IsRunning)
        {
            throw new ChatException("Sunucu zaten çalışıyor.");
        }

        var listener = new TcpListener(IPAddress.Any, port);
        try
        {
            listener.Start();
        }
        catch (Exception ex) when (ex is SocketException or ArgumentOutOfRangeException)
        {
            throw new ChatException($"Sunucu {port} portunda başlatılamadı: {ex.Message}", ex);
        }

        _listener = listener;
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _cts = new CancellationTokenSource();
        IsRunning = true;
        _acceptTask = AcceptLoopAsync(listener, _cts.Token);
        Log($"Sunucu {Port} portunda dinlemeye başladı.");
    }

    /// <summary>Dinlemeyi durdurur ve tüm bağlantıları kapatır.</summary>
    public async Task StopAsync()
    {
        if (!IsRunning)
        {
            return;
        }

        IsRunning = false;
        _cts?.Cancel();
        _listener?.Stop();

        List<ClientSession> snapshot;
        lock (_sync)
        {
            snapshot = _sessions.ToList();
        }

        foreach (ClientSession session in snapshot)
        {
            session.Close();
        }

        if (_acceptTask != null)
        {
            try
            {
                await _acceptTask.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                // Durdurma sırasında beklenen hatalar
            }
        }

        Log("Sunucu durduruldu.");
        ClientsChanged?.Invoke();
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                TcpClient tcp = await listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
                _ = HandleClientAsync(tcp, token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
            {
                break;
            }
            catch (SocketException ex)
            {
                if (token.IsCancellationRequested)
                {
                    break;
                }

                Log($"Bağlantı kabul edilirken hata: {ex.Message}");
            }
        }
    }

    private async Task HandleClientAsync(TcpClient tcp, CancellationToken token)
    {
        var session = new ClientSession(tcp);
        bool joined = false;

        try
        {
            if (!await JoinAsync(session, token).ConfigureAwait(false))
            {
                return;
            }

            joined = true;
            Log($"{session.UserName} bağlandı ({session.EndPoint}).");
            ClientConnected?.Invoke(session.ToInfo());
            ClientsChanged?.Invoke();

            await session.SendAsync(ChatMessage.System("Sunucuya bağlandınız.")).ConfigureAwait(false);
            await BroadcastAsync(ChatMessage.System($"{session.UserName} sohbete katıldı.")).ConfigureAwait(false);
            await BroadcastUserListAsync().ConfigureAwait(false);

            await ReceiveLoopAsync(session, token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or OperationCanceledException)
        {
            // Bağlantı koptu veya sunucu durduruldu; temizlik finally içinde yapılır.
        }
        finally
        {
            session.Close();
            if (joined)
            {
                lock (_sync)
                {
                    _sessions.Remove(session);
                }

                Log($"{session.UserName} ayrıldı.");
                ClientDisconnected?.Invoke(session.ToInfo());
                ClientsChanged?.Invoke();

                if (!token.IsCancellationRequested)
                {
                    await BroadcastAsync(ChatMessage.System($"{session.UserName} sohbetten ayrıldı.")).ConfigureAwait(false);
                    await BroadcastUserListAsync().ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>İlk mesajı (Join) okur, kullanıcı adını doğrular ve oturumu listeye ekler.</summary>
    private async Task<bool> JoinAsync(ClientSession session, CancellationToken token)
    {
        using var joinCts = CancellationTokenSource.CreateLinkedTokenSource(token);
        joinCts.CancelAfter(JoinTimeout);

        string? line = await session.ReadLineAsync(joinCts.Token).ConfigureAwait(false);
        ChatMessage? join = line == null ? null : ChatMessage.FromLine(line);
        if (join?.Type != MessageType.Join)
        {
            await session.SendAsync(ChatMessage.Error("Önce kullanıcı adı ile katılmalısınız.")).ConfigureAwait(false);
            return false;
        }

        string name = join.Sender.Trim();
        string? error = ChatProtocol.ValidateUserName(name);

        if (error == null)
        {
            lock (_sync)
            {
                if (_sessions.Any(s => string.Equals(s.UserName, name, StringComparison.OrdinalIgnoreCase)))
                {
                    error = $"\"{name}\" kullanıcı adı zaten kullanılıyor.";
                }
                else
                {
                    session.UserName = name;
                    _sessions.Add(session);
                }
            }
        }

        if (error != null)
        {
            Log($"{session.EndPoint} katılamadı: {error}");
            await session.SendAsync(ChatMessage.Error(error)).ConfigureAwait(false);
            return false;
        }

        return true;
    }

    private async Task ReceiveLoopAsync(ClientSession session, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            string? line = await session.ReadLineAsync(token).ConfigureAwait(false);
            if (line == null)
            {
                break; // İstemci bağlantıyı kapattı
            }

            if (line.Length > ChatProtocol.MaxLineLength)
            {
                Log($"{session.UserName} çok uzun veri gönderdiği için bağlantısı kesildi.");
                break;
            }

            ChatMessage? message = ChatMessage.FromLine(line);
            if (message == null)
            {
                continue;
            }

            await HandleMessageAsync(session, message).ConfigureAwait(false);
        }
    }

    private async Task HandleMessageAsync(ClientSession session, ChatMessage message)
    {
        string text = message.Text.Trim();
        if (text.Length > ChatProtocol.MaxMessageLength)
        {
            text = text[..ChatProtocol.MaxMessageLength];
        }

        if (text.Length == 0)
        {
            return;
        }

        // Gönderen adı ve zaman istemciden alınmaz; sunucu belirler (sahte kimliği önler).
        switch (message.Type)
        {
            case MessageType.Chat:
                Log($"{session.UserName}: {text}");
                await BroadcastAsync(new ChatMessage { Type = MessageType.Chat, Sender = session.UserName, Text = text }).ConfigureAwait(false);
                break;

            case MessageType.Private:
                await SendPrivateAsync(session, message.Recipient, text).ConfigureAwait(false);
                break;
        }
    }

    private async Task SendPrivateAsync(ClientSession sender, string? recipientName, string text)
    {
        ClientSession? recipient;
        lock (_sync)
        {
            recipient = _sessions.FirstOrDefault(s => string.Equals(s.UserName, recipientName, StringComparison.OrdinalIgnoreCase));
        }

        if (recipient == null)
        {
            await sender.SendAsync(ChatMessage.Error($"\"{recipientName}\" adlı çevrimiçi kullanıcı bulunamadı.")).ConfigureAwait(false);
            return;
        }

        Log($"{sender.UserName} → {recipient.UserName} (özel): {text}");
        var message = new ChatMessage
        {
            Type = MessageType.Private,
            Sender = sender.UserName,
            Recipient = recipient.UserName,
            Text = text
        };

        await recipient.SendAsync(message).ConfigureAwait(false);
        if (!ReferenceEquals(recipient, sender))
        {
            await sender.SendAsync(message).ConfigureAwait(false); // Gönderen de kendi mesajını görsün
        }
    }

    private async Task BroadcastAsync(ChatMessage message)
    {
        List<ClientSession> targets;
        lock (_sync)
        {
            targets = _sessions.ToList();
        }

        await Task.WhenAll(targets.Select(s => s.SendAsync(message))).ConfigureAwait(false);
    }

    private Task BroadcastUserListAsync()
    {
        List<string> names;
        lock (_sync)
        {
            names = _sessions.Select(s => s.UserName).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        return BroadcastAsync(new ChatMessage { Type = MessageType.UserList, Sender = "Sunucu", Users = names });
    }

    private void Log(string text) => LogEntry?.Invoke($"[{DateTime.Now:HH:mm:ss}] {text}");

    /// <summary>Tek bir istemci bağlantısı: okuma/yazma akışları ve kullanıcı bilgisi.</summary>
    private sealed class ClientSession
    {
        private readonly TcpClient _tcp;
        private readonly StreamReader _reader;
        private readonly StreamWriter _writer;
        private readonly SemaphoreSlim _sendLock = new(1, 1); // Aynı anda tek yazma

        public string UserName { get; set; } = string.Empty;
        public string EndPoint { get; }
        public DateTime ConnectedAt { get; } = DateTime.Now;

        public ClientSession(TcpClient tcp)
        {
            _tcp = tcp;
            EndPoint = tcp.Client.RemoteEndPoint?.ToString() ?? "bilinmiyor";
            NetworkStream stream = tcp.GetStream();
            _reader = new StreamReader(stream, new UTF8Encoding(false));
            _writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
        }

        public ClientInfo ToInfo() => new(UserName, EndPoint, ConnectedAt);

        public async ValueTask<string?> ReadLineAsync(CancellationToken token) =>
            await _reader.ReadLineAsync(token).ConfigureAwait(false);

        /// <summary>Mesaj gönderir; hata olursa bağlantıyı kapatır ve false döner (diğer istemcileri etkilemez).</summary>
        public async Task<bool> SendAsync(ChatMessage message)
        {
            await _sendLock.WaitAsync().ConfigureAwait(false);
            try
            {
                await _writer.WriteLineAsync(message.ToLine()).ConfigureAwait(false);
                return true;
            }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
            {
                Close();
                return false;
            }
            finally
            {
                _sendLock.Release();
            }
        }

        public void Close()
        {
            try
            {
                _tcp.Close();
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
            {
                // Zaten kapalı
            }
        }
    }
}
