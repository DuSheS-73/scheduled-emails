using Infrastructure.Persistence.PostgreSql;
using Microsoft.EntityFrameworkCore;

namespace Emails.Sender.Worker.Infrastructure.Persistence;

public sealed class EmailSenderDbContext(DbContextOptions<EmailSenderDbContext> options) : PostgreSqlDbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(EmailSenderDbContext).Assembly);
    }
}
