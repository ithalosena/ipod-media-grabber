using System.Collections.ObjectModel;
using AudibleApi;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IpodMediaGrabber.Audible;
using IpodMediaGrabber.Infrastructure;

namespace IpodMediaGrabber.ViewModels;

public sealed record LocaleOption(string Name, string Display);

public partial class BookItemViewModel(AudibleBook book) : ObservableObject
{
    public AudibleBook Book { get; } = book;
    [ObservableProperty] private bool _isSelected;

    public string Title => Book.Title;
    public string Details
    {
        get
        {
            var parts = new List<string>();
            if (Book.Authors.Count > 0) parts.Add(string.Join(", ", Book.Authors));
            if (Book.SeriesName is { } s) parts.Add(string.IsNullOrWhiteSpace(Book.SeriesSequence) ? s : $"{s} #{Book.SeriesSequence}");
            if (Book.LengthMinutes > 0) parts.Add($"{Book.LengthMinutes / 60}h{Book.LengthMinutes % 60:00}");
            if (Book.Year is { } y) parts.Add(y);
            return string.Join("  ·  ", parts);
        }
    }

    public bool Matches(string filter) =>
        Title.Contains(filter, StringComparison.CurrentCultureIgnoreCase) ||
        Book.Authors.Any(a => a.Contains(filter, StringComparison.CurrentCultureIgnoreCase)) ||
        (Book.SeriesName?.Contains(filter, StringComparison.CurrentCultureIgnoreCase) ?? false) ||
        Book.Narrators.Any(n => n.Contains(filter, StringComparison.CurrentCultureIgnoreCase));
}

public partial class AudiobookTabViewModel : ObservableObject
{
    private readonly MainWindowViewModel _main;
    private readonly AudibleService _audible;
    private readonly List<BookItemViewModel> _allBooks = new();

    public IReadOnlyList<LocaleOption> Locales { get; } =
        AudibleService.Locales.Select(l => new LocaleOption(l.Name, $"{l.Name} (audible.{l.TopDomain})")).ToList();

    public ObservableCollection<BookItemViewModel> Books { get; } = new();

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsLoggedOut))]
    [NotifyCanExecuteChangedFor(nameof(LoginCommand), nameof(LogoutCommand), nameof(LoadLibraryCommand), nameof(DownloadSelectedCommand))]
    private bool _isLoggedIn;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoginCommand), nameof(LogoutCommand), nameof(LoadLibraryCommand), nameof(DownloadSelectedCommand))]
    private bool _isBusy;

    [ObservableProperty] private LocaleOption? _selectedLocale;
    [ObservableProperty] private string _accountStatus = "Desconectado";
    [ObservableProperty] private string? _errorText;
    [ObservableProperty] private string _filter = "";
    [ObservableProperty] private string _libraryStatus = "";
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(DownloadSelectedCommand))]
    private int _selectedCount;

    public bool IsLoggedOut => !IsLoggedIn;

    public AudiobookTabViewModel(MainWindowViewModel main, AudibleService audible)
    {
        _main = main;
        _audible = audible;
        _selectedLocale = Locales.FirstOrDefault(l => l.Name == main.Config.AudibleLocale)
                          ?? Locales.FirstOrDefault(l => l.Name == "us")
                          ?? Locales.FirstOrDefault();

        if (AudibleService.HasSavedSession)
            _ = RestoreAsync();
    }

    partial void OnSelectedLocaleChanged(LocaleOption? value)
    {
        if (value is null) return;
        _main.Config.AudibleLocale = value.Name;
        _main.Config.Save();
    }

    partial void OnFilterChanged(string value) => ApplyFilter();

    private async Task RestoreAsync()
    {
        if (SelectedLocale is null) return;
        IsBusy = true;
        AccountStatus = "Restaurando sessão…";
        try
        {
            if (await _audible.TryRestoreAsync(SelectedLocale.Name))
            {
                IsLoggedIn = true;
                AccountStatus = $"Conectado ({SelectedLocale.Name})";
                AppLog.Write("[Audiolivro] Sessão da Audible restaurada.");
            }
            else
            {
                AccountStatus = "Sessão expirada — faça login de novo";
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanLogin() => !IsLoggedIn && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanLogin))]
    private async Task Login()
    {
        if (SelectedLocale is null || _main.ShowAudibleLogin is null) return;
        ErrorText = null;
        IsBusy = true;
        AccountStatus = "Aguardando login no navegador…";
        try
        {
            AppLog.Write($"[Audiolivro] Iniciando login na Audible ({SelectedLocale.Name})…");
            await _audible.LoginAsync(SelectedLocale.Name, _main.ShowAudibleLogin);
            IsLoggedIn = true;
            AccountStatus = $"Conectado ({SelectedLocale.Name})";
            AppLog.Write("[Audiolivro] Login na Audible concluído.");
        }
        catch (UserFacingException ex)
        {
            ErrorText = ex.Message;
            AccountStatus = "Desconectado";
            AppLog.Write($"[Audiolivro] [ERRO] {ex.Message}");
            if (ex.InnerException is not null) AppLog.WriteFile(ex.InnerException.ToString());
        }
        catch (Exception ex)
        {
            ErrorText = $"Erro inesperado no login: {ex.Message}";
            AccountStatus = "Desconectado";
            AppLog.Write($"[Audiolivro] [ERRO] {ErrorText}");
            AppLog.WriteFile(ex.ToString());
        }
        finally
        {
            IsBusy = false;
        }

        if (IsLoggedIn)
            await LoadLibrary();
    }

    private bool CanLogout() => IsLoggedIn && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanLogout))]
    private void Logout()
    {
        _audible.Logout();
        IsLoggedIn = false;
        AccountStatus = "Desconectado";
        _allBooks.Clear();
        Books.Clear();
        SelectedCount = 0;
        LibraryStatus = "";
        AppLog.Write("[Audiolivro] Sessão da Audible encerrada e credenciais apagadas deste computador.");
    }

    private bool CanLoadLibrary() => IsLoggedIn && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanLoadLibrary))]
    private async Task LoadLibrary()
    {
        ErrorText = null;
        IsBusy = true;
        LibraryStatus = "Carregando biblioteca…";
        try
        {
            var books = await _audible.GetLibraryAsync(CancellationToken.None);
            foreach (var b in _allBooks) b.PropertyChanged -= OnBookChanged;
            _allBooks.Clear();
            foreach (var b in books)
            {
                var vm = new BookItemViewModel(b);
                vm.PropertyChanged += OnBookChanged;
                _allBooks.Add(vm);
            }
            ApplyFilter();
            UpdateSelectedCount();
            LibraryStatus = $"{books.Count} título(s) na biblioteca";
            AppLog.Write($"[Audiolivro] Biblioteca carregada: {books.Count} título(s).");
        }
        catch (UserFacingException ex)
        {
            ErrorText = ex.Message;
            LibraryStatus = "";
            AppLog.Write($"[Audiolivro] [ERRO] {ex.Message}");
            if (ex.InnerException is not null) AppLog.WriteFile(ex.InnerException.ToString());
        }
        catch (Exception ex)
        {
            ErrorText = $"Erro inesperado ao carregar a biblioteca: {ex.Message}";
            LibraryStatus = "";
            AppLog.Write($"[Audiolivro] [ERRO] {ErrorText}");
            AppLog.WriteFile(ex.ToString());
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void SelectAll()
    {
        foreach (var b in Books) b.IsSelected = true;
    }

    [RelayCommand]
    private void SelectNone()
    {
        foreach (var b in _allBooks) b.IsSelected = false;
    }

    private bool CanDownload() => IsLoggedIn && !IsBusy && SelectedCount > 0;

    [RelayCommand(CanExecute = nameof(CanDownload))]
    private void DownloadSelected()
    {
        var folder = _main.EnsureOutputFolder();
        if (folder is null)
        {
            ErrorText = "A pasta de saída não pode ser usada. Escolha outra no topo da janela.";
            return;
        }
        foreach (var b in _allBooks.Where(b => b.IsSelected))
        {
            _main.Queue.Enqueue(new AudibleBookJob(_audible, b.Book, folder));
            b.IsSelected = false;
        }
    }

    private void OnBookChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BookItemViewModel.IsSelected))
            UpdateSelectedCount();
    }

    private void UpdateSelectedCount() => SelectedCount = _allBooks.Count(b => b.IsSelected);

    private void ApplyFilter()
    {
        var f = Filter?.Trim() ?? "";
        Books.Clear();
        foreach (var b in f.Length == 0 ? _allBooks : _allBooks.Where(b => b.Matches(f)))
            Books.Add(b);
    }
}
