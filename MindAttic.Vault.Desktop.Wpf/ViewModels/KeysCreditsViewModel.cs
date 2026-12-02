using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using System.Windows.Input;
using MindAttic.Components.Wpf.Controls;
using MindAttic.Components.Wpf.Mvvm;
using MindAttic.Vault.Credentials;
using MindAttic.Vault.Desktop.Profiles;
using MindAttic.Vault.Desktop.Services;

namespace MindAttic.Vault.Desktop.ViewModels;

/// <summary>
/// The Keys and credits tab: one row per catalog provider with its first enabled key, that key's health, the balance and
/// problem from its last check, a Fix link, and the check's request as curl. Check all tests every row at once.
/// </summary>
public sealed class KeysCreditsViewModel : TabViewModel
{
    public const string TabId = "keyscredits";

    private readonly DesktopContext context;
    private readonly KeyOperations operations;
    private IProfile? profile;
    private bool checking;

    public KeysCreditsViewModel(DesktopContext context, KeyOperations operations)
    {
        this.context = context;
        this.operations = operations;
        CheckAllCommand = new AsyncRelayCommand(CheckAllAsync, () => !checking && Rows.Any(r => r.CanCheck));
    }

    public override string Id => TabId;
    public override string Title => "Keys and credits";
    public override MaStatus? Status => Strays.Count > 0 || Rows.Any(r => r.Light == MaStatus.Bad) ? MaStatus.Bad : null;

    public ObservableCollection<ProviderCreditsViewModel> Rows { get; } = new();

    /// <summary>LLM keys set as user or machine environment variables instead of in Vault, each a problem to remove.</summary>
    public ObservableCollection<StrayKey> Strays { get; } = new();
    public bool HasStrays => Strays.Count > 0;

    /// <summary>Reads the stray keys; tests swap it for a fixed list.</summary>
    internal Func<IReadOnlyList<StrayKey>> FindStrays { get; set; } = () => StrayKeyScanner.Find();

    public ICommand CheckAllCommand { get; }

    internal IProfile? Profile => profile;
    internal DesktopContext Context => context;
    internal KeyOperations Operations => operations;

    public ProviderCreditsViewModel? Row(string providerId) =>
        Rows.FirstOrDefault(r => string.Equals(r.Id, ProviderCatalog.Normalize(providerId), StringComparison.OrdinalIgnoreCase));

    public override async Task LoadAsync(IProfile target, ProfileReadiness readiness)
    {
        profile = target;
        Strays.SyncBy(FindStrays(), s => (s.Variable, s.Scope), s => (s.Variable, s.Scope), s => s, (_, _) => { });
        Raise(nameof(HasStrays));
        if (!readiness.IsReady)
        {
            Rows.Clear();
            Notice = readiness.Message ?? $"{target.DisplayName} isn't ready.";
            RaiseTabState();
            return;
        }
        try
        {
            var loaded = new List<(ProviderInfo Info, NamedKey? Key)>();
            foreach (var info in ProviderCatalog.All)
                loaded.Add((info, (await target.Keys.GetKeysAsync(info.Id).ConfigureAwait(true)).FirstOrDefault(k => !k.Disabled)));
            Rows.SyncBy(loaded, l => l.Info.Id, r => r.Id, l => new ProviderCreditsViewModel(this, l.Info), (row, l) => row.Load(l.Key));
            Notice = null;
        }
        catch (ProfileAccessDeniedException ex)
        {
            Rows.Clear();
            Notice = ex.Message;
        }
        RaiseTabState();
    }

    /// <summary>Checks every row that has a key, all at once.</summary>
    public async Task CheckAllAsync()
    {
        checking = true;
        try
        {
            await Task.WhenAll(Rows.Where(r => r.CanCheck).ToList().Select(r => r.RecheckAsync())).ConfigureAwait(true);
        }
        finally
        {
            checking = false;
        }
        StatusText = $"Checked {Rows.Count(r => r.CanCheck)} providers.";
        RaiseTabState();
    }

    internal void RowChanged() => RaiseTabState();
}

/// <summary>
/// One provider: its first enabled key and the outcome of the last check. The key's value is never a property: the
/// view reads the curl with the key through <see cref="CurlWithKey"/> on Copy with key, straight into the clipboard.
/// </summary>
public sealed class ProviderCreditsViewModel : ObservableObject
{
    private static readonly Regex BalancePattern = new(@"\(balance ([^)]+)\)", RegexOptions.CultureInvariant);

    private readonly KeysCreditsViewModel owner;
    private NamedKey? key;
    private KeyStatus status = KeyStatus.NeverUsed;
    private KeyTestResult? result;
    private bool busy;

    internal ProviderCreditsViewModel(KeysCreditsViewModel owner, ProviderInfo info)
    {
        this.owner = owner;
        Info = info;
        RecheckCommand = new AsyncRelayCommand(RecheckAsync, () => CanCheck && !busy);
        FixCommand = new RelayCommand(() => owner.Context.Dialogs.OpenUrl(result!.FixUrl!), () => HasFix);
    }

    public ProviderInfo Info { get; }
    public string Id => Info.Id;
    public string DisplayName => Info.DisplayName;

    /// <summary>The first enabled key's name, or "No key".</summary>
    public string KeyName => key?.Name ?? "No key";
    public bool HasKey => key is not null;
    public bool CanCheck => key is not null && owner.Operations.Tester.CanTest(Id);

    public MaStatus Light => key is null ? MaStatus.Other : KeyStatusDisplay.Light(status);
    public string StatusLabel => key is null ? "No key" : busy ? "Checking…" : KeyStatusDisplay.Label(status);

    /// <summary>The balance the last check read ("12.50 USD"), or empty.</summary>
    public string Balance => result is { } r && BalancePattern.Match(r.Message) is { Success: true } m ? m.Groups[1].Value : "";

    /// <summary>What's wrong in plain words ("out of credits"), "working", or the check's own words when it couldn't tell.</summary>
    public string Problem => result switch
    {
        null => "",
        { FailureKind: { } kind } => KeyDiagnosis.Describe(kind),
        { Outcome: KeyTestOutcome.Ok } => KeyDiagnosis.Ok.Plain,
        { Message: var message } => message,
    };

    public bool HasFix => result is { Outcome: not KeyTestOutcome.Ok, FixUrl: { Length: > 0 } };

    /// <summary>The check's request as curl with the key masked, or empty when the provider can't be checked.</summary>
    public string Curl => key is null ? "" : KeyProbe.CurlCommand(Id, KeyProbe.Mask(key.Value)) ?? "";
    public bool HasCurl => Curl.Length > 0;

    public ICommand RecheckCommand { get; }
    public ICommand FixCommand { get; }

    /// <summary>The curl with the real key, for the clipboard only. A method, so no binding, trace or log can read it.</summary>
    public string CurlWithKey() => key is null ? "" : KeyProbe.CurlCommand(Id, key.Value) ?? "";

    internal void Load(NamedKey? first)
    {
        if (!string.Equals(first?.Name, key?.Name, StringComparison.OrdinalIgnoreCase) || first?.Value != key?.Value) result = null;
        key = first;
        status = key is null ? KeyStatus.NeverUsed : owner.Context.Health.Get(Id, key.Name).StatusAt(owner.Context.Time.GetUtcNow(), false);
        Raise(string.Empty);
    }

    public async Task RecheckAsync()
    {
        if (owner.Profile is not { } profile || key is not { } checkedKey || busy) return;
        busy = true;
        Raise(nameof(StatusLabel));
        try
        {
            result = await owner.Operations.TestAsync(profile, Id, checkedKey.Name).ConfigureAwait(true);
        }
        finally
        {
            busy = false;
        }
        if (key is not null)
            status = owner.Context.Health.Get(Id, key.Name).StatusAt(owner.Context.Time.GetUtcNow(), false);
        Raise(string.Empty);
        owner.RowChanged();
    }
}
