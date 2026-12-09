
using Emails.Sender.Worker;
using Emails.Sender.Worker.Application.Policies;
using Emails.Sender.Worker.Application.Services;
using Emails.Sender.Worker.Configuration;
using Emails.Sender.Worker.Domain.Repositories;
using Emails.Sender.Worker.Infrastructure.Persistence;
using Emails.Sender.Worker.Infrastructure.Repositories;
using Emails.Sender.Worker.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddSingleton(TimeProvider.System);

var cs = builder.Configuration.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("ConnectionStrings: Postgres is missing");

builder.Services.AddDbContext<EmailSenderDbContext>(o => o.UseNpgsql(cs, n => n.EnableRetryOnFailure(3)));

builder.Services.AddOptions<WorkerOptions>()
    .Bind(builder.Configuration.GetSection("Worker"))
    .Validate(o => o.BatchSize is > 0 and <= 1000, "WorkerOptions: BatchSize must be 1..1000")
    .Validate(o => o.PollIntervalSeconds > 0, "WorkerOptions: PollIntervalSeconds must be > 0")
    .Validate(o => o.MaxBatchesPerCycle > 0, "WorkerOptions: MaxBatchesPerCycle must be > 0")
    .Validate(o => o.LeaseDurationMinutes > 0, "WorkerOptions: LeaseDurationMinutes must be > 0")
    .ValidateOnStart();

builder.Services.AddOptions<SmtpOptions>()
    .Bind(builder.Configuration.GetSection("Smtp"))
    .Validate(o => !string.IsNullOrWhiteSpace(o.Host), "SmtpOptions: Host required")
    .Validate(o => o.TimeoutSeconds > 0, "SmtpOptions: TimeoutSeconds must be > 0")
    .ValidateOnStart();

builder.Services.AddOptions<RetryPolicyOptions>()
    .Bind(builder.Configuration.GetSection("RetryPolicy"))
    .Validate(o => o.MaxAttempts > 0, "RetryPolicyOptions: MaxAttempts must be > 0")
    .ValidateOnStart();

builder.Services.AddScoped<IEmailMessageRepository, EmailMessageRepository>();
builder.Services.AddSingleton<IEmailSenderService, SmtpEmailSenderService>();

builder.Services.AddSingleton<RetryPolicy>();

builder.Services.AddHostedService<EmailDispatcher>();

var host = builder.Build();
await host.RunAsync();