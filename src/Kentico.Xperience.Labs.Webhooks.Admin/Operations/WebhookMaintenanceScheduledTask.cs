using CMS.Scheduler;

using Kentico.Xperience.Labs.Webhooks.Admin.Operations;

using Microsoft.Extensions.DependencyInjection;

[assembly: RegisterScheduledTask(WebhookMaintenanceScheduledTask.IDENTIFIER, typeof(WebhookMaintenanceScheduledTask))]

namespace Kentico.Xperience.Labs.Webhooks.Admin.Operations;

/// <summary>
/// "Webhooks (Labs) maintenance" scheduled task (every 5 minutes; the installer creates its configuration):
/// requeues stalled deliveries and purges old call log, change history, deliveries, queue rows, dead letters, and blobs.
/// Does nothing unless <c>AddKenticoLabsWebhooks</c> was called.
/// </summary>
public sealed class WebhookMaintenanceScheduledTask(IServiceProvider services) : IScheduledTask
{
    /// <summary>
    /// Task implementation identifier (Scheduled tasks application).
    /// </summary>
    public const string IDENTIFIER = "Kentico.Xperience.Labs.Webhooks.Maintenance";

    /// <inheritdoc />
    public async Task<ScheduledTaskExecutionResult> Execute(ScheduledTaskConfigurationInfo task, CancellationToken cancellationToken)
    {
        if (services.GetService<WebhookMaintenanceService>() is not { } maintenance)
        {
            return new ScheduledTaskExecutionResult("Webhooks are not registered (AddKenticoLabsWebhooks).");
        }

        var result = await maintenance.RunAsync(cancellationToken);

        // Shown as the task's last result.
        return new ScheduledTaskExecutionResult(result.Summary);
    }
}
