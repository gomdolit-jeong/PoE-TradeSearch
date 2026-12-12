using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using PoETradeSearch.Core.Update;

namespace PoETradeSearch.App.Services;

/// <summary>
/// GitHub에서 새 릴리스를 확인하고, 사용자가 원하면 설치한다.
/// 실행 중인 exe는 덮어쓸 수 없지만 이름은 바꿀 수 있다: PoETradeSearch.exe.old로 바꾸고 새 exe를
/// 그 자리에 놓아 실행한다. 새 프로세스는 이 프로세스가 끝나기를 기다렸다가 .old 파일을 지운다.
/// </summary>
public static class Updater
{
    private const string AfterUpdateArg = "--after-update";

    // Http보다 먼저 있어야 한다: 정적 필드는 적힌 순서대로 초기화되고 클라이언트의 User-Agent가 버전을 쓴다.
    public static Version CurrentVersion { get; } =
        ReleaseInfo.Normalize(Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0, 0));

    private static readonly HttpClient Http = CreateHttpClient();

    private static string ExePath => Environment.ProcessPath!;
    private static string OldExePath => ExePath + ".old";
    private static string NewExePath => ExePath + ".new";
    private static string WorkDirectory => Path.Combine(TradeDataCache.CacheDirectory, "update");

    private static HttpClient CreateHttpClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("PoETradeSearch/" + CurrentVersion); // GitHub는 User-Agent가 꼭 있어야 한다
        return http;
    }

    /// <summary>이 exe보다 새 릴리스가 있으면 그 릴리스. 없거나 GitHub에 연결하지 못하면 null.</summary>
    public static async Task<ReleaseInfo?> CheckAsync(CancellationToken ct = default)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(15));
            var json = await Http.GetStringAsync(ReleaseInfo.LatestApiUrl, cts.Token);
            var release = ReleaseInfo.Parse(json);
            return release is not null && ReleaseInfo.IsNewer(release, CurrentVersion) ? release : null;
        }
        catch (Exception ex)
        {
            Log.Warn("업데이트 확인 실패: " + ex.Message);
            return null;
        }
    }

    /// <summary>exe가 이 사용자가 쓸 수 없는 폴더(예: Program Files)에 있으면 false.</summary>
    public static bool CanReplaceExe()
    {
        try
        {
            var probe = Path.Combine(Path.GetDirectoryName(ExePath)!, $".update-test-{Environment.ProcessId}");
            File.WriteAllBytes(probe, []);
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// zip을 받아 확인하고 exe를 바꾼 뒤 새 exe를 실행한다. 앱 종료는 호출한 쪽이 한다.
    /// </summary>
    /// <param name="progress">받는 동안 0.0~1.0.</param>
    public static async Task InstallAsync(ReleaseInfo release, IProgress<double>? progress, CancellationToken ct = default)
    {
        Directory.CreateDirectory(WorkDirectory);
        var zipPath = Path.Combine(WorkDirectory, $"PoETradeSearch-{release.Version}.zip");
        // 새 exe는 원래 exe와 같은 폴더에 푼다: 드라이브가 달라 복사+삭제가 되지 않고 이름만 바뀌도록.
        var newExe = NewExePath;

        await DownloadAsync(release, zipPath, progress, ct);
        await VerifyAsync(release, zipPath, ct);

        await RetryAsync(() =>
        {
            using var zip = ZipFile.OpenRead(zipPath);
            var entry = zip.Entries.FirstOrDefault(e => e.Name.Equals("PoETradeSearch.exe", StringComparison.OrdinalIgnoreCase))
                        ?? throw new InvalidDataException("받은 파일에 PoETradeSearch.exe가 없습니다");
            entry.ExtractToFile(newExe, overwrite: true);
        }, ct);

        // 교체: 실행 중인 exe의 이름을 바꿔 비키고 새 exe를 그 자리에 놓는다. 실패하면 되돌린다.
        // 막 만든 exe는 백신이 몇 초 동안 검사하며 잡고 있을 수 있어 잠깐씩 기다리며 다시 시도한다.
        var oldExe = OldExePath;
        if (File.Exists(oldExe))
        {
            try
            {
                await RetryAsync(() => File.Delete(oldExe), ct);
            }
            catch (IOException)
            {
                // 예전 파일이 계속 잡혀 있으면 다른 이름으로 비킨다. 다음 시작 때 지운다.
                oldExe = $"{ExePath}.old-{DateTime.Now:yyyyMMddHHmmss}";
            }
        }
        await RetryAsync(() => File.Move(ExePath, oldExe), ct);
        try
        {
            await RetryAsync(() => File.Move(newExe, ExePath), ct);
        }
        catch
        {
            File.Move(oldExe, ExePath);
            throw;
        }

        // 같은 경로의 exe가 바뀌었다고 탐색기에 알린다. 안 하면 작업표시줄이 예전에 캐시한(빈) 아이콘을 계속 쓸 수 있다.
        try { Native.NativeMethods.SHChangeNotify(Native.NativeMethods.SHCNE_UPDATEITEM, Native.NativeMethods.SHCNF_PATHW, ExePath, IntPtr.Zero); }
        catch (Exception ex) { Log.Warn("아이콘 캐시 갱신 알림 실패: " + ex.Message); }

        Process.Start(new ProcessStartInfo(ExePath, $"{AfterUpdateArg} {Environment.ProcessId}") { UseShellExecute = false });
    }

    /// <summary>파일이 잠깐 잡혀 있을 때(백신 검사 등) 0.5초씩 기다리며 약 10초 동안 다시 시도한다.</summary>
    private static async Task RetryAsync(Action action, CancellationToken ct)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception ex) when (attempt < 20 && ex is IOException or UnauthorizedAccessException
                                       && ex is not FileNotFoundException and not DirectoryNotFoundException)
            {
                Log.Warn($"업데이트 파일이 사용 중이라 다시 시도합니다({attempt}): {ex.Message}");
                await Task.Delay(500, ct);
            }
        }
    }

    private static async Task DownloadAsync(ReleaseInfo release, string path, IProgress<double>? progress, CancellationToken ct)
    {
        using var response = await Http.GetAsync(release.ZipUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        long total = response.Content.Headers.ContentLength ?? release.ZipSize;

        await using var source = await response.Content.ReadAsStreamAsync(ct);
        await using var target = File.Create(path);
        var buffer = new byte[81920];
        long done = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, ct)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, read), ct);
            done += read;
            if (total > 0)
                progress?.Report(Math.Min(1.0, (double)done / total));
        }
    }

    private static async Task VerifyAsync(ReleaseInfo release, string path, CancellationToken ct)
    {
        if (release.ZipSize > 0 && new FileInfo(path).Length != release.ZipSize)
            throw new InvalidDataException("받은 파일 크기가 맞지 않습니다. 다시 시도해 주세요.");
        if (release.Sha256 is null)
            return;
        await using var stream = File.OpenRead(path);
        var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ct));
        if (hash != release.Sha256)
            throw new InvalidDataException("받은 파일이 GitHub에 올라간 파일과 다릅니다. 다시 시도해 주세요.");
    }

    /// <summary>
    /// 시작할 때 호출한다. 업데이트 직후라면 이전 프로세스가 끝나기를 기다리고(아직 단축키를 쥐고 있음)
    /// 이전 exe와 받은 파일을 지운다.
    /// </summary>
    /// <returns>업데이트 직후의 실행이면 true.</returns>
    public static bool FinishPendingUpdate(string[] args)
    {
        bool afterUpdate = false;
        int i = Array.IndexOf(args, AfterUpdateArg);
        if (i >= 0)
        {
            afterUpdate = true;
            if (i + 1 < args.Length && int.TryParse(args[i + 1], out var pid))
            {
                try
                {
                    using var old = Process.GetProcessById(pid);
                    old.WaitForExit(15_000);
                }
                catch
                {
                    // 이미 끝났다.
                }
            }
        }

        // 이전 exe(.old, 잡혀 있어 다른 이름으로 비킨 .old-시각)와 다 바꾸지 못한 .new를 지운다.
        var leftovers = new List<string>();
        try
        {
            var dir = Path.GetDirectoryName(ExePath)!;
            var name = Path.GetFileName(ExePath);
            leftovers.AddRange(Directory.GetFiles(dir, name + ".old*"));
            if (File.Exists(NewExePath))
                leftovers.Add(NewExePath);
        }
        catch (Exception ex)
        {
            Log.Warn("업데이트 남은 파일 찾기 실패: " + ex.Message);
        }
        foreach (var file in leftovers)
        {
            for (int attempt = 0; attempt < 10; attempt++)
            {
                try
                {
                    File.Delete(file);
                    break;
                }
                catch
                {
                    Thread.Sleep(300);
                }
            }
        }

        try
        {
            if (Directory.Exists(WorkDirectory))
                Directory.Delete(WorkDirectory, recursive: true);
        }
        catch (Exception ex)
        {
            Log.Warn("업데이트 임시 파일 삭제 실패: " + ex.Message);
        }
        return afterUpdate;
    }
}
