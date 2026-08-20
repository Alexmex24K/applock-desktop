using System;
using System.ComponentModel;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Data;
using System.Windows.Input;
using AppLock.App.Services;
using AppLock.Core.Abstractions;
using AppLock.Core.Diagnostics;
using AppLock.Core.Models;
using AppLock.Core.Security;

namespace AppLock.App.ViewModels;

/// <summary>
/// First-run wizard: create the PIN, confirm it, pick applications. The PIN step cannot be skipped
/// because every protective action in the product is gated on it.
/// </summary>
public sealed class SetupViewModel : ViewModelBase
{
    private readonly IPinService _pin;
    private readonly IConfigurationService _configuration;
    private readonly IAppInventoryService _inventory;
    private readonly IIconService _icons;
    private readonly IStartupManager _startup;
    private readonly IconImageCache _iconCache;
    private readonly ILogger _logger;

    private int _step;
    private string _firstEntry = string.Empty;
    private string _secondEntry = string.Empty;
    private string? _message;
    private bool _messageIsError;
    private bool _isLoadingApps;
    private string? _loadError;
    private string _searchText = string.Empty;
    private bool _startWithWindows = true;

    public SetupViewModel(
        IPinService pin,
        IConfigurationService configuration,
        IAppInventoryService inventory,
        IIconService icons,
        IStartupManager startup,
        IconImageCache iconCache,
        ILogger logger)
    {
        _pin = pin;
        _configuration = configuration;
        _inventory = inventory;
        _icons = icons;
        _startup = startup;
        _iconCache = iconCache;
        _logger = logger;

        Candidates = new ObservableCollection<DiscoveredAppViewModel>();
        CandidatesView = CollectionViewSource.GetDefaultView(Candidates);
        CandidatesView.Filter = Filter;

        BackCommand = new RelayCommand(Back, () => Step > 0);
        FinishCommand = new RelayCommand(Finish, () => Step == 2);
        CancelCommand = new RelayCommand(() => CloseRequested?.Invoke(false));
    }

    public event Action<bool>? CloseRequested;

    /// <summary>Raised so the view can shake the dots when the confirmation does not match.</summary>
    public event EventHandler? ShakeRequested;

    public int PinLength => PinPolicy.PinLength;

    public int Step
    {
        get => _step;
        private set
        {
            if (!Set(ref _step, value))
                return;

            Raise(nameof(IsPinStep));
            Raise(nameof(IsConfirmStep));
            Raise(nameof(IsAppsStep));
            Raise(nameof(Title));
            Raise(nameof(Subtitle));
            Raise(nameof(StepIndicator));
        }
    }

    public bool IsPinStep => Step == 0;
    public bool IsConfirmStep => Step == 1;
    public bool IsAppsStep => Step == 2;

    public string StepIndicator => $"Paso {Step + 1} de 3";

    public string Title => Step switch
    {
        0 => "Cree su PIN",
        1 => "Confirme su PIN",
        _ => "Elija qué proteger",
    };

    public string Subtitle => Step switch
    {
        0 => "Cuatro dígitos. Lo necesitará para desbloquear sus aplicaciones.",
        1 => "Vuelva a escribir el mismo PIN.",
        _ => "Puede cambiar esta selección en cualquier momento.",
    };

    public int FilledCount => Step == 0 ? _firstEntry.Length : _secondEntry.Length;

    public string? Message
    {
        get => _message;
        private set
        {
            Set(ref _message, value);
            Raise(nameof(HasMessage));
        }
    }

    public bool HasMessage => !string.IsNullOrEmpty(_message);

    public bool MessageIsError
    {
        get => _messageIsError;
        private set => Set(ref _messageIsError, value);
    }

    public ObservableCollection<DiscoveredAppViewModel> Candidates { get; }

    public ICollectionView CandidatesView { get; }

    public bool IsLoadingApps
    {
        get => _isLoadingApps;
        private set => Set(ref _isLoadingApps, value);
    }

    /// <summary>
    /// Non-null when discovery failed. An empty list with no explanation is worse than an error:
    /// the user cannot tell "nothing was found" from "something broke".
    /// </summary>
    public string? LoadError
    {
        get => _loadError;
        private set
        {
            Set(ref _loadError, value);
            Raise(nameof(HasLoadError));
        }
    }

    public bool HasLoadError => !string.IsNullOrEmpty(_loadError);

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (Set(ref _searchText, value))
                CandidatesView.Refresh();
        }
    }

    public bool StartWithWindows
    {
        get => _startWithWindows;
        set => Set(ref _startWithWindows, value);
    }

    public ICommand BackCommand { get; }
    public ICommand FinishCommand { get; }
    public ICommand CancelCommand { get; }

    // --- PIN entry ------------------------------------------------------------

    public void AppendDigit(char digit)
    {
        if (!char.IsAsciiDigit(digit) || Step > 1)
            return;

        if (Step == 0)
        {
            if (_firstEntry.Length >= PinLength)
                return;
            _firstEntry += digit;
        }
        else
        {
            if (_secondEntry.Length >= PinLength)
                return;
            _secondEntry += digit;
        }

        Message = null;
        Raise(nameof(FilledCount));

        if (FilledCount == PinLength)
            AdvanceFromPin();
    }

    public void Backspace()
    {
        if (Step == 0 && _firstEntry.Length > 0)
            _firstEntry = _firstEntry[..^1];
        else if (Step == 1 && _secondEntry.Length > 0)
            _secondEntry = _secondEntry[..^1];
        else
            return;

        Raise(nameof(FilledCount));
    }

    private void AdvanceFromPin()
    {
        if (Step == 0)
        {
            if (PinPolicy.IsWeak(_firstEntry))
            {
                // A warning, not a block: it is the user's PIN and their risk decision.
                MessageIsError = false;
                Message = "Aviso: ese PIN es fácil de adivinar. Puede continuar igualmente.";
            }

            Step = 1;
            Raise(nameof(FilledCount));
            return;
        }

        if (!string.Equals(_firstEntry, _secondEntry, StringComparison.Ordinal))
        {
            _firstEntry = string.Empty;
            _secondEntry = string.Empty;
            MessageIsError = true;
            Message = "Los PIN no coinciden. Empiece de nuevo.";
            Step = 0;
            Raise(nameof(FilledCount));
            ShakeRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        Message = null;
        Step = 2;
        Raise(nameof(FilledCount));
        _ = LoadAppsAsync();
    }

    private void Back()
    {
        if (Step == 0)
            return;

        if (Step == 1)
            _secondEntry = string.Empty;

        Step--;
        Message = null;
        Raise(nameof(FilledCount));
    }

    // --- application picking ----------------------------------------------------

    private async Task LoadAppsAsync()
    {
        IsLoadingApps = true;
        LoadError = null;

        try
        {
            var discovered = await _inventory.DiscoverAsync().ConfigureAwait(true);
            foreach (var app in discovered)
            {
                var icon = _iconCache.Get("setup:" + AppIdentity.Canonicalize(app.ExecutablePath),
                    null, app.ExecutablePath);
                Candidates.Add(new DiscoveredAppViewModel(app, alreadyProtected: false, icon));
            }

            if (Candidates.Count == 0)
            {
                LoadError = "No se encontro ninguna aplicacion. "
                    + "Puede anadirlas mas tarde desde la ventana principal.";
            }
        }
        catch (Exception ex)
        {
            // This runs as a discarded task: an escaping exception used to leave the wizard showing
            // an empty list with no indication that anything had gone wrong.
            _logger.Error("Setup", "Application discovery failed.", ex);
            LoadError = "No se pudieron enumerar las aplicaciones. "
                + "Puede continuar y anadirlas despues desde la ventana principal.";
        }
        finally
        {
            IsLoadingApps = false;
        }
    }

    private bool Filter(object item)
    {
        if (string.IsNullOrWhiteSpace(_searchText))
            return true;

        return item is DiscoveredAppViewModel candidate
               && candidate.DisplayName.Contains(_searchText, StringComparison.CurrentCultureIgnoreCase);
    }

    private void Finish()
    {
        if (!PinPolicy.IsWellFormed(_firstEntry))
        {
            Step = 0;
            return;
        }

        _pin.CreatePin(_firstEntry);

        foreach (var candidate in Candidates.Where(c => c.IsSelected))
        {
            var app = new ProtectedApp
            {
                DisplayName = candidate.DisplayName,
                ExecutablePath = candidate.ExecutablePath,
                FileName = System.IO.Path.GetFileName(candidate.ExecutablePath),
                CompanyName = candidate.Source.CompanyName,
                ProductName = candidate.Source.ProductName,
            };
            app.IconFile = _icons.CacheIcon(app.Id, app.ExecutablePath);
            _configuration.AddApp(app);
        }

        if (StartWithWindows)
            _startup.Enable();

        _configuration.UpdateSettings(s => s.StartWithWindows = StartWithWindows);

        // The PIN characters are dropped from memory as soon as the vault exists.
        _firstEntry = string.Empty;
        _secondEntry = string.Empty;

        CloseRequested?.Invoke(true);
    }
}
