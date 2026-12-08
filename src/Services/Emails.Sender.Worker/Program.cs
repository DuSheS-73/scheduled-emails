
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

builder.Services.AddDbContext<EmailSenderDbContext>(o =>
    o.UseNpgsql(builder.Configuration.GetConnectionString("Postgres"),
        n => n.EnableRetryOnFailure(3)));

builder.Services.Configure<SmtpOptions>(builder.Configuration.GetSection("Smtp"));
builder.Services.Configure<WorkerOptions>(builder.Configuration.GetSection("Worker"));
builder.Services.Configure<RetryPolicyOptions>(builder.Configuration.GetSection("RetryPolicy"));

builder.Services.AddScoped<IEmailMessageRepository, EmailMessageRepository>();
builder.Services.AddSingleton<IEmailSenderService, SmtpEmailSenderService>();

builder.Services.AddSingleton<RetryPolicy>();

builder.Services.AddHostedService<EmailDispatcher>();

var host = builder.Build();
await host.RunAsync();