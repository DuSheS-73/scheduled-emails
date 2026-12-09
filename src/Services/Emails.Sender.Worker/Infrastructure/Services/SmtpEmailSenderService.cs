using Emails.Sender.Worker.Application.Services;
using Emails.Sender.Worker.Configuration;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Emails.Sender.Worker.Infrastructure.Services;

public sealed class SmtpEmailSenderService(IOptions<SmtpOptions> opts) : IEmailSenderService
{
    private readonly SmtpOptions _o = opts.Value;

    public async Task<IEmailSendSession> OpenSessionAsync(CancellationToken ct)
    {
        var client = new SmtpClient { Timeout = _o.TimeoutSeconds * 1000 };
        await client.ConnectAsync(
            _o.Host, _o.Port,
            _o.UseStartTls ? SecureSocketOptions.StartTls : SecureSocketOptions.None,
            ct);

        if (!string.IsNullOrEmpty(_o.Username))
            await client.AuthenticateAsync(_o.Username, _o.Password, ct);

        return new SmtpEmailSendSession(client, _o);
    }

    private sealed class SmtpEmailSendSession(SmtpClient client, SmtpOptions o) : IEmailSendSession
    {
        public async Task SendAsync(string recipient, string body, CancellationToken ct)
        {
            var msg = new MimeMessage();
            msg.From.Add(new MailboxAddress(o.FromName, o.FromAddress));
            msg.To.Add(MailboxAddress.Parse(recipient));
            msg.Subject = o.DefaultSubject;
            msg.Body = new TextPart("plain") { Text = body };
            await client.SendAsync(msg, ct);
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (client.IsConnected) await client.DisconnectAsync(true);
            }
            finally { client.Dispose(); }
        }
    }
}
