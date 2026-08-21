using System.Windows.Threading;
using AppLock.App.Services;
using AppLock.Core.Abstractions;
using AppLock.Core.Configuration;
using AppLock.Core.Diagnostics;
using AppLock.Core.Hosting;
using AppLock.Core.Locking;
using AppLock.Core.Processes;
using AppLock.Core.Security;
using AppLock.Core.SystemIntegration;
using AppLock.Core.Windowing;

namespace AppLock.App;

/// <summary>
/// The one place where the object graph is composed. Every dependency is an interface, so any
/// module can be swapped (or faked in tests) without touching the rest.
/// </summary>
public static class Bootstrapper
{
    public static ServiceContainer Build(Dispatcher dispatcher)
    {
        AppPaths.EnsureDirectories();

        var container = new ServiceContainer();

        // --- diagnostics -----------------------------------------------------
        container.AddSingleton<ILogger>(_ => new FileLogger());
        container.AddSingleton<IAuditLog>(sp => new AuditLog(sp.GetRequired<ILogger>()));

        // --- storage & configuration ----------------------------------------
        container.AddSingleton<ISecretProtector>(_ => new DpapiProtector());
        container.AddSingleton<IStateStore>(sp => new StateStore(
            sp.GetRequired<ISecretProtector>(), sp.GetRequired<ILogger>()));
        container.AddSingleton<IConfigurationService>(sp => new ConfigurationService(
            sp.GetRequired<IStateStore>(), sp.GetRequired<ILogger>()));

        // --- security --------------------------------------------------------
        container.AddSingleton<IPinService>(sp => new PinService(
            sp.GetRequired<IConfigurationService>(), sp.GetRequired<IAuditLog>()));

        // --- windowing -------------------------------------------------------
        container.AddSingleton<IWindowEnumerator>(_ => new WindowEnumerator());
        container.AddSingleton<IWindowConcealer>(sp => new WindowConcealer(
            sp.GetRequired<ILogger>(), sp.GetRequired<IAuditLog>()));
        container.AddSingleton<IWindowTracker>(sp => new WindowTracker(sp.GetRequired<ILogger>()));

        // --- processes -------------------------------------------------------
        container.AddSingleton<IProcessMonitor>(sp => new ProcessMonitor(
            sp.GetRequired<ILogger>(), sp.GetRequired<IConfigurationService>()));
        container.AddSingleton<IIconService>(sp => new IconService(
            sp.GetRequired<ILogger>(), sp.GetRequired<IStateStore>()));
        container.AddSingleton<IAppInventoryService>(sp => new AppInventoryService(
            sp.GetRequired<ILogger>(), sp.GetRequired<IWindowEnumerator>(),
            sp.GetRequired<IProcessMonitor>()));

        // --- orchestration ---------------------------------------------------
        container.AddSingleton<ILockManager>(sp => new LockManager(
            sp.GetRequired<IConfigurationService>(),
            sp.GetRequired<IProcessMonitor>(),
            sp.GetRequired<IWindowEnumerator>(),
            sp.GetRequired<IWindowConcealer>(),
            sp.GetRequired<IWindowTracker>(),
            sp.GetRequired<ILogger>(),
            sp.GetRequired<IAuditLog>(),
            sp.GetRequired<IAppLauncher>()));

        // --- system integration ----------------------------------------------
        container.AddSingleton<IAppLauncher>(sp => new ShellAppLauncher(sp.GetRequired<ILogger>()));
        container.AddSingleton<IStartupManager>(sp => new StartupManager(sp.GetRequired<ILogger>()));
        container.AddSingleton<IIdleMonitor>(sp => new IdleMonitor(sp.GetRequired<ILogger>()));
        container.AddSingleton<ISessionMonitor>(sp => new SessionMonitor(sp.GetRequired<ILogger>()));
        container.AddSingleton<Guardian>(sp => new Guardian(sp.GetRequired<ILogger>()));

        // --- UI services -------------------------------------------------------
        container.AddSingleton<IUiDispatcher>(_ => new WpfUiDispatcher(dispatcher));
        container.AddSingleton<IconImageCache>(sp => new IconImageCache(sp.GetRequired<IIconService>()));

        return container;
    }
}

internal static class ServiceProviderExtensions
{
    public static T GetRequired<T>(this System.IServiceProvider provider) where T : class =>
        provider.GetService(typeof(T)) as T
        ?? throw new System.InvalidOperationException($"Service '{typeof(T).Name}' is not registered.");
}
