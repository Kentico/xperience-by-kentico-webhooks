using Kentico.Xperience.Labs.Webhooks.Admin.Logging;

using Microsoft.Extensions.Logging;

namespace Kentico.Xperience.Labs.Webhooks.Tests.Logging;

public class WebhooksEventLoggerTests
{
    [Test]
    public void Category_Is_The_Event_Log_Source_And_Event_Id_Name_Is_The_Event_Code()
    {
        var factory = new CapturingLoggerFactory();
        var logger = new WebhooksEventLogger(factory);

        logger.LogInformation("INFO_CODE", "Information.");
        logger.LogWarning("WARN_CODE", "Warning.");
        logger.LogError("ERROR_CODE", "Error.");

        Assert.Multiple(() =>
        {
            Assert.That(factory.Categories, Is.EqualTo(new[] { WebhooksEventLogger.SOURCE }));
            Assert.That(factory.Entries.Select(e => (e.Level, e.EventId.Name, e.Message)), Is.EqualTo(new[]
            {
                (LogLevel.Information, "INFO_CODE", "Information."),
                (LogLevel.Warning, "WARN_CODE", "Warning."),
                (LogLevel.Error, "ERROR_CODE", "Error."),
            }));
        });
    }

    [Test]
    public void Exceptions_Are_Errors_With_The_Exception_And_Messages_Are_Not_Templates()
    {
        var factory = new CapturingLoggerFactory();
        var exception = new InvalidOperationException("boom");

        new WebhooksEventLogger(factory).LogException("FAILED", exception, "Body {\"a\":1} of {webhook} failed.");
        new WebhooksEventLogger(factory).LogException("FAILED", exception);

        Assert.Multiple(() =>
        {
            Assert.That(factory.Entries[0].Level, Is.EqualTo(LogLevel.Error));
            Assert.That(factory.Entries[0].EventId.Name, Is.EqualTo("FAILED"));
            Assert.That(factory.Entries[0].Exception, Is.SameAs(exception));
            Assert.That(factory.Entries[0].Message, Is.EqualTo("Body {\"a\":1} of {webhook} failed."));
            Assert.That(factory.Entries[1].Message, Is.Empty);
        });
    }

    private sealed record Entry(LogLevel Level, EventId EventId, string Message, Exception? Exception);

    private sealed class CapturingLoggerFactory : ILoggerFactory
    {
        public List<string> Categories { get; } = [];

        public List<Entry> Entries { get; } = [];

        public void AddProvider(ILoggerProvider provider)
        {
            // Not used.
        }

        public ILogger CreateLogger(string categoryName)
        {
            Categories.Add(categoryName);
            return new CapturingLogger(Entries);
        }

        public void Dispose()
        {
            // Nothing to release.
        }
    }

    private sealed class CapturingLogger(List<Entry> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            entries.Add(new Entry(logLevel, eventId, formatter(state, exception), exception));
    }
}
