using System.Collections.ObjectModel;
using MindAttic.Components.Wpf.Mvvm;
using MindAttic.Vault.Configuration;
using MindAttic.Vault.Desktop.Profiles;
using MindAttic.Vault.Desktop.Services;
using MindAttic.Vault.Launch;
using MindAttic.Vault.Settings;
using MindAttic.Vault.Settings.Manifest;

namespace MindAttic.Vault.Desktop.ViewModels;

/// <summary>
/// The window: the global Profile picker and the tabs (Global, then one per app manifest, kept in sync with the
/// manifests on disk). Switching Profile reloads every tab from the new backend, after asking when there are edits.
/// </summary>
public sealed class MainViewModel : ObservableObject
{
    private readonly IManifestCatalog catalog;
    private readonly DesktopContext context;
    private readonly KeyOperations operations;
    private IProfile? profile;
    private ProfileReadiness readiness = ProfileReadiness.Ready;
    private TabViewModel? selectedTab;
    private string statusText = "";
    private string? profileNotice;
    private bool started;
    private readonly Dictionary<string, ProfileSetupTabViewModel> setups = new(StringComparer.OrdinalIgnoreCase);
    private string? loadedProfileName;
    private readonly DesktopStateKeeper? state;
    private readonly FolderAccessCheck? folderAccess;
    private IReadOnlyList<AclProblem> folderProblems = Array.Empty<AclProblem>();

    public MainViewModel(IEnumerable<IProfile> profiles, IManifestCatalog catalog, DesktopContext context, KeyOperations operations,
        IEnumerable<ProfileSetup>? profileSetups = null, GetStartedSources? getStartedSources = null, DesktopStateKeeper? state = null,
        FolderAccessCheck? folderAccess = null)
    {
        this.catalog = catalog;
        this.folderAccess = folderAccess;
        FixFolderAccessCommand = new AsyncRelayCommand(FixFolderAccessAsync, () => HasFolderAccessWarning);
        this.state = state;
        this.context = context;
        this.operations = operations;
        foreach (var p in profiles.GroupBy(p => p.Id, StringComparer.OrdinalIgnoreCase).Select(g => g.First())) Profiles.Add(p);
        foreach (var setup in profileSetups ?? Array.Empty<ProfileSetup>())
        {
            if (setups.ContainsKey(setup.ProfileId)) continue;
            setups[setup.ProfileId] = new ProfileSetupTabViewModel(setup);
            // Signing in or picking an environment on the setup screen: recheck the Profile and reload when it changed.
            setup.ViewModel.PropertyChanged += (_, _) =>
            {
                if (string.Equals(profile?.Id, setup.ProfileId, StringComparison.OrdinalIgnoreCase))
                    context.Ui.Post(() => _ = RecheckProfileAsync());
            };
        }
        Keys = new KeysViewModel(context, operations) { Manifests = () => AppTabs.Select(t => t.Manifest).ToList() };
        if (state is not null)
        {
            foreach (var group in state.State.CollapsedGroups) Keys.CollapsedGroups.Add(group);
            Keys.CollapsedGroupsChanged += (_, _) => state.Update(s => s.CollapsedGroups = Keys.CollapsedGroups.Order(StringComparer.OrdinalIgnoreCase).ToList());
        }
        KeysCredits = new KeysCreditsViewModel(context, operations);
        Credentials = new CredentialsViewModel(context);
        GetStarted = new GetStartedViewModel(context, operations, getStartedSources) { Manifests = () => manifests };
        // A key added, renamed, removed or tested anywhere: every tab that shows keys reloads.
        operations.Changed += (_, _) => context.Ui.Post(() => _ = KeysChangedAsync());
    }

    /// <summary>The Get Started tab (in <see cref="Tabs"/> only while a required provider has no usable key).</summary>
    public GetStartedViewModel GetStarted { get; }

    private IReadOnlyList<SettingsManifest> manifests = Array.Empty<SettingsManifest>();

    /// <summary>The Keys tab.</summary>
    public KeysViewModel Keys { get; }

    /// <summary>The Keys and credits tab: each provider's first key, its health, balance and problem.</summary>
    public KeysCreditsViewModel KeysCredits { get; }

    /// <summary>The Credentials tab: the structured credential groups apps share (M.VALT-T62).</summary>
    public CredentialsViewModel Credentials { get; }

    public string Title => "MindAttic Vault";

    public ObservableCollection<IProfile> Profiles { get; } = new();

    /// <summary>The Profile every tab loads from and saves to. Setting it switches (asking first when there are edits).</summary>
    public IProfile? SelectedProfile
    {
        get => profile;
        set
        {
            if (value is null || ReferenceEquals(value, profile)) return;
            _ = SwitchProfileAsync(value);
        }
    }

    public ObservableCollection<TabViewModel> Tabs { get; } = new();

    public TabViewModel? SelectedTab
    {
        get => selectedTab;
        set
        {
            if (!Set(ref selectedTab, value) || value is null || !started) return;
            // Get Started and a setup tab come and go on their own; remember the tab the user works in.
            if (value is AppSettingsViewModel or KeysViewModel or KeysCreditsViewModel or CredentialsViewModel) state?.Update(s => s.LastTab = value.Id);
        }
    }

    public IEnumerable<AppSettingsViewModel> AppTabs => Tabs.OfType<AppSettingsViewModel>();

    public string StatusText
    {
        get => statusText;
        set => Set(ref statusText, value);
    }

    /// <summary>Why the selected Profile can't load, or null.</summary>
    public string? ProfileNotice
    {
        get => profileNotice;
        private set
        {
            if (Set(ref profileNotice, value)) Raise(nameof(HasProfileNotice));
        }
    }

    public bool HasProfileNotice => !string.IsNullOrEmpty(ProfileNotice);

    /// <summary>Which Vault folders other accounts can read, or null when they're private.</summary>
    public string? FolderAccessWarning => folderProblems.Count == 0
        ? null
        : "Your keys are readable by other accounts on this PC: " + FolderAccessCheck.Describe(folderProblems)
          + ". Fix removes those accounts and keeps only you, SYSTEM and Administrators.";

    public bool HasFolderAccessWarning => folderProblems.Count > 0;

    public System.Windows.Input.ICommand FixFolderAccessCommand { get; }

    /// <summary>The startup check that the folders holding keys aren't readable by other accounts.</summary>
    public async Task CheckFolderAccessAsync()
    {
        if (folderAccess is null) return;
        try
        {
            SetFolderProblems(await Task.Run(folderAccess.Check).ConfigureAwait(true));
            if (folderProblems.Count > 0)
                DesktopLog.For("Access").Warning("Vault folders readable by other accounts: {Folders}", folderProblems.Select(p => p.Folder));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or SystemException)
        {
            DesktopLog.For("Access").Warning("Checking the Vault folders' permissions failed: {Type}", ex.GetType().Name);
        }
    }

    /// <summary>The one-click fix: restricts each flagged folder to the current user, SYSTEM and Administrators.</summary>
    public async Task FixFolderAccessAsync()
    {
        if (folderAccess is null || folderProblems.Count == 0) return;
        var fixing = folderProblems;
        try
        {
            SetFolderProblems(await Task.Run(() => folderAccess.Fix(fixing)).ConfigureAwait(true));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or SystemException)
        {
            DesktopLog.For("Access").Warning("Fixing the Vault folders' permissions failed: {Type}", ex.GetType().Name);
            context.Dialogs.Error($"Couldn't change the folder permissions ({ex.GetType().Name}). Run Vault as the folders' owner and try again.",
                "Folder permissions");
            return;
        }
        if (profile is not null)
            context.Record(profile, "folders", AuditActions.AclFix, fixing.Select(p => p.Folder));
        StatusText = folderProblems.Count == 0 ? "Only you, SYSTEM and Administrators can read the Vault folders now." : "Some folders are still open.";
    }

    private void SetFolderProblems(IReadOnlyList<AclProblem> problems)
    {
        folderProblems = problems;
        Raise(nameof(FolderAccessWarning));
        Raise(nameof(HasFolderAccessWarning));
    }

    /// <summary>
    /// Picks <paramref name="profileId"/> (else the remembered Profile, else Desktop), builds the tabs, reopens the remembered
    /// tab (Get Started wins while a required key is missing) and starts watching manifests.
    /// </summary>
    public async Task InitializeAsync(string? profileId = null)
    {
        profileId ??= state?.State.LastProfile;
        profile = Profiles.FirstOrDefault(p => string.Equals(p.Id, profileId, StringComparison.OrdinalIgnoreCase))
                  ?? Profiles.FirstOrDefault(p => p.Id == DesktopProfile.ProfileId)
                  ?? Profiles.FirstOrDefault();
        Raise(nameof(SelectedProfile));
        await CheckReadinessAsync().ConfigureAwait(true);
        await RefreshAppsAsync().ConfigureAwait(true);
        loadedProfileName = profile?.DisplayName;
        // Get Started comes first while a required key is missing.
        var remembered = Tabs.FirstOrDefault(t => string.Equals(t.Id, state?.State.LastTab, StringComparison.OrdinalIgnoreCase));
        SelectedTab = Tabs.Contains(GetStarted) ? GetStarted
            : profile is not null && !readiness.IsReady && setups.TryGetValue(profile.Id, out var setupTab) ? setupTab
            : remembered ?? SelectedTab ?? Tabs.FirstOrDefault();
        if (!started)
        {
            started = true;
            catalog.Changed += (_, _) => context.Ui.Post(() => _ = RefreshAppsAsync());
            catalog.Start();
        }
    }

    /// <summary>Switches every tab to <paramref name="target"/>. False when the user kept their edits instead.</summary>
    public async Task<bool> SwitchProfileAsync(IProfile target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (ReferenceEquals(target, profile)) return true;
        var dirty = AppTabs.Where(t => t.IsDirty).Select(t => t.Title).Concat(Credentials.IsDirty ? new[] { Credentials.Title } : Array.Empty<string>()).ToList();
        if (dirty.Count > 0 && !context.Dialogs.Confirm(
                $"Discard unsaved changes in {string.Join(", ", dirty)} and switch to {target.DisplayName}?", "Switch Profile"))
        {
            Raise(nameof(SelectedProfile)); // the picker goes back
            return false;
        }

        profile = target;
        Raise(nameof(SelectedProfile));
        state?.Update(s => s.LastProfile = target.Id);
        DesktopLog.For("Profiles").Information("Switched to Profile {Profile}", target.Id);
        await ReloadEverythingAsync().ConfigureAwait(true);
        if (!readiness.IsReady && setups.TryGetValue(target.Id, out var setupTab)) SelectedTab = setupTab;
        StatusText = $"Showing {target.DisplayName}.";
        return true;
    }

    /// <summary>
    /// Re-checks the selected Profile (its setup screen changed: signed in, picked another environment) and reloads every
    /// tab when it became ready, stopped being ready, or now points somewhere else.
    /// </summary>
    public async Task RecheckProfileAsync()
    {
        if (profile is null) return;
        var wasReady = readiness.IsReady;
        await CheckReadinessAsync().ConfigureAwait(true);
        if (wasReady == readiness.IsReady && loadedProfileName == profile.DisplayName) return;
        if (AppTabs.Any(t => t.IsDirty) || Credentials.IsDirty)
        {
            StatusText = $"{profile.DisplayName} changed; Save or Revert your edits, then switch Profile again to reload.";
            return;
        }
        await ReloadEverythingAsync().ConfigureAwait(true);
        Raise(nameof(SelectedProfile));
    }

    private async Task ReloadEverythingAsync()
    {
        await CheckReadinessAsync().ConfigureAwait(true);
        await RefreshAppsAsync().ConfigureAwait(true);
        foreach (var tab in Tabs.ToList()) await LoadTabAsync(tab).ConfigureAwait(true);
        loadedProfileName = profile?.DisplayName;
    }

    /// <summary>Syncs the tab list with the manifests on disk: new apps get a tab, removed apps lose theirs.</summary>
    public async Task RefreshAppsAsync()
    {
        try { manifests = catalog.Discover(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DesktopLog.For("Tabs").Warning("Discovering manifests failed: {Type}", ex.GetType().Name);
            return;
        }

        var global = manifests.FirstOrDefault(m => string.Equals(m.AppId, LampNames.GlobalApp, StringComparison.OrdinalIgnoreCase))
                     ?? SettingsManifestBuilder.Build<MindAtticGlobalSettings>();
        // App tabs read A-Z by their title (the repo name), left to right and wrapping top to bottom, after the fixed tabs and
        // Global (M.VALT-T79); discovery order (folders on disk) meant nothing to the user.
        var apps = manifests.Where(m => !ReferenceEquals(m, global) && !string.Equals(m.AppId, LampNames.GlobalApp, StringComparison.OrdinalIgnoreCase))
            .OrderBy(m => string.IsNullOrWhiteSpace(m.DisplayName) ? m.AppId : m.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(m => m.AppId, StringComparer.OrdinalIgnoreCase);

        // Whether Get Started shows depends on the required providers and their keys: decide before syncing.
        if (profile is not null) await LoadTabAsync(GetStarted).ConfigureAwait(true);

        var created = new List<TabViewModel>();
        var updated = new List<(AppSettingsViewModel Tab, SettingsManifest Manifest)>();
        var desired = FixedTabsBefore().Select(t => (t.Id, Tab: (TabViewModel?)t, Manifest: (SettingsManifest?)null))
            .Concat(new[] { global }.Concat(apps).Select(m => (Id: AppSettingsViewModel.TabIdFor(m.AppId), Tab: (TabViewModel?)null, Manifest: (SettingsManifest?)m)))
            .ToList();

        Tabs.SyncBy(desired, d => d.Id, t => t.Id,
            d =>
            {
                var tab = d.Tab ?? CreateAppTab(d.Manifest!);
                created.Add(tab);
                return tab;
            },
            (tab, d) =>
            {
                if (tab is AppSettingsViewModel app && d.Manifest is not null) updated.Add((app, d.Manifest));
            });

        var appsBefore = appCount;
        appCount = AppTabs.Count();
        if (SelectedTab is not null && !Tabs.Contains(SelectedTab)) SelectedTab = Tabs.FirstOrDefault();
        foreach (var tab in created.Where(t => !ReferenceEquals(t, GetStarted))) await LoadTabAsync(tab).ConfigureAwait(true);
        var changedManifests = 0;
        foreach (var (tab, manifest) in updated)
            if (await tab.UpdateManifestAsync(manifest).ConfigureAwait(true)) changedManifests++;
        // Which apps use which keys changed: the Keys tab's "used by" follows.
        if ((created.Any(t => t is AppSettingsViewModel) || appCount != appsBefore || changedManifests > 0) && !created.Contains(Keys))
            await LoadTabAsync(Keys).ConfigureAwait(true);
    }

    private int appCount;

    /// <summary>After any key change: the Keys tab and every app's "Keys used" reload.</summary>
    public async Task KeysChangedAsync()
    {
        if (profile is null || !readiness.IsReady) return;
        await LoadTabAsync(Keys).ConfigureAwait(true);
        await LoadTabAsync(KeysCredits).ConfigureAwait(true);
        foreach (var tab in AppTabs.ToList()) await tab.ReloadKeysAsync().ConfigureAwait(true);
        // A broker key changed on the Keys tab lives in the Brokers group too; unsaved edits there are kept.
        if (!Credentials.IsDirty) await LoadTabAsync(Credentials).ConfigureAwait(true);
        // Get Started appears or goes away with the keys.
        await RefreshAppsAsync().ConfigureAwait(true);
    }

    /// <summary>Raised when a request asks for the window to come forward.</summary>
    public event EventHandler? ActivationRequested;

    /// <summary>
    /// Shows the tab of <paramref name="request"/>'s app (validated against the discovered manifests; an unknown app is
    /// ignored and logged) and scrolls to its setting. Brings the window forward either way.
    /// </summary>
    public async Task<bool> OpenAsync(VaultOpenRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ActivationRequested?.Invoke(this, EventArgs.Empty);
        var tab = FindAppTab(request.AppId);
        if (tab is null)
        {
            // The app may have written its manifest a moment ago, before the watcher caught up.
            await RefreshAppsAsync().ConfigureAwait(true);
            tab = FindAppTab(request.AppId);
        }
        if (tab is null)
        {
            DesktopLog.For("Open").Information("Open request for unknown app {App} ignored", request.AppId);
            StatusText = $"No app named {request.AppId} has settings here.";
            return false;
        }

        SelectedTab = tab;
        if (request.Setting is { } setting && !tab.RequestScroll(setting))
            DesktopLog.For("Open").Information("Open request for an unknown setting of {App} ignored", tab.AppId);
        DesktopLog.For("Open").Information("Opened {App}", tab.AppId);
        return true;
    }

    private AppSettingsViewModel? FindAppTab(string appId) =>
        AppTabs.FirstOrDefault(t => string.Equals(t.AppId, appId, StringComparison.OrdinalIgnoreCase));

    /// <summary>The fixed tabs that come before Global (Get Started, Keys, Keys and credits, Credentials), in order.</summary>
    private IEnumerable<TabViewModel> FixedTabsBefore()
    {
        if (profile is not null && setups.TryGetValue(profile.Id, out var setup)) yield return setup;
        if (GetStarted.IsNeeded) yield return GetStarted;
        yield return Keys;
        yield return KeysCredits;
        yield return Credentials;
    }

    private AppSettingsViewModel CreateAppTab(SettingsManifest manifest)
    {
        var tab = new AppSettingsViewModel(manifest, context);
        // One audit row per Save and per assignment: field and key names only, never values.
        tab.Saved += (t, names) =>
        {
            if (profile is not null) context.Record(profile, t.AppId, AuditActions.SettingsSave, names);
        };
        tab.KeysAssigned += (t, provider, names) =>
        {
            if (profile is not null)
                context.Record(profile, $"{t.AppId}/{provider}", AuditActions.KeysAssign, names, names.Count == 0 ? "shared default" : null);
            context.Ui.Post(() => _ = LoadTabAsync(Keys));
        };
        return tab;
    }

    private async Task LoadTabAsync(TabViewModel tab)
    {
        if (profile is null) return;
        try { await tab.LoadAsync(profile, readiness).ConfigureAwait(true); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            DesktopLog.For("Tabs").Warning("Loading tab {Tab} failed: {Type}", tab.Id, ex.GetType().Name);
        }
    }

    private async Task CheckReadinessAsync()
    {
        if (profile is null) return;
        try { readiness = await profile.GetReadinessAsync().ConfigureAwait(true); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            readiness = ProfileReadiness.NeedsSetup($"{profile.DisplayName} isn't available: {ex.Message}");
        }
        ProfileNotice = readiness.IsReady ? null : readiness.Message;
    }
}
