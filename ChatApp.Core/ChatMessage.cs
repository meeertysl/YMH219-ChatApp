using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ChatApp.Core;

public enum MessageType
{
    /// <summary>İstemcinin sunucuya ilk gönderdiği katılma isteği (Sender = kullanıcı adı).</summary>
    Join,

    /// <summary>Herkese giden sohbet mesajı.</summary>
    Chat,

    /// <summary>Tek bir kullanıcıya giden özel mesaj.</summary>
    Private,

    /// <summary>Sunucudan gelen bilgi (katıldı, ayrıldı vb.).</summary>
    System,

    /// <summary>Çevrimiçi kullanıcıların güncel listesi (Users alanı).</summary>
    UserList,

    /// <summary>Sunucudan gelen hata (ör. kullanıcı adı alınmış).</summary>
    Error
}

/// <summary>
/// İstemci ile sunucu arasında satır satır (JSON) taşınan mesaj.
/// </summary>
public class ChatMessage
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false, // Her mesaj tek satır olmalı; satır sonu mesaj sınırıdır
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    public MessageType Type { get; set; }
    public string Sender { get; set; } = string.Empty;
    public string? Recipient { get; set; }
    public string Text { get; set; } = string.Empty;
    public DateTime Time { get; set; } = DateTime.Now;
    public List<string>? Users { get; set; }

    /// <summary>Mesajı ağa yazılacak tek satırlık metne çevirir.</summary>
    public string ToLine() => JsonSerializer.Serialize(this, JsonOptions);

    /// <summary>Gelen satırı mesaja çevirir; geçersizse null döner.</summary>
    public static ChatMessage? FromLine(string line)
    {
        try
        {
            return JsonSerializer.Deserialize<ChatMessage>(line, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static ChatMessage System(string text) => new() { Type = MessageType.System, Sender = "Sunucu", Text = text };

    public static ChatMessage Error(string text) => new() { Type = MessageType.Error, Sender = "Sunucu", Text = text };
}
