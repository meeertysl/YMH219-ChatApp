using System.Net.Sockets;
using System.Text;

namespace ChatApp.Core;

/// <summary>
/// TcpClient tabanlı sohbet istemcisi. Bağlandıktan sonra arka planda sunucudan gelen
/// mesajları okur ve <see cref="MessageReceived"/> olayı ile bildirir.
/// Olaylar thread-pool iş parçacıklarında tetiklenir; arayüz UI iş parçacığına geçmelidir.
/// </summary>
public class ChatClient
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);

    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private TcpClient? _tcp;
    private StreamReader? _reader;
    private StreamWriter? _writer;
    private CancellationTokenSource? _cts;
    private int _disconnectedRaised;

    public string UserName { get; private set; } = string.Empty;
    public bool IsConnected { get; private set; }

    /// <summary>Sunucudan bir mesaj geldi (sohbet, sistem, kullanıcı listesi, hata).</summary>
    public event Action<ChatMessage>? MessageReceived;

    /// <summary>
    /// Bağlantı sona erdi. Parametre: bağlantı kullanıcı isteğiyle kapatıldıysa null,
    /// beklenmedik şekilde koptuysa kullanıcıya gösterilecek açıklama.
    /// </summary>
    public event Action<string?>? Disconnected;

    /// <summary>
    /// Sunucuya bağlanır ve verilen kullanıcı adıyla katılır.
    /// Başarısızlık durumunda (ulaşılamayan sunucu, kullanıcı adı alınmış vb.) <see cref="ChatException"/> fırlatır.
    /// </summary>
    public async Task ConnectAsync(string host, int port, string userName)
    {
        if (IsConnected)
        {
            throw new ChatException("Zaten bir sunucuya bağlısınız.");
        }

        string? nameError = ChatProtocol.ValidateUserName(userName);
        if (nameError != null)
        {
            throw new ChatException(nameError);
        }

        if (string.IsNullOrWhiteSpace(host))
        {
            throw new ChatException("Sunucu adresi boş olamaz.");
        }

        if (port is < 1 or > 65535)
        {
            throw new ChatException("Port 1 ile 65535 arasında olmalıdır.");
        }

        var tcp = new TcpClient();
        try
        {
            using var connectCts = new CancellationTokenSource(ConnectTimeout);
            await tcp.ConnectAsync(host.Trim(), port, connectCts.Token).ConfigureAwait(false);

            NetworkStream stream = tcp.GetStream();
            var reader = new StreamReader(stream, new UTF8Encoding(false));
            var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };

            await writer.WriteLineAsync(new ChatMessage { Type = MessageType.Join, Sender = userName.Trim() }.ToLine()).ConfigureAwait(false);

            // Sunucunun ilk cevabı katılımın kabul (System) ya da reddedildiğini (Error) bildirir.
            using var joinCts = new CancellationTokenSource(ConnectTimeout);
            string? line = await reader.ReadLineAsync(joinCts.Token).ConfigureAwait(false);
            ChatMessage? first = line == null ? null : ChatMessage.FromLine(line);
            if (first == null)
            {
                throw new ChatException("Sunucu bağlantıyı kapattı.");
            }

            if (first.Type == MessageType.Error)
            {
                throw new ChatException(first.Text);
            }

            _tcp = tcp;
            _reader = reader;
            _writer = writer;
            _cts = new CancellationTokenSource();
            UserName = userName.Trim();
            IsConnected = true;
            Interlocked.Exchange(ref _disconnectedRaised, 0);

            MessageReceived?.Invoke(first);
            _ = ReceiveLoopAsync(reader, _cts.Token);
        }
        catch (OperationCanceledException)
        {
            tcp.Dispose();
            throw new ChatException($"Sunucuya bağlanılamadı: {host}:{port} yanıt vermedi (zaman aşımı).");
        }
        catch (ChatException)
        {
            tcp.Dispose();
            throw;
        }
        catch (Exception ex) when (ex is SocketException or IOException or ObjectDisposedException)
        {
            tcp.Dispose();
            throw new ChatException($"Sunucuya bağlanılamadı ({host}:{port}): {ex.Message}", ex);
        }
    }

    /// <summary>Herkese sohbet mesajı gönderir.</summary>
    public Task SendChatAsync(string text) =>
        SendAsync(new ChatMessage { Type = MessageType.Chat, Sender = UserName, Text = text });

    /// <summary>Tek bir kullanıcıya özel mesaj gönderir.</summary>
    public Task SendPrivateAsync(string recipient, string text) =>
        SendAsync(new ChatMessage { Type = MessageType.Private, Sender = UserName, Recipient = recipient, Text = text });

    /// <summary>Girdi "/w kullanıcı mesaj" ise özel, değilse herkese giden mesaj olarak gönderir.</summary>
    public Task SendInputAsync(string input)
    {
        return ChatProtocol.TryParsePrivate(input, out string recipient, out string text)
            ? SendPrivateAsync(recipient, text)
            : SendChatAsync(input);
    }

    /// <summary>Bağlantıyı kullanıcı isteğiyle kapatır.</summary>
    public void Disconnect()
    {
        if (!IsConnected)
        {
            return;
        }

        RaiseDisconnected(null);
    }

    private async Task SendAsync(ChatMessage message)
    {
        if (!IsConnected || _writer == null)
        {
            throw new ChatException("Sunucuya bağlı değilsiniz.");
        }

        await _sendLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await _writer.WriteLineAsync(message.ToLine()).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            RaiseDisconnected("Mesaj gönderilemedi, sunucu ile bağlantı koptu.");
            throw new ChatException("Mesaj gönderilemedi: sunucu ile bağlantı koptu.", ex);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private async Task ReceiveLoopAsync(StreamReader reader, CancellationToken token)
    {
        string? reason = "Sunucu ile bağlantı koptu.";
        try
        {
            while (!token.IsCancellationRequested)
            {
                string? line = await reader.ReadLineAsync(token).ConfigureAwait(false);
                if (line == null)
                {
                    reason = "Sunucu bağlantıyı kapattı.";
                    break;
                }

                ChatMessage? message = ChatMessage.FromLine(line);
                if (message != null)
                {
                    MessageReceived?.Invoke(message);
                }
            }
        }
        catch (OperationCanceledException)
        {
            reason = null; // Kullanıcı bağlantıyı kendisi kapattı
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            // Kullanıcı kapattıysa Disconnect() zaten olayı tetiklemiş olur; aksi halde kopma bildirilir.
        }

        RaiseDisconnected(reason);
    }

    /// <summary>Bağlantıyı kapatır ve <see cref="Disconnected"/> olayını yalnızca bir kez tetikler.</summary>
    private void RaiseDisconnected(string? reason)
    {
        if (Interlocked.Exchange(ref _disconnectedRaised, 1) == 1)
        {
            return;
        }

        IsConnected = false;
        try
        {
            _cts?.Cancel();
            _tcp?.Close();
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            // Zaten kapalı
        }

        Disconnected?.Invoke(reason);
    }
}
