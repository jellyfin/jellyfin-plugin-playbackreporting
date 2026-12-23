using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Jellyfin.Plugin.PlaybackReporting.Data;
using MediaBrowser.Controller;
using MediaBrowser.Model.IO;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace Jellyfin.Plugin.PlaybackReporting.Tests;

public sealed class RepositoryLoggingTests
{
    static RepositoryLoggingTests() => SQLitePCL.Batteries_V2.Init();

    [Fact]
    public void JournalModeIsLoggedOncePerDatabase()
    {
        var dir = Directory.CreateTempSubdirectory("reporting-log-");
        try
        {
            var paths = Substitute.For<IServerApplicationPaths>();
            paths.DataPath.Returns(dir.FullName);
            var logger = new ListLogger();
            for (var i = 0; i < 2; i++)
            {
                using var repository = new ActivityRepository(logger, paths, Substitute.For<IFileSystem>());
                repository.Initialize();
                repository.GetUserList();
            }

            Assert.Single(logger.Messages, line => line.Contains("Default journal_mode", StringComparison.Ordinal));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    private sealed class ListLogger : ILogger<ActivityRepository>
    {
        public List<string> Messages { get; } = [];

        public IDisposable BeginScope<TState>(TState state) where TState : notnull => null!;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Messages.Add(formatter(state, exception));
    }
}
