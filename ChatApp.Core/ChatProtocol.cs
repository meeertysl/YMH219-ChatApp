namespace ChatApp.Core;

/// <summary>Sunucu ve istemcinin ortak kullandığı kurallar.</summary>
public static class ChatProtocol
{
    public const int DefaultPort = 5000;
    public const int MaxUserNameLength = 20;
    public const int MaxMessageLength = 2000;

    /// <summary>Tek bir satırın en fazla uzunluğu; bundan uzun satır gönderen istemci atılır.</summary>
    public const int MaxLineLength = 8192;

    /// <summary>Kullanıcı adı geçerliyse null, değilse kullanıcıya gösterilecek hata mesajını döner.</summary>
    public static string? ValidateUserName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Kullanıcı adı boş olamaz.";
        }

        if (name.Length > MaxUserNameLength)
        {
            return $"Kullanıcı adı en fazla {MaxUserNameLength} karakter olabilir.";
        }

        if (name.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            return "Kullanıcı adı boşluk içeremez.";
        }

        return null;
    }

    /// <summary>
    /// "/w kullanıcı mesaj" biçimindeki girdiyi özel mesaj olarak ayrıştırır.
    /// Girdi özel mesaj komutu değilse false döner.
    /// </summary>
    public static bool TryParsePrivate(string input, out string recipient, out string text)
    {
        recipient = string.Empty;
        text = string.Empty;

        if (!input.StartsWith("/w ", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string rest = input[3..].Trim();
        int space = rest.IndexOf(' ');
        if (space <= 0)
        {
            return false;
        }

        recipient = rest[..space];
        text = rest[(space + 1)..].Trim();
        return text.Length > 0;
    }
}
