using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PoETradeSearch.App.Native;
using PoETradeSearch.Core.Data;

namespace PoETradeSearch.App.Services;

/// <summary>화면 왼쪽 '룬형태 조합' 패널에서 인식한 룬 하나.</summary>
public sealed record ScannedRuneTile(string RuneId, bool Active, double Confidence);

/// <summary>화면 캡처 인식 결과.</summary>
public sealed record RuneshapeScanResult(
    IReadOnlyList<string> ActiveRunes,
    IReadOnlyList<string> InactiveRunes,
    IReadOnlyList<IReadOnlyList<ScannedRuneTile>> Rows)
{
    public static RuneshapeScanResult Empty { get; } = new([], [], []);
    public bool FoundAny => ActiveRunes.Count > 0 || InactiveRunes.Count > 0;
}

/// <summary>
/// PoE2 화면 왼쪽의 '룬형태 조합' 책 영역을 캡처해 내장 33종 룬 아이콘과 모양을 비교한다.
/// 보유(활성) 룬은 밝은 양피지 위 진한 갈색 잉크, 부족(비활성) 룬은 회색 바탕 위 밝은 은색 윤곽으로 구분한다.
/// </summary>
public static class RuneshapeScreenScanner
{
    private const int GridSize = 20;
    private const double MinActiveScore = 0.30;
    private const double MinInactiveScore = 0.28;

    private static readonly Lazy<IReadOnlyList<(string Id, double[] Vector)>> TemplatesLazy = new(LoadTemplates);

    /// <summary>현재 앞에 있는 PoE2 창(클라이언트 영역)의 왼쪽 룬형태 패널을 캡처해 룬을 인식한다.</summary>
    public static RuneshapeScanResult ScanForegroundWindow()
    {
        var hwnd = NativeMethods.GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
            return RuneshapeScanResult.Empty;
        return ScanWindow(hwnd);
    }

    public static RuneshapeScanResult ScanWindow(IntPtr hwnd)
    {
        if (!NativeMethods.GetClientRect(hwnd, out var rect))
            return RuneshapeScanResult.Empty;
        int clientW = rect.Right - rect.Left;
        int clientH = rect.Bottom - rect.Top;
        if (clientW < 640 || clientH < 480)
            return RuneshapeScanResult.Empty;

        var origin = new NativeMethods.POINT { X = 0, Y = 0 };
        if (!NativeMethods.ClientToScreen(hwnd, ref origin))
            return RuneshapeScanResult.Empty;

        // 왼쪽 '룬형태 조합' 패널만 캡처한다(높이 기준 0.55배 폭이면 10칸 모두 포함).
        int capW = Math.Min(clientW, (int)Math.Ceiling(clientH * 0.55));
        int capH = Math.Min(clientH, (int)Math.Ceiling(clientH * 0.72));
        var bgra = NativeMethods.CaptureScreenBgra(origin.X, origin.Y, capW, capH);
        if (bgra is null)
            return RuneshapeScanResult.Empty;

        return ScanBgra(bgra, capW, capH, clientH);
    }

    /// <summary>이미지 파일(테스트·진단용)을 읽어 같은 규칙으로 룬을 인식한다.</summary>
    public static RuneshapeScanResult ScanImageFile(string path)
    {
        using var fs = File.OpenRead(path);
        var decoder = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var frame = new FormatConvertedBitmap(decoder.Frames[0], PixelFormats.Bgra32, null, 0);
        int w = frame.PixelWidth;
        int h = frame.PixelHeight;
        var bgra = new byte[w * h * 4];
        frame.CopyPixels(bgra, w * 4, 0);
        return ScanBgra(bgra, w, h, h);
    }

    /// <summary>
    /// Top-Down BGRA 버퍼에서 PoE2 왼쪽 '룬형태 조합' 패널의 타일들을 읽어 룬 id를 판별한다.
    /// PoE2 UI는 창 높이(1080p 기준)에 비례해 왼쪽 가장자리에 고정된다.
    /// </summary>
    public static RuneshapeScanResult ScanBgra(byte[] bgra, int width, int height, int clientHeight)
    {
        var templates = TemplatesLazy.Value;
        if (templates.Count == 0 || width <= 0 || height <= 0 || clientHeight <= 0)
            return RuneshapeScanResult.Empty;

        double scale = clientHeight / 1080.0;
        var active = new List<string>();
        var inactive = new List<string>();
        var activeSet = new HashSet<string>(StringComparer.Ordinal);
        var inactiveSet = new HashSet<string>(StringComparer.Ordinal);
        var rows = new List<IReadOnlyList<ScannedRuneTile>>();

        int shiftRange = Math.Max(2, (int)Math.Round(4 * scale));
        int shiftStep = Math.Max(1, (int)Math.Round(2 * scale));

        for (int row = 0; row < 12; row++)
        {
            int cy = (int)Math.Round((172.0 + row * 47.0) * scale);
            if (cy + (int)(20 * scale) >= height)
                break;

            var rowTiles = new List<ScannedRuneTile>();
            for (int col = 0; col < 10; col++)
            {
                int cx = (int)Math.Round((73.0 + col * 42.0) * scale);
                // 첫 칸(col 0)은 청록·금색 테두리가 안쪽으로 들어와 있어 크롭을 약간 작게 잡는다.
                int boxSize = Math.Max(14, (int)Math.Round((col == 0 ? 22.0 : 26.0) * scale));
                if (cx + boxSize / 2 + shiftRange >= width)
                    break;

                if (!LooksLikeTile(bgra, width, height, cx, cy, boxSize, out bool isActive))
                {
                    // 첫 칸이 타일이 아니면 이 줄부터는 조합 줄이 없다.
                    if (col == 0)
                        return BuildResult(active, inactive, rows);
                    break;
                }

                var match = MatchBest(bgra, width, height, cx, cy, boxSize, isActive, shiftRange, shiftStep, templates);
                double threshold = isActive ? MinActiveScore : MinInactiveScore;
                if (match is null || match.Value.Score < threshold)
                {
                    if (col == 0)
                        return BuildResult(active, inactive, rows);
                    break;
                }

                var (runeId, score) = match.Value;
                rowTiles.Add(new ScannedRuneTile(runeId, isActive, score));
                if (isActive)
                {
                    if (activeSet.Add(runeId))
                        active.Add(runeId);
                }
                else
                {
                    if (inactiveSet.Add(runeId))
                        inactive.Add(runeId);
                }
            }

            if (rowTiles.Count == 0)
                break;
            rows.Add(rowTiles);
        }

        return BuildResult(active, inactive, rows);
    }

    private static RuneshapeScanResult BuildResult(
        List<string> active, List<string> inactive, List<IReadOnlyList<ScannedRuneTile>> rows)
    {
        // 다른 줄에서 활성(보유)으로 확인된 룬은 비활성 목록에서 뺀다.
        var activeSet = active.ToHashSet(StringComparer.Ordinal);
        var onlyInactive = inactive.Where(id => !activeSet.Contains(id)).ToList();
        return new RuneshapeScanResult(active, onlyInactive, rows);
    }

    /// <summary>
    /// 해당 위치가 양피지 위 활성 룬 타일(따뜻한 베이지 + 진한 잉크)인지,
    /// 비활성 룬 타일(회색 + 밝은 윤곽)인지, 아니면 빈 영역인지 판별한다.
    /// </summary>
    private static bool LooksLikeTile(byte[] bgra, int width, int height, int cx, int cy, int size, out bool isActive)
    {
        isActive = true;
        int x0 = cx - size / 2;
        int y0 = cy - size / 2;
        if (x0 < 0 || y0 < 0 || x0 + size > width || y0 + size > height)
            return false;

        double sumR = 0, sumG = 0, sumB = 0, sumL = 0;
        int n = size * size;
        for (int y = 0; y < size; y++)
        {
            int rowOff = (y0 + y) * width * 4;
            for (int x = 0; x < size; x++)
            {
                int i = rowOff + (x0 + x) * 4;
                byte b = bgra[i], g = bgra[i + 1], r = bgra[i + 2];
                sumR += r;
                sumG += g;
                sumB += b;
                sumL += (0.299 * r + 0.587 * g + 0.114 * b) / 255.0;
            }
        }

        double avgR = sumR / n, avgB = sumB / n, avgL = sumL / n;
        // 양피지(활성/비활성 모두)는 어두운 게임 배경보다 밝다.
        if (avgL < 0.30 || avgL > 0.90)
            return false;

        // 진한 잉크(어두운 픽셀)와 밝은 윤곽(밝은 픽셀) 비율을 세어 빈 양피지를 걸러낸다.
        int darkCount = 0, brightCount = 0;
        for (int y = 0; y < size; y++)
        {
            int rowOff = (y0 + y) * width * 4;
            for (int x = 0; x < size; x++)
            {
                int i = rowOff + (x0 + x) * 4;
                double lum = (0.299 * bgra[i + 2] + 0.587 * bgra[i + 1] + 0.114 * bgra[i]) / 255.0;
                if (avgL - lum > 0.14) darkCount++;
                if (lum - avgL > 0.10) brightCount++;
            }
        }

        // 활성 타일: 따뜻한 베이지(R-B ≈ 43~45) + 진한 갈색 잉크.
        // 비활성 타일: 회색빛 바탕(R-B ≈ 20~25) + 은백색 윤곽.
        // 빈 양피지: dark/bright 모두 1% 미만.
        double warmth = avgR - avgB;
        if (warmth >= 33 && darkCount >= n * 0.06)
        {
            isActive = true;
            return true;
        }
        if (brightCount >= n * 0.06 && darkCount >= n * 0.03)
        {
            isActive = false;
            return true;
        }
        return false;
    }

    private static (string Id, double Score)? MatchBest(
        byte[] bgra, int width, int height, int cx, int cy, int size, bool invert,
        int shiftRange, int shiftStep, IReadOnlyList<(string Id, double[] Vector)> templates)
    {
        string? bestId = null;
        double bestScore = -1.0;

        for (int dy = -shiftRange; dy <= shiftRange; dy += shiftStep)
        {
            for (int dx = -shiftRange; dx <= shiftRange; dx += shiftStep)
            {
                var vec = ExtractTileVector(bgra, width, height, cx + dx, cy + dy, size, invert);
                if (vec is null)
                    continue;
                foreach (var (id, tmpl) in templates)
                {
                    double score = Dot(vec, tmpl);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestId = id;
                    }
                }
            }
        }

        return bestId is not null ? (bestId, bestScore) : null;
    }

    private static double[]? ExtractTileVector(byte[] bgra, int width, int height, int cx, int cy, int size, bool invert)
    {
        int x0 = cx - size / 2;
        int y0 = cy - size / 2;
        if (x0 < 0 || y0 < 0 || x0 + size > width || y0 + size > height)
            return null;

        var vals = new double[size * size];
        double sumL = 0;
        for (int y = 0; y < size; y++)
        {
            int rowOff = (y0 + y) * width * 4;
            for (int x = 0; x < size; x++)
            {
                int i = rowOff + (x0 + x) * 4;
                sumL += (0.299 * bgra[i + 2] + 0.587 * bgra[i + 1] + 0.114 * bgra[i]) / 255.0;
            }
        }
        double avgL = sumL / (size * size);

        int minX = size, maxX = 0, minY = size, maxY = 0;
        for (int y = 0; y < size; y++)
        {
            int rowOff = (y0 + y) * width * 4;
            for (int x = 0; x < size; x++)
            {
                int i = rowOff + (x0 + x) * 4;
                double lum = (0.299 * bgra[i + 2] + 0.587 * bgra[i + 1] + 0.114 * bgra[i]) / 255.0;
                double v = invert
                    ? Math.Max(0.0, (avgL - lum) - 0.10)
                    : Math.Max(0.0, (lum - avgL) - 0.08);
                vals[y * size + x] = v;
                if (v > 0.04)
                {
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
        }

        if (maxX - minX < 4 || maxY - minY < 4)
            return null;
        return NormalizeGrid(vals, size, minX, minY, maxX - minX + 1, maxY - minY + 1);
    }

    private static IReadOnlyList<(string Id, double[] Vector)> LoadTemplates()
    {
        var list = new List<(string, double[])>();
        foreach (var rune in RuneshapeCatalog.BuiltIn.Runes)
        {
            try
            {
                using var stream = OpenRuneIconStream(rune.Id);
                if (stream is null)
                    continue;
                var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                var frame = new FormatConvertedBitmap(decoder.Frames[0], PixelFormats.Bgra32, null, 0);
                int w = frame.PixelWidth;
                int h = frame.PixelHeight;
                var bgra = new byte[w * h * 4];
                frame.CopyPixels(bgra, w * 4, 0);

                if (BuildTemplateVector(bgra, w, h) is { } vec)
                    list.Add((rune.Id, vec));
            }
            catch (Exception ex)
            {
                Log.Warn($"룬 템플릿 로드 실패({rune.Id}): {ex.Message}");
            }
        }
        return list;
    }

    private static Stream? OpenRuneIconStream(string runeId)
    {
        // WPF 앱 실행 중에는 pack URI 리소스에서, 단위 테스트 등 Application.Current가 없을 때는 리소스 스트림에서 읽는다.
        if (Application.Current is not null)
        {
            var info = Application.GetResourceStream(new Uri(ViewModels.RuneshapeViewModel.RuneIconUri(runeId)));
            if (info is not null)
                return info.Stream;
        }
        var asm = typeof(RuneshapeScreenScanner).Assembly;
        var gName = asm.GetName().Name + ".g.resources";
        using var gStream = asm.GetManifestResourceStream(gName);
        if (gStream is null)
            return null;
        var targetKey = $"assets/runes/{runeId.ToLowerInvariant()}.png";
        using var reader = new System.Resources.ResourceReader(gStream);
        foreach (System.Collections.DictionaryEntry entry in reader)
        {
            if (entry.Key is string key && key.Equals(targetKey, StringComparison.OrdinalIgnoreCase) && entry.Value is Stream s)
            {
                var ms = new MemoryStream();
                s.CopyTo(ms);
                ms.Position = 0;
                return ms;
            }
        }
        return null;
    }

    private static double[]? BuildTemplateVector(byte[] bgra, int w, int h)
    {
        var vals = new double[w * h];
        int minX = w, maxX = 0, minY = h, maxY = 0;
        for (int y = 0; y < h; y++)
        {
            int rowOff = y * w * 4;
            for (int x = 0; x < w; x++)
            {
                int i = rowOff + x * 4;
                double a = bgra[i + 3] / 255.0;
                double lum = (0.299 * bgra[i + 2] + 0.587 * bgra[i + 1] + 0.114 * bgra[i]) / 255.0;
                // 파란 발광 후광은 빼고 밝은 중심 획만 남긴다.
                double v = a > 0.5 && lum > 0.55 ? lum * a : 0.0;
                vals[y * w + x] = v;
                if (v > 0)
                {
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
        }
        if (maxX <= minX || maxY <= minY)
            return null;
        return NormalizeGrid(vals, w, minX, minY, maxX - minX + 1, maxY - minY + 1);
    }

    private static double[] NormalizeGrid(double[] vals, int stride, int x0, int y0, int w, int h)
    {
        var g = new double[GridSize * GridSize];
        for (int gy = 0; gy < GridSize; gy++)
        {
            int py = y0 + (int)Math.Floor((gy + 0.5) * h / GridSize);
            for (int gx = 0; gx < GridSize; gx++)
            {
                int px = x0 + (int)Math.Floor((gx + 0.5) * w / GridSize);
                g[gy * GridSize + gx] = vals[py * stride + px];
            }
        }
        double mean = g.Average();
        double sq = 0;
        for (int i = 0; i < g.Length; i++)
        {
            g[i] -= mean;
            sq += g[i] * g[i];
        }
        double norm = Math.Sqrt(sq);
        if (norm > 1e-6)
            for (int i = 0; i < g.Length; i++)
                g[i] /= norm;
        return g;
    }

    private static double Dot(double[] a, double[] b)
    {
        double sum = 0;
        for (int i = 0; i < a.Length; i++)
            sum += a[i] * b[i];
        return sum;
    }
}
