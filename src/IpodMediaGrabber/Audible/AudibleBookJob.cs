using System.Net;
using System.Text.RegularExpressions;
using AAXClean;
using AudibleApi;
using AudibleApi.Common;
using IpodMediaGrabber.Infrastructure;
using IpodMediaGrabber.Jobs;
using Mpeg4Lib.Boxes;
using ApiChapter = AudibleApi.Common.Chapter;
using Mp4ChapterInfo = Mpeg4Lib.ChapterInfo;

namespace IpodMediaGrabber.Audible;

/// <summary>
/// Downloads one Audible title and removes the DRM in-process (AudibleApi for the license/voucher,
/// AAXClean for decryption) producing an iTunes/iPod-ready .m4b with chapters, cover and audiobook tags.
/// </summary>
public sealed partial class AudibleBookJob : Job
{
    private readonly AudibleService _service;
    private readonly AudibleBook _book;
    private readonly string _outputRoot;

    public AudibleBookJob(AudibleService service, AudibleBook book, string outputRoot)
        : base("Audiolivro", book.Title)
    {
        _service = service;
        _book = book;
        _outputRoot = outputRoot;
    }

    // progress split: license 2%, download 2–60%, decrypt 60–95%, moov relocation 95–100%
    public override async Task<JobState> RunAsync(JobContext ctx, CancellationToken ct)
    {
        var api = _service.RequireApi();
        var warnings = false;

        // Fail fast: confirm we can create the destination before downloading hundreds of MB and decrypting.
        var author = _book.Authors.FirstOrDefault() ?? "Autor desconhecido";
        var outFolder = Path.Combine(_outputRoot, "Audiolivros", PlatformHelper.SafeFileName(author));
        PlatformHelper.EnsureDirectory(outFolder);

        // ---- 1) license (contains the content URL and the decryption voucher) ----
        ctx.Status("Solicitando licença à Audible…");
        ctx.Progress(null);
        ContentLicense license;
        try
        {
            license = await Task.Run(() => api.GetDownloadLicenseAsync(_book.Asin, DownloadQuality.High), ct);
        }
        catch (ContentLicenseDeniedException ex)
        {
            throw new UserFacingException(
                "A Audible negou a licença deste título (pode ter saído do catálogo Plus, ser de outra região/conta, ou ser um item não baixável). " +
                $"Detalhe: {ex.Message}", ex);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new UserFacingException($"Falha ao obter a licença de download: {ex.Message}. Se persistir, saia e entre de novo na conta.", ex);
        }
        ct.ThrowIfCancellationRequested();

        var meta = license.ContentMetadata
            ?? throw new UserFacingException("A licença da Audible veio sem metadados de conteúdo.");
        var url = meta.ContentUrl?.OfflineUrl
            ?? throw new UserFacingException("A licença da Audible não trouxe o endereço de download.");
        ctx.Log($"Licença obtida (DRM: {license.DrmType}).");
        ctx.Progress(0.02);

        // Chapters from the license can occasionally be wrong; the content-metadata endpoint is authoritative.
        var apiChapters = meta.ChapterInfo;
        try
        {
            if (meta.ContentReference is { } cref)
            {
                var corrected = await api.GetContentMetadataAsync(_book.Asin, license.DrmType, cref.Acr, cref.FileVersion);
                if (corrected?.ContentReference == cref && corrected.ChapterInfo is not null)
                    apiChapters = corrected.ChapterInfo;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ctx.Log($"[AVISO] Não foi possível conferir os capítulos ({ex.Message}); usando os da licença.");
        }

        // ---- 2) download the encrypted file ----
        Directory.CreateDirectory(AppPaths.CacheDir);
        // Sanitize the ASIN before it touches the filesystem (it comes from the API; belt-and-suspenders against traversal).
        var asinSafe = PlatformHelper.SafeFileName(_book.Asin, "book");
        var encrypted = Path.Combine(AppPaths.CacheDir, $"{asinSafe}.{(license.DrmType == DrmType.Mpeg ? "m4a" : "aaxc")}");
        var decryptedTemp = Path.Combine(AppPaths.CacheDir, $"{asinSafe}.m4b.tmp");
        string? keptOutput = null; // set if we salvaged the decrypted file instead of deleting it

        try
        {
            ctx.Status("Baixando…");
            var lastLog = -1;
            try
            {
                await Http.DownloadFileAsync(url, encrypted, (got, total) =>
                {
                    if (total is long t && t > 0)
                    {
                        var f = got / (double)t;
                        ctx.Progress(0.02 + f * 0.58);
                        ctx.Status($"Baixando: {f:P0} de {PlatformHelper.FormatBytes(t)}");
                        var bucket = (int)(f * 4);
                        if (bucket != lastLog) { lastLog = bucket; ctx.Log($"  download {f:P0} ({PlatformHelper.FormatBytes(got)})"); }
                    }
                    else ctx.Status($"Baixando: {PlatformHelper.FormatBytes(got)}");
                }, ct, Resources.Download_User_Agent);
            }
            catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
            {
                throw new UserFacingException($"O servidor da Audible recusou o download ({(int)ex.StatusCode!}). Tente de novo mais tarde.", ex);
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not UserFacingException)
            {
                throw new UserFacingException($"Falha no download do audiolivro: {ex.Message}", ex);
            }

            // ---- 3) cover art ----
            byte[]? cover = null;
            if (_book.CoverUrl is { } coverUrl)
            {
                try
                {
                    cover = await Http.GetBytesSecureAsync(coverUrl, ct);
                    // Display only: show the cover as the queue-row thumbnail. Reuses the bytes already
                    // downloaded for embedding; does not change the download or tagging.
                    try
                    {
                        using var ms = new MemoryStream(cover);
                        ctx.SetThumbnail(Avalonia.Media.Imaging.Bitmap.DecodeToWidth(ms, 96));
                    }
                    catch { /* thumbnail is best-effort */ }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    ctx.Log($"[AVISO] Não foi possível baixar a capa ({ex.Message}); será usada a capa embutida, se houver.");
                }
            }

            // ---- 4) decrypt → m4b ----
            ctx.Status("Removendo DRM e gerando M4B…");
            ctx.Phase(JobPhase.Converting);
            ctx.Progress(0.60);
            Http.TryDelete(decryptedTemp);
            await DecryptAsync(ctx, license, encrypted, decryptedTemp, apiChapters, cover, ct);

            // ---- 5) move moov atom to the front (faster load on iPod/iTunes) ----
            ctx.Status("Otimizando arquivo…");
            try
            {
                var moov = Mp4File.RelocateMoovAsync(decryptedTemp);
                moov.ConversionProgressUpdate += (_, e) => ctx.Progress(0.95 + Math.Clamp(e.FractionCompleted, 0, 1) * 0.05);
                await moov;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                warnings = true;
                ctx.Log($"[AVISO] Não foi possível reposicionar o índice do MP4 ({ex.Message}); o arquivo continua válido.");
            }

            // ---- 6) final location (folder was validated up front) ----
            PlatformHelper.EnsureDirectory(outFolder);
            var finalPath = UniquePath(Path.Combine(outFolder, PlatformHelper.SafeFileName(_book.Title) + ".m4b"));
            try
            {
                File.Move(decryptedTemp, finalPath);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                // Don't discard an already-decrypted book over a last-step write failure: keep it and say where.
                var salvage = Path.Combine(AppPaths.DataDir, PlatformHelper.SafeFileName(_book.Title) + ".m4b");
                try { File.Move(decryptedTemp, salvage, overwrite: true); keptOutput = salvage; } catch { /* fall through */ }
                var where = keptOutput is not null ? $" O arquivo decriptado foi guardado em \"{keptOutput}\"." : "";
                throw new UserFacingException(PlatformHelper.DescribeWriteFailure(finalPath, ex) + where, ex);
            }

            ctx.SetOutput(outFolder);
            ctx.Log($"Pronto: {finalPath}");
            return warnings ? JobState.DoneWithWarnings : JobState.Done;
        }
        finally
        {
            Http.TryDelete(encrypted);
            Http.TryDelete(encrypted + ".part");
            if (keptOutput is null) // keep a salvaged copy; otherwise clean up the temp
                Http.TryDelete(decryptedTemp);
        }
    }

    private async Task DecryptAsync(JobContext ctx, ContentLicense license, string inputPath, string outputPath,
        AudibleApi.Common.ChapterInfo? apiChapters, byte[]? cover, CancellationToken ct)
    {
        Mp4File mp4;
        var input = File.Open(inputPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            mp4 = OpenDecryptable(license, input);
        }
        catch (UserFacingException) { input.Dispose(); throw; }
        catch (Exception ex)
        {
            input.Dispose();
            throw new UserFacingException($"O arquivo baixado não é um audiolivro válido ou não pôde ser aberto para decriptação: {ex.Message}", ex);
        }

        using (mp4)
        using (input)
        {
            ApplyMetadata(mp4, cover);
            var chapters = BuildChapters(apiChapters);
            ctx.Log(chapters is null ? "Usando capítulos embutidos no arquivo." : $"{chapters.Count} capítulo(s).");

            var output = File.Open(outputPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
            Mp4Operation op;
            try
            {
                op = mp4.ConvertToMp4aAsync(output, chapters);
            }
            catch
            {
                output.Dispose();
                throw;
            }

            var lastLog = -1;
            op.ConversionProgressUpdate += (_, e) =>
            {
                var f = Math.Clamp(e.FractionCompleted, 0, 1);
                ctx.Progress(0.60 + f * 0.35);
                ctx.Status($"Removendo DRM: {f:P0} ({e.ProcessSpeed:0}x)");
                var bucket = (int)(f * 4);
                if (bucket != lastLog) { lastLog = bucket; ctx.Log($"  decriptação {f:P0}"); }
            };

            using var reg = ct.Register(() => _ = op.CancelAsync());
            try
            {
                await op;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                throw new UserFacingException(
                    $"Falha ao remover o DRM (chave inválida ou arquivo corrompido): {ex.GetBaseException().Message}", ex);
            }
            finally
            {
                output.Dispose(); // the operation normally closes it; make sure it's released either way
            }

            ct.ThrowIfCancellationRequested();
            if (!op.IsCompletedSuccessfully)
                throw new UserFacingException("A decriptação não terminou corretamente (arquivo possivelmente corrompido). Tente baixar de novo.");
        }
    }

    private static Mp4File OpenDecryptable(ContentLicense license, FileStream input)
    {
        switch (license.DrmType)
        {
            case DrmType.Mpeg:
                return new Mp4File(input); // no DRM

            case DrmType.Adrm:
            {
                var voucher = license.Voucher ?? throw new UserFacingException("A licença não contém a chave de decriptação (voucher).");
                if (string.IsNullOrWhiteSpace(voucher.Key))
                    throw new UserFacingException("A licença não contém a chave de decriptação.");

                var aax = new AaxFile(input);
                if (aax.FileType == FileType.Aaxc)
                {
                    if (string.IsNullOrWhiteSpace(voucher.Iv))
                        throw new UserFacingException("A licença AAXC veio sem IV de decriptação.");
                    aax.SetDecryptionKey(Convert.FromHexString(voucher.Key), Convert.FromHexString(voucher.Iv));
                }
                else if (aax.FileType == FileType.Aax)
                {
                    aax.SetDecryptionKey(Convert.FromHexString(voucher.Key)); // activation bytes
                }
                else
                {
                    aax.Dispose();
                    throw new UserFacingException($"Formato inesperado do arquivo da Audible: {aax.FileType}.");
                }
                return aax;
            }

            default:
                throw new UserFacingException($"Tipo de DRM não suportado: {license.DrmType}.");
        }
    }

    private void ApplyMetadata(Mp4File mp4, byte[]? cover)
    {
        var md = mp4.MetadataItems;
        var authors = string.Join(", ", _book.Authors);
        var narrators = string.Join(", ", _book.Narrators);

        md.Title = _book.Title;
        md.Album = _book.Title;
        if (authors.Length > 0)
        {
            md.Artist = authors;
            md.AlbumArtists = authors;
        }
        if (narrators.Length > 0)
        {
            md.Narrator = narrators;
            md.AppleListBox.EditOrAddTag("©wrt", narrators); // iTunes convention: narrator as composer
        }
        md.Genres = "Audiobook";
        if (_book.Year is { } year) md.Year = year;
        if (_book.Publisher is { } pub) md.Publisher = pub;
        if (_book.Description is { } desc)
        {
            var plain = HtmlTagRegex().Replace(desc, " ");
            plain = WebUtility.HtmlDecode(Regex.Replace(plain, @"\s+", " ")).Trim();
            if (plain.Length > 0)
            {
                md.LongDescription = plain;
                md.Comment = plain.Length > 255 ? plain[..252] + "..." : plain;
            }
        }
        md.Asin = _book.Asin;

        if (_book.SeriesName is { } series)
        {
            var seq = string.IsNullOrWhiteSpace(_book.SeriesSequence) ? "" : $" #{_book.SeriesSequence}";
            md.AppleListBox.EditOrAddTag("©grp", series + seq); // Grouping
            md.AppleListBox.EditOrAddFreeformTag("com.pilabor.tone", "SERIES", series);
            if (!string.IsNullOrWhiteSpace(_book.SeriesSequence))
                md.AppleListBox.EditOrAddFreeformTag("com.pilabor.tone", "PART", _book.SeriesSequence);
        }

        if (cover is { Length: > 0 })
            md.Cover = cover;

        // Media kind = Audiobook (stik 2) → iTunes/Music and the iPod file it under Audiobooks.
        md.AppleListBox.EditOrAddTag("stik", [2], AppleDataType.BE_Signed_Integer);
    }

    /// <summary>Flattens Audible's nested chapters (Libation's approach): short parent headers are merged into their first child.</summary>
    private static Mp4ChapterInfo? BuildChapters(AudibleApi.Common.ChapterInfo? info)
    {
        if (info?.Chapters is not { Length: > 0 } top)
            return null;

        var flat = Flatten(top, ": ").OrderBy(c => c.StartOffsetMs).ToList();
        if (flat.Count == 0)
            return null;

        var chapters = new Mp4ChapterInfo(TimeSpan.FromMilliseconds(flat[0].StartOffsetMs));
        foreach (var c in flat)
            chapters.AddChapter(c.Title, TimeSpan.FromMilliseconds(c.LengthMs));
        return chapters;
    }

    internal static List<ApiChapter> Flatten(IEnumerable<ApiChapter> chapters, string sep)
    {
        var result = new List<ApiChapter>();
        foreach (var c in chapters)
        {
            if (c.Chapters is not { Length: > 0 } children)
            {
                result.Add(c);
                continue;
            }

            if (c.LengthMs < 10_000)
            {
                // a few-seconds "Part 1" header: fold its audio into the first child
                children[0].StartOffsetMs = c.StartOffsetMs;
                children[0].StartOffsetSec = c.StartOffsetSec;
                children[0].LengthMs += c.LengthMs;
            }
            else
            {
                result.Add(c);
            }

            foreach (var child in Flatten(children, sep))
            {
                child.Title = $"{c.Title}{sep}{child.Title}";
                result.Add(child);
            }
        }
        return result;
    }

    internal static string UniquePath(string path)
    {
        if (!File.Exists(path))
            return path;
        var dir = Path.GetDirectoryName(path)!;
        var name = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (var i = 2; ; i++)
        {
            var p = Path.Combine(dir, $"{name} ({i}){ext}");
            if (!File.Exists(p))
                return p;
        }
    }

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex HtmlTagRegex();
}
