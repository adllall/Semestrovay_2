using System.Diagnostics.CodeAnalysis;
using System.Net.Mail;

namespace Kotiki.Protocol;

public static class PlayerEmail
{
    public const string Example = "game@gmail.com";
    public const string InvalidMessage = "Введите полный адрес почты, например " + Example;

    public static bool IsValid([NotNullWhen(true)] string? email)
    {
        if (string.IsNullOrWhiteSpace(email) || email.Length > 120 ||
            !MailAddress.TryCreate(email, out var address) ||
            !string.Equals(email, address.Address, StringComparison.OrdinalIgnoreCase))
            return false;

        var host = address.Host;
        return host.IndexOf('.') > 0 && !host.EndsWith('.') &&
            Uri.CheckHostName(host) == UriHostNameType.Dns;
    }
}
