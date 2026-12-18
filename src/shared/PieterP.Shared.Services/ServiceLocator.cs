using System;
using System.Threading;
using Unity;
using Unity.Injection;
using Unity.Lifetime;

namespace PieterP.Shared.Services {
    public static class ServiceLocator {
        private static readonly IUnityContainer _root = new UnityContainer();
        private static readonly AsyncLocal<TestScope?> _testScope = new AsyncLocal<TestScope?>();

        private static IUnityContainer CurrentContainer => _testScope.Value?.Container ?? _root;

        public static bool IsTestMode => _testScope.Value != null;

        /// <summary>
        /// Starts with an empty container for the current execution context.
        /// Await all work using the scope before disposing it in reverse nesting order.
        /// </summary>
        public static IDisposable BeginTestScope() {
            var scope = new TestScope(_testScope.Value);
            _testScope.Value = scope;
            return scope;
        }

        public static bool IsRegistered<T>() {
            return CurrentContainer.IsRegistered<T>();
        }

        public static TProxyType Resolve<TProxyType>() {
            return CurrentContainer.Resolve<TProxyType>();
        }

        public static IUnityContainer RegisterType<TFrom, TTo>(params InjectionMember[] injectionMembers) where TTo : TFrom {
            return CurrentContainer.RegisterType<TFrom, TTo>(injectionMembers);
        }

        public static IUnityContainer RegisterType<TFrom, TTo>(ITypeLifetimeManager lifetimeManager, params InjectionMember[] injectionMembers) where TTo : TFrom {
            return CurrentContainer.RegisterType<TFrom, TTo>(lifetimeManager, injectionMembers);
        }

        public static IUnityContainer RegisterInstance<TInterface>(TInterface instance) {
            return CurrentContainer.RegisterInstance<TInterface>(instance);
        }

        public static IUnityContainer RegisterInstance<TInterface>(TInterface instance, IInstanceLifetimeManager lifetimeManager) {
            return CurrentContainer.RegisterInstance<TInterface>(instance, lifetimeManager);
        }

        private sealed class TestScope : IDisposable {
            private readonly TestScope? _previous;
            private IUnityContainer? _container = new UnityContainer();

            public TestScope(TestScope? previous) {
                _previous = previous;
            }

            // Work that outlives its scope must never fall back to application services.
            public IUnityContainer Container => Volatile.Read(ref _container)
                ?? throw new ObjectDisposedException(nameof(TestScope));

            public void Dispose() {
                if (_testScope.Value != this) {
                    if (Volatile.Read(ref _container) == null)
                        return;
                    throw new InvalidOperationException("Test scopes must be disposed in reverse order.");
                }

                _testScope.Value = _previous;
                Interlocked.Exchange(ref _container, null)?.Dispose();
            }
        }
    }
}
