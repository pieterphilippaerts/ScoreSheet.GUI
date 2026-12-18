using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PieterP.ScoreSheet.TestInfrastructure;
using PieterP.Shared.Services;

namespace PieterP.ScoreSheet.Shared.Tests
{
    [TestClass]
    public class ServiceScopeTests
    {
        [TestMethod]
        public void DispatcherCallbacksWithoutAnAsyncScopeUseTheHostServicesOnlyDuringTheLoop()
        {
            // Simulate UI Automation calling back on the same thread with an
            // execution context that predates the host's test registrations.
            var callbackContext = ExecutionContext.Capture();
            var afterLoop = ExecutionContext.Capture();
            using var env = new TestEnvironment();
            Assert.Throws<OperationCanceledException>(() => ServiceLocator.RunWithTestScopeOnCurrentThread(() =>
            {
                ExecutionContext.Run(callbackContext, _ =>
                {
                    Assert.IsTrue(ServiceLocator.IsTestMode);
                    Assert.AreSame(env.Log, ServiceLocator.Resolve<Logger>());
                    Assert.AreSame(env.Database, Model.Database.DatabaseManager.Current);
                    Assert.AreSame(env.Server, ServiceLocator.Resolve<Connector.IConnectorFactory>());
                    Assert.AreEqual(env.Clock.Now, ServiceLocator.Now);
                    using (ServiceLocator.BeginTestScope())
                        Assert.IsFalse(ServiceLocator.IsRegistered<IClock>());
                    Assert.AreSame(env.Clock, ServiceLocator.Resolve<IClock>());
                }, null);
                throw new OperationCanceledException();
            }));
            ExecutionContext.Run(afterLoop, _ => Assert.IsFalse(ServiceLocator.IsTestMode), null);
            Assert.AreSame(env.Clock, ServiceLocator.Resolve<IClock>());
        }

        [TestMethod]
        public void NestedScopesDoNotInheritAndRestoreTheirOuterClock()
        {
            using var env = new TestEnvironment();
            var initial = env.Clock.Now;
            using (ServiceLocator.BeginTestScope())
            {
                Assert.IsTrue(ServiceLocator.IsTestMode);
                Assert.IsFalse(ServiceLocator.IsRegistered<IClock>());
                var clock = new TestClock { Now = initial.AddDays(1) };
                ServiceLocator.RegisterInstance<IClock>(clock);
                Assert.AreEqual(clock.Now, ServiceLocator.Now);
                Assert.AreEqual(clock.Now.Date, ServiceLocator.Today);
            }
            Assert.AreSame(env.Clock, ServiceLocator.Resolve<IClock>());
            Assert.AreEqual(initial, ServiceLocator.Now);
        }

        [TestMethod]
        public void MissingClockUsesLocalSystemTime()
        {
            using var scope = ServiceLocator.BeginTestScope();
            var before = DateTime.Now;
            var value = ServiceLocator.Now;
            Assert.AreEqual(DateTimeKind.Local, value.Kind);
            Assert.IsTrue(value >= before && value <= DateTime.Now);
        }

        [TestMethod]
        public void OutOfOrderDisposalCannotDisconnectTheInnerScope()
        {
            using var outer = ServiceLocator.BeginTestScope();
            using var inner = ServiceLocator.BeginTestScope();
            var clock = new TestClock();
            ServiceLocator.RegisterInstance<IClock>(clock);
            Assert.Throws<InvalidOperationException>(outer.Dispose);
            Assert.AreSame(clock, ServiceLocator.Resolve<IClock>());
        }

        [TestMethod]
        public void CapturedWorkCannotFallBackToAnotherDatabaseAfterDisposal()
        {
            using var env = new TestEnvironment();
            ExecutionContext captured;
            using (ServiceLocator.BeginTestScope())
                captured = ExecutionContext.Capture();
            ExecutionContext.Run(captured, _ =>
                Assert.Throws<ObjectDisposedException>(() => ServiceLocator.Resolve<IClock>()), null);
            Assert.AreSame(env.Clock, ServiceLocator.Resolve<IClock>());
        }

        [TestMethod]
        public async Task OverlappingAsyncScopesDoNotShareServices()
        {
            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            async Task Check(int day)
            {
                using var scope = ServiceLocator.BeginTestScope();
                var clock = new TestClock { Now = new DateTime(2026, 9, day) };
                ServiceLocator.RegisterInstance<IClock>(clock);
                await gate.Task;
                Assert.AreSame(clock, ServiceLocator.Resolve<IClock>());
                Assert.AreEqual(day, ServiceLocator.Today.Day);
            }

            var first = Check(5);
            var second = Check(12);
            gate.SetResult(true);
            await Task.WhenAll(first, second);
        }
    }
}
