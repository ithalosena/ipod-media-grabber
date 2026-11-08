using AudibleApi;
using AudibleApi.Common;
using IpodMediaGrabber.Infrastructure;

namespace IpodMediaGrabber.Audible;

/// <summary>Book data the UI lists and the download job needs (decoupled from the API DTO).</summary>
public sealed record AudibleBook(
    string Asin,
    string Title,
    string? Subtitle,
    IReadOnlyList<string> Authors,
    IReadOnlyList<string> Narrators,
    string? SeriesName,
    string? SeriesSequence,
    int LengthMinutes,
    string? Year,
    string? Publisher,
    string? Description,
    string? CoverUrl);

/// <summary>
/// Thin wrapper over rmcrackan's AudibleApi: login (Amazon page in the user's browser, which handles
/// password/OTP/captcha), token persistence in the app data folder, and library listing.
/// </summary>
public sealed class AudibleService
{
    private Api? _api;

    public bool IsLoggedIn => _api is not null;
    public string? LocaleName { get; private set; }

    public static IReadOnlyList<Locale> Locales { get; } =
        Localization.Locales.Where(l => !l.WithUsername).OrderBy(l => l.Name).ToList();

    public static bool HasSavedSession => File.Exists(AppPaths.AudibleIdentityFile);

    public Api RequireApi() => _api ?? throw new UserFacingException("Você não está conectado à Audible. Faça login na aba Audiolivro.");

    private static Locale ResolveLocale(string localeName)
    {
        var l = Localization.Get(localeName);
        if (string.IsNullOrEmpty(l.CountryCode))
            throw new UserFacingException($"Região da Audible desconhecida: {localeName}");
        return l;
    }

    /// <summary>Reuse saved tokens without any interaction. Returns false if there's no usable session.</summary>
    public async Task<bool> TryRestoreAsync(string localeName)
    {
        if (!HasSavedSession)
            return false;
        try
        {
            _api = await Task.Run(() => EzApiCreator.GetApiAsync(ResolveLocale(localeName), AppPaths.AudibleIdentityFile)).ConfigureAwait(false);
            LocaleName = localeName;
            PlatformHelper.RestrictToUser(AppPaths.AudibleIdentityFile); // token refresh may have rewritten the file
            return true;
        }
        catch (Exception ex)
        {
            AppLog.WriteFile($"Sessão Audible salva não pôde ser usada: {ex}");
            _api = null;
            return false;
        }
    }

    /// <summary>
    /// Interactive login. <paramref name="askForResponseUrl"/> shows the login URL to the user and returns the final
    /// URL they land on after signing in (null = canceled).
    /// </summary>
    public async Task LoginAsync(string localeName, Func<string, Task<string?>> askForResponseUrl)
    {
        var locale = ResolveLocale(localeName);
        // A stale/invalid identity file would make the library try (and fail) to reuse it first.
        if (HasSavedSession && !await TryRestoreAsync(localeName).ConfigureAwait(false))
            Http.TryDelete(AppPaths.AudibleIdentityFile);
        if (IsLoggedIn)
            return;

        try
        {
            _api = await Task.Run(() => EzApiCreator.GetApiAsync(
                new LoginBridge(askForResponseUrl), locale, AppPaths.AudibleIdentityFile)).ConfigureAwait(false);
            LocaleName = localeName;
            PlatformHelper.RestrictToUser(AppPaths.AudibleIdentityFile);

            // sanity check that the tokens really work
            await _api.GetLibraryAsync(new LibraryOptions { NumberOfResultPerPage = 1, PageNumber = 1 }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _api = null;
            throw new UserFacingException("Login cancelado.");
        }
        catch (UserFacingException)
        {
            _api = null;
            throw;
        }
        catch (Exception ex)
        {
            _api = null;
            Http.TryDelete(AppPaths.AudibleIdentityFile);
            throw new UserFacingException(
                "Falha no login da Audible. Confira se a região escolhida é a da sua conta, faça o login até o fim " +
                "(inclusive código de verificação/captcha) e copie a URL completa da página final. " +
                $"Detalhe: {ex.Message}", ex);
        }
    }

    public void Logout()
    {
        _api = null;
        LocaleName = null;
        Http.TryDelete(AppPaths.AudibleIdentityFile);
    }

    public async Task<List<AudibleBook>> GetLibraryAsync(CancellationToken ct)
    {
        var api = RequireApi();
        var options = new LibraryOptions
        {
            ResponseGroups =
                LibraryOptions.ResponseGroupOptions.Contributors |
                LibraryOptions.ResponseGroupOptions.Media |
                LibraryOptions.ResponseGroupOptions.ProductAttrs |
                LibraryOptions.ResponseGroupOptions.ProductDesc |
                LibraryOptions.ResponseGroupOptions.ProductExtendedAttrs |
                LibraryOptions.ResponseGroupOptions.Series |
                LibraryOptions.ResponseGroupOptions.Relationships,
            ImageSizes = LibraryOptions.ImageSizeOptions._500 | LibraryOptions.ImageSizeOptions._1215,
        };

        List<Item> items;
        try
        {
            items = await Task.Run(() => api.GetAllLibraryItemsAsync(options), ct).ConfigureAwait(false);
            // Known Audible quirk: the first call after a long absence can come back without titles; retry once.
            if (items.Count > 0 && items.All(i => string.IsNullOrEmpty(i.Title)))
                items = await Task.Run(() => api.GetAllLibraryItemsAsync(options), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new UserFacingException($"Não foi possível carregar a biblioteca da Audible: {ex.Message}. Se persistir, clique em Sair e faça login de novo.", ex);
        }

        return items
            .Where(i => !i.IsSeriesParent && !string.IsNullOrEmpty(i.Asin))
            .Select(ToBook)
            .OrderBy(b => b.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static AudibleBook ToBook(Item i)
    {
        var series = i.Series?.FirstOrDefault();
        return new AudibleBook(
            Asin: i.Asin!,
            Title: i.Title ?? i.Asin!,
            Subtitle: i.Subtitle,
            Authors: i.Authors?.Select(a => a.Name).OfType<string>().ToList() ?? [],
            Narrators: i.Narrators?.Select(a => a.Name).OfType<string>().ToList() ?? [],
            SeriesName: series?.Title,
            SeriesSequence: series?.Sequence,
            LengthMinutes: i.LengthInMinutes,
            Year: (i.DatePublished ?? i.ReleaseDate?.UtcDateTime)?.Year.ToString(),
            Publisher: i.Publisher,
            Description: i.Description,
            CoverUrl: (i.ProductImages?.The1215 ?? i.ProductImages?.The500)?.AbsoluteUri);
    }

    /// <summary>Adapts AudibleApi's login callback to our UI.</summary>
    private sealed class LoginBridge(Func<string, Task<string?>> ask) : ILoginChoiceEager
    {
        public Task<string?> StartAsync(ChoiceIn choiceIn) => ask(choiceIn.LoginUrl);
    }
}
