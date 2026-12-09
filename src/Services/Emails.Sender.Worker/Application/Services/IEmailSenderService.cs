namespace Emails.Sender.Worker.Application.Services;

public interface IEmailSenderService
{
    /// Открывает SMTP-сессию. Одна сессия = один батч писем
    /// (переиспользуем TCP+TLS, но шлём последовательно — SMTP не мультиплексируется).
    Task<IEmailSendSession> OpenSessionAsync(CancellationToken ct);
}

public interface IEmailSendSession : IAsyncDisposable
{
    Task SendAsync(string recipient, string body, CancellationToken ct);
}