namespace ChatApp.Core;

/// <summary>
/// Bağlantı, gönderme veya sunucu başlatma hatalarını kullanıcıya anlaşılır
/// bir mesajla iletmek için kullanılır (uygulama çökmez, arayüz mesajı gösterir).
/// </summary>
public class ChatException : Exception
{
    public ChatException(string message) : base(message)
    {
    }

    public ChatException(string message, Exception inner) : base(message, inner)
    {
    }
}
