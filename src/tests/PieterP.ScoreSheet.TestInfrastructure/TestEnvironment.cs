using System;
using System.IO;
using PieterP.ScoreSheet.Model.Database;
using PieterP.ScoreSheet.Model.Database.Entities;
using PieterP.ScoreSheet.Model.Database.MatchSystems;
using PieterP.ScoreSheet.ViewModels.Score.MatchSystems;
using PieterP.Shared.Interfaces;
using PieterP.Shared.Services;

namespace PieterP.ScoreSheet.TestInfrastructure
{
    public sealed class TestClock : IClock
    {
        public DateTime Now { get; set; } = new DateTime(2026, 10, 17, 19, 30, 0, DateTimeKind.Local);
        public void Advance(TimeSpan span) => Now = Now.Add(span);
    }

    public sealed class TestTimer : ITimerService
    {
        public event Action<ITimerService>? Tick;
        public TimeSpan? Interval { get; private set; }
        public void Start(TimeSpan interval) => Interval = interval;
        public void Stop() => Interval = null;
        public void Fire()
        {
            if (Interval.HasValue) Tick?.Invoke(this);
        }
    }

    public sealed class TestEnvironment : IDisposable
    {
        private readonly IDisposable scope = ServiceLocator.BeginTestScope();
        private bool disposed;
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "ScoreSheet.Tests", Guid.NewGuid().ToString("N"));
        public TestClock Clock { get; } = new TestClock();
        public TestTimer Timer { get; } = new TestTimer();
        public OfflineConnector Server { get; }
        public DatabaseManager Database { get; private set; }
        public Logger Log { get; }

        public TestEnvironment(bool seedSeason = true, OfflineConnector? server = null)
        {
            Server = server ?? new OfflineConnector();
            try
            {
                Directory.CreateDirectory(Root);
                ServiceLocator.RegisterInstance<IClock>(Clock);
                ServiceLocator.RegisterInstance<ITimerService>(Timer);
                ServiceLocator.RegisterInstance<Connector.IConnector>(Server);
                ServiceLocator.RegisterInstance<Connector.IConnectorFactory>(Server);
                ServiceLocator.RegisterInstance<Model.Interfaces.INetworkAvailabilityService>(Server);
                ServiceLocator.RegisterInstance(new NotificationManager());
                Log = new Logger(Path.Combine(Root, "test.log"), false);
                ServiceLocator.RegisterInstance(Log);
                ServiceLocator.RegisterInstance(new MatchSystemFactory(new MatchSystem[] {
                    new InterclubMenMatchSystem(), new InterclubWomenVeteransMatchSystem(),
                    new SuperMatchSystem(), new Youth2v2MatchSystem(), new FreeTimeMatchSystem(),
                    new BelgianCupMatchSystem(), new FlemishCupMatchSystem(), new AfttCupMatchSystem(),
                    new InterclubMenOldMatchSystem(), new InterclubWomenVeteransOldMatchSystem()
                }));
                Database = OpenProfile("TestClub");
                if (seedSeason)
                    Database.Settings.CurrentSeason.Value = new Season { Id = 27, Name = "2026-2027" };
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public DatabaseManager OpenProfile(string profile)
        {
            if (string.IsNullOrWhiteSpace(profile) || profile.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                profile == "." || profile == "..")
                throw new ArgumentException("Expected a single profile name.", nameof(profile));
            var manager = new DatabaseManager(profile, Root);
            if (!string.Equals(manager.BasePath, Path.GetFullPath(Root), StringComparison.OrdinalIgnoreCase))
                throw new IOException("Refusing to use the application database.");
            ServiceLocator.RegisterInstance(manager);
            Database = manager;
            return manager;
        }

        public void Dispose()
        {
            if (disposed) return;
            scope.Dispose();
            disposed = true;
            if (Directory.Exists(Root)) Directory.Delete(Root, true);
        }
    }
}
