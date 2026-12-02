using Microsoft.Extensions.DependencyInjection;
using MindAttic.Vault.Credentials;
using MindAttic.Vault.Desktop.Profiles;
using MindAttic.Vault.Desktop.Services;
using MindAttic.Vault.Desktop.ViewModels;

namespace MindAttic.Vault.Desktop;

/// <summary>
/// The app's composition root (Microsoft.Extensions.DependencyInjection, no Generic Host). Every view model takes its
/// services through its constructor, so tests build the same graph with fakes.
/// </summary>
public static class DesktopServices
{
    /// <summary>Registers everything the window needs.</summary>
    public static IServiceCollection AddVaultDesktop(this IServiceCollection services)
    {
        services.AddSingleton<IUiDispatcher, WpfUiDispatcher>();
        services.AddSingleton<IDialogs, WpfDialogs>();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(_ => KeyHealthStore.ForLocalRoot());
        services.AddSingleton<IAuditLog>(_ => new SqliteAuditLog());
        services.AddSingleton<DesktopContext>();
        services.AddSingleton<IManifestCatalog>(_ => new FileManifestCatalog());
        // Key tests: outbound HTTPS to the provider only.
        services.AddSingleton<IKeyTester>(_ => new KeyProbe(firstKey: id =>
            NamedKeyStore.ForRoamingRoot().GetKeys(id).FirstOrDefault(k => !k.Disabled)?.Value));
        services.AddSingleton<KeyOperations>();
        services.AddSingleton(GetStartedSources.Default);
        services.AddSingleton(_ => new DesktopStateKeeper());
        services.AddSingleton(_ => FolderAccessCheck.ForCurrentUser());

        // Profiles: every IProfile registered here appears in the picker; Desktop is the default and, today, the
        // only one. A future platform adds its own IProfile (and optional ProfileSetup) registration here.
        services.AddSingleton<IProfile>(_ => new DesktopProfile());

        services.AddSingleton<MainViewModel>();
        return services;
    }

    /// <summary>The app's service provider.</summary>
    public static ServiceProvider Build() =>
        new ServiceCollection().AddVaultDesktop().BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });
}
