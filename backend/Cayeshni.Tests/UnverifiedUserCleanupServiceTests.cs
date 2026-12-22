using Cayeshni.Infrastructure.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Cayeshni.Tests;

public class UnverifiedUserCleanupServiceTests
{
    [Fact]
    public async Task FailedCleanup_IsLogged_AndTheJobKeepsRunning()
    {
        // Without a database registered, every run fails.
        using var services = new ServiceCollection().BuildServiceProvider();
        var logger = new WaitForError();
        using var job = new UnverifiedUserCleanupService(services, logger);

        await job.StartAsync(CancellationToken.None);
        var first = await Task.WhenAny(logger.Logged, job.ExecuteTask!);

        Assert.Same(logger.Logged, first);
        Assert.False(job.ExecuteTask!.IsCompleted);

        await job.StopAsync(CancellationToken.None);
    }

    private sealed class WaitForError : ILogger<UnverifiedUserCleanupService>
    {
        private readonly TaskCompletionSource _logged = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Logged => _logged.Task;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Error)
                _logged.TrySetResult();
        }
    }
}
