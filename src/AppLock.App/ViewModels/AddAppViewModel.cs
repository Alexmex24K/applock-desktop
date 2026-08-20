using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using AppLock.App.Services;
using AppLock.Core.Abstractions;
using AppLock.Core.Diagnostics;
using AppLock.Core.Models;

namespace AppLock.App.ViewModels;

/// <summary>One entry in the application picker.</summary>
public sealed class DiscoveredAppViewModel : ViewModelBase
{
    private bool _isSelected;

    public DiscoveredAppViewModel(DiscoveredApp app, bool alreadyProtected, BitmapImage? icon)
    {
        Source = app;
        AlreadyProtected = alreadyProtected;
        Icon = icon;
    }

    public DiscoveredApp Source { get; }
    public bool AlreadyProtected { get; }
    public BitmapImage? Icon { get; }

    public string DisplayName => Source.DisplayName;
    public string ExecutablePath => Source.ExecutablePath;
    public bool IsRunning => Source.IsRunning;

    public string Badge => AlreadyProtected ? "Ya protegida" : Source.Source;

    public bool IsSelectable => !AlreadyProtected;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (!IsSelectable)
                return;
            Set(ref _isSelected, value);
        }
    }
}

public sealed class AddAppViewModel : ViewModelBase
{
    private readonly IAppInventoryService _inventory;
    private readonly IConfigurationService _configuration;
    private readonly IIconService _icons;
    private readonly IconImageCache _iconCache;
    private readonly IDialogService _dialogs;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _cancellation = new();

    private string _searchText = string.Empty;
    private bool _isLoading = true;
    private string? _loadError;

    public AddAppViewModel(
        IAppInventoryService inventory,
        IConfigurationService configuration,
        IIconService icons,
        IconImageCache iconCache,
        IDialogService dialogs,
        ILogger logger)
    {
        _inventory = inventory;
        _configuration = configuration;
        _icons = icons;
        _iconCache = iconCache;
        _dialogs = dialogs;
        _logger = logger;

        Candidates = new ObservableCollection<DiscoveredAppViewModel>();
        CandidatesView = CollectionViewSource.GetDefaultView(Candidates);
        CandidatesView.Filter = Filter;

        AddSelectedCommand = new RelayCommand(AddSelected, () => Candidates.Any(c => c.IsSelected));
        BrowseCommand = new RelayCommand(Browse);
        CancelCommand = new RelayCommand(() => CloseRequested?.Invoke());

        _ = LoadAsync();
    }

    public event Action? CloseRequested;

    public ObservableCollection<DiscoveredAppViewModel> Candidates { get; }

    public ICollectionView CandidatesView { get; }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (Set(ref _searchText, value))
                CandidatesView.Refresh();
        }
    }

    public bool IsLoading
    {
        get => _isLoading;
        private set => Set(ref _isLoading, value);
    }

    /// <summary>Non-null when discovery failed, so an empty list is never left unexplained.</summary>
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

    public ICommand AddSelectedCommand { get; }
    public ICommand BrowseCommand { get; }
    public ICommand CancelCommand { get; }

    private async Task LoadAsync()
    {
        try
        {
            var discovered = await _inventory.DiscoverAsync(_cancellation.Token).ConfigureAwait(true);
            var protectedPaths = _configuration.Apps
                .Select(a => AppIdentity.Canonicalize(a.ExecutablePath))
                .ToHashSet(StringComparer.Ordinal);

            foreach (var app in discovered)
            {
                var canonical = AppIdentity.Canonicalize(app.ExecutablePath);
                var icon = _iconCache.Get("discover:" + canonical, null, app.ExecutablePath);
                Candidates.Add(new DiscoveredAppViewModel(app, protectedPaths.Contains(canonical), icon));
            }
        }
        catch (OperationCanceledException)
        {
            // The dialog was closed while scanning.
        }
        catch (Exception ex)
        {
            _logger.Error("AddApp", "Application discovery failed.", ex);
            LoadError = "No se pudieron enumerar las aplicaciones. "
                + "Use Examinar archivo para anadir el ejecutable manualmente.";
        }
        finally
        {
            IsLoading = false;
        }
    }

    private bool Filter(object item)
    {
        if (string.IsNullOrWhiteSpace(_searchText))
            return true;

        return item is DiscoveredAppViewModel candidate
               && (candidate.DisplayName.Contains(_searchText, StringComparison.CurrentCultureIgnoreCase)
                   || candidate.ExecutablePath.Contains(_searchText, StringComparison.OrdinalIgnoreCase));
    }

    private void AddSelected()
    {
        var selected = Candidates.Where(c => c.IsSelected).ToArray();
        foreach (var candidate in selected)
            Add(candidate.Source);

        CloseRequested?.Invoke();
    }

    private void Browse()
    {
        var files = _dialogs.BrowseForExecutables();
        if (files is null)
            return;

        foreach (var file in files)
        {
            var described = _inventory.Describe(file);
            if (described is not null)
                Add(described);
        }

        CloseRequested?.Invoke();
    }

    private void Add(DiscoveredApp source)
    {
        var app = new ProtectedApp
        {
            DisplayName = source.DisplayName,
            ExecutablePath = source.ExecutablePath,
            FileName = System.IO.Path.GetFileName(source.ExecutablePath),
            CompanyName = source.CompanyName,
            ProductName = source.ProductName,
            ProtectionEnabled = true,
        };

        app.IconFile = _icons.CacheIcon(app.Id, app.ExecutablePath);
        _configuration.AddApp(app);
    }

    public void Cancel() => _cancellation.Cancel();
}
