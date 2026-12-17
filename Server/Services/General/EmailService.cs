using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using SharpPress.Models;

namespace SharpPress.Services;

public class EmailService : IEmailService
{
    public static readonly string[] SecurityModes = { "starttls", "ssl", "none" };

    private readonly Func<ServerConfig> _config;
    private readonly object _lock = new object();
    private Func<string, string, string, bool, Task> _emailSendAction;

    public Func<string, string, string, bool, Task> EmailSendAction
    {
        get
        {
            lock (_lock) return _emailSendAction;
        }
    }

    public EmailService(ServerConfig config) : this(() => config)
    {
    }

    public EmailService(Func<ServerConfig> config)
    {
        _config = config;
        _emailSendAction = SendAction;
    }

    public void ReplaceEmailSendAction(Func<string, string, string, bool, Task> action)
    {
        if (action == null) throw new ArgumentNullException(nameof(action));
        lock (_lock)
        {
            _emailSendAction = action;
        }
    }

    public async Task SendAsync(string to, string subject, string body, bool isHtml = false)
    {
        Func<string, string, string, bool, Task> action;
        lock (_lock)
        {
            action = _emailSendAction;
        }
        await action(to, subject, body, isHtml);
    }

    public static string Security(ServerConfig config)
    {
        var mode = (config.email_security ?? "").Trim().ToLowerInvariant();
        if (SecurityModes.Contains(mode))
            return mode;
        return config.email_useSsl ? "starttls" : "none";
    }

    public static SecureSocketOptions SocketOptions(string security) => security switch
    {
        "ssl" => SecureSocketOptions.SslOnConnect,
        "starttls" => SecureSocketOptions.StartTls,
        _ => SecureSocketOptions.None
    };

    public static bool IsConfigured(ServerConfig config)
        => !string.IsNullOrWhiteSpace(config.email_host)
           && !string.IsNullOrWhiteSpace(Sender(config))
           && !string.Equals(config.email_username, "your-smtp-email-username", StringComparison.Ordinal);

    public static string Sender(ServerConfig config)
        => string.IsNullOrWhiteSpace(config.email_from) ? (config.email_username ?? "").Trim() : config.email_from.Trim();

    public static MimeMessage BuildMessage(ServerConfig config, string to, string subject, string body, bool isHtml)
    {
        var message = new MimeMessage();
        var from = MailboxAddress.Parse(Sender(config));
        if (!string.IsNullOrWhiteSpace(config.email_fromName))
            from.Name = config.email_fromName.Trim();
        message.From.Add(from);
        message.To.Add(MailboxAddress.Parse(to));
        message.Subject = subject;

        var builder = new BodyBuilder();
        if (isHtml)
            builder.HtmlBody = body;
        else
            builder.TextBody = body;

        message.Body = builder.ToMessageBody();
        return message;
    }

    private async Task SendAction(string to, string subject, string body, bool isHtml = false)
    {
        var config = _config();
        if (!IsConfigured(config))
            throw new InvalidOperationException("Email is not set up.");

        using var message = BuildMessage(config, to, subject, body, isHtml);
        using var client = new SmtpClient { Timeout = 20000 };
        await client.ConnectAsync(config.email_host.Trim(), config.email_port, SocketOptions(Security(config)));
        if (!string.IsNullOrEmpty(config.email_username))
            await client.AuthenticateAsync(config.email_username, config.email_password ?? "");
        await client.SendAsync(message);
        await client.DisconnectAsync(true);
    }
}
