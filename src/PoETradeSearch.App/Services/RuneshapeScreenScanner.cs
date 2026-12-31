using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PoETradeSearch.App.Native;
using PoETradeSearch.Core.Data;

namespace PoETradeSearch.App.Services;

/// <summary>화면 왼쪽 '룬형태 조합' 패널에서 인식한 룬 하나.</summary>
public sealed record ScannedRuneTile(string RuneId, double Confidence);

/// <summary>패널에서 인식한 조합 한 줄. 내장 목록에 같은 룬 순서가 없으면 <see cref="Recipes"/>가 비어 있다.</summary>
public sealed record ScannedRecipeRow(IReadOnlyList<ScannedRuneTile> Tiles, IReadOnlyList<RuneshapeRecipe> Recipes);

/// <summary>화면 캡처 인식 결과(패널에 보이는 순서대로).</summary>
public sealed record RuneshapeScanResult(IReadOnlyList<ScannedRecipeRow> Rows)
{
    public static RuneshapeScanResult Empty { get; } = new([]);
}

/// <summary>
/// PoE2 화면 왼쪽의 '룬형태 조합' 패널을 캡처해, 줄마다 룬 아이콘을 내장 33종과 비교하고 조합식을 찾는다.
/// <para>
/// 룬 색은 종류마다 정해져 있다(보통 검정, 희귀 보라, 풍요 노랑, 지혜 은색). 보유 여부가 아니므로 색은 무시하고 모양만 본다.
/// 룬이 6개 이상이면 보상 이름이 아랫줄로 내려가 줄 높이가 달라지므로, 줄 위치는 고정하지 않고 훑어서 찾는다.
/// </para>
/// </summary>
public static class RuneshapeScreenScanner
{
    // 아래 좌표는 모두 창 높이 1080 기준이다. PoE2 UI는 창 높이에 비례하므로 캡처를 이 크기로 바꿔서 비교한다.
    private const double ReferenceHeight = 1080;
    private const double FirstTileX = 72;
    private const double TileStep = 40.5;
    private const int MaxTiles = 10;
    private const int FirstRowY = 150;
    private const int MinRowGap = 38;

    /// <summary>한 칸에서 비교하는 영역(테두리 장식은 뺀다)과, 아이콘 파일(여백 포함)이 게임 칸에 그려지는 크기.</summary>
    private const int PatchSize = 27;
    private const int GlyphSize = 36;
    private const int CornerCut = 4;

    /// <summary>줄 후보로 볼 앞 두 칸의 최소 평균 점수.</summary>
    private const double MinRowStartScore = 0.45;
    /// <summary>한 칸을 룬으로 볼 최소 점수. 보상 이름이 길어 룬 바로 옆까지 온 글자를 가려낸다.</summary>
    private const double MinTileScore = 0.40;
    private const double MinRowScore = 0.55;
    /// <summary>조합식 점수가 칸별 최고점 평균보다 이만큼 넘게 낮으면 내장 목록에 없는 조합으로 본다.</summary>
    private const double MaxRecipeGap = 0.05;
    /// <summary>칸 가운데의 명암 편차(평균 밝기 대비). 룬이 있는 칸은 0.2 이상, 룬이 끝난 다음 칸은 0.08 이하다.</summary>
    private const double MinTileContrast = 0.13;

    /// <summary>은색 룬은 밝은 획 둘레에 어두운 외곽선이 있어서, 밝은 획만 따로도 비교한다.</summary>
    private const string SilverRune = "RemnantRuneWisdom";

    private sealed record Template(string Id, float[] Vector);

    private static readonly Lazy<IReadOnlyList<Template>> TemplatesLazy = new(LoadTemplates);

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

    /// <summary>창 왼쪽 위에서 시작하는 Top-Down BGRA 버퍼에서 '룬형태 조합' 패널의 줄들을 읽는다.</summary>
    public static RuneshapeScanResult ScanBgra(byte[] bgra, int width, int height, int clientHeight)
    {
        var templates = TemplatesLazy.Value;
        if (templates.Count == 0 || width <= 0 || height <= 0 || clientHeight <= 0)
            return RuneshapeScanResult.Empty;

        double toSource = clientHeight / ReferenceHeight;
        int w = (int)(width / toSource), h = (int)(height / toSource);
        var image = Resample(bgra, width, height, w, h, toSource);

        // 모든 조합은 룬이 2개 이상이므로, 앞 두 칸을 세로로 훑어 룬 모양과 가장 잘 맞는 자리(줄)를 찾는다.
        // 첫 룬이 흐린 희귀 룬이어도 둘째 룬이 받쳐 준다.
        var starts = new double[h];
        Parallel.For(FirstRowY, Math.Max(FirstRowY, h), y => starts[y] =
            (ScoreTile(image, w, h, 0, y, 0, templates).Max() + ScoreTile(image, w, h, 1, y, 0, templates).Max()) / 2);

        var rows = new List<ScannedRecipeRow>();
        for (int y = FirstRowY; y < h; y++)
        {
            if (starts[y] < MinRowStartScore || !IsPeak(starts, y))
                continue;
            if (ReadRow(image, w, h, y, templates) is not { } row)
                continue;
            rows.Add(row);
            y += MinRowGap - 1;
        }
        return new RuneshapeScanResult(rows);
    }

    private static bool IsPeak(double[] scores, int y)
    {
        for (int i = Math.Max(0, y - MinRowGap / 2); i <= Math.Min(scores.Length - 1, y + MinRowGap / 2); i++)
            if (scores[i] > scores[y])
                return false;
        return true;
    }

    private static ScannedRecipeRow? ReadRow(float[] image, int w, int h, int y, IReadOnlyList<Template> templates)
    {
        int count = 0;
        while (count < MaxTiles && TileContrast(image, w, h, count, y) >= MinTileContrast)
            count++;
        if (count < 2)
            return null;

        var columns = Enumerable.Range(0, count).Select(col => ScoreTile(image, w, h, col, y, 2, templates)).ToList();
        var index = templates.Select((t, i) => (t.Id, i)).ToDictionary(t => t.Id, t => t.i, StringComparer.Ordinal);
        double TileScore(RuneshapeRecipe recipe, int col) => index.TryGetValue(recipe.Runes[col], out var t) ? columns[col][t] : -1;

        // 채워진 칸 수와 룬 개수가 같은 조합식부터 본다. 더 짧은 조합식은 바로 다음 칸이 룬이 아닐 때(글자)만 인정해서,
        // 긴 조합을 앞부분이 같은 짧은 조합으로 잘못 읽지 않게 한다.
        for (int n = count; n >= 2; n--)
        {
            if (n < count && columns[n].Max() >= MinTileScore)
                break;
            // 칸마다 따로 고르지 않고 줄 전체가 가장 잘 맞는 조합식을 고른다. 흐린 칸이 있어도 나머지 칸으로 가려진다.
            var match = RuneshapeCatalog.BuiltIn.Recipes
                .Where(r => r.Runes.Count == n)
                .GroupBy(r => Enumerable.Range(0, n).Average(col => TileScore(r, col)))
                .MaxBy(g => g.Key);
            if (match is null || match.Key < MinRowScore || columns.Take(n).Average(c => c.Max()) - match.Key > MaxRecipeGap)
                continue;

            // 룬 순서가 같은 조합식(수호 룬·정신 룬 등)은 구별할 수 없으므로 모두 돌려준다.
            var recipes = match.ToList();
            return new ScannedRecipeRow(
                recipes[0].Runes.Select((id, col) => new ScannedRuneTile(id, TileScore(recipes[0], col))).ToList(), recipes);
        }

        var unknown = columns.TakeWhile(c => c.Max() >= MinTileScore)
            .Select(c => new ScannedRuneTile(templates[Array.IndexOf(c, c.Max())].Id, c.Max())).ToList();
        return unknown.Count >= 2 && unknown.Average(t => t.Confidence) >= MinRowScore ? new ScannedRecipeRow(unknown, []) : null;
    }

    private static double TileContrast(float[] image, int w, int h, int col, int cy)
    {
        const int half = 10;
        int cx = (int)Math.Round(FirstTileX + col * TileStep);
        if (cx + half >= w || cy + half >= h || cy < half)
            return 0;
        const int n = (2 * half + 1) * (2 * half + 1);
        double contrast = 0;
        // 노란 룬은 파랑에서만 바탕과 뚜렷이 다르므로 색마다 따로 본다.
        for (int c = 0; c < 3; c++)
        {
            double sum = 0, square = 0;
            for (int y = cy - half; y <= cy + half; y++)
            {
                for (int x = cx - half; x <= cx + half; x++)
                {
                    double v = image[(y * w + x) * 3 + c];
                    sum += v;
                    square += v * v;
                }
            }
            double mean = sum / n;
            if (mean >= 1)
                contrast = Math.Max(contrast, Math.Sqrt(Math.Max(0, square / n - mean * mean)) / mean);
        }
        return contrast;
    }

    /// <summary>한 칸을 룬마다 비교한 점수(-1~1). 위치가 조금 어긋나도 맞도록 몇 픽셀씩 옮겨 가며 가장 높은 값을 쓴다.</summary>
    private static double[] ScoreTile(float[] image, int w, int h, int col, int cy, int shiftY, IReadOnlyList<Template> templates)
    {
        var best = new double[templates.Count];
        Array.Fill(best, -1);
        int cx = (int)Math.Round(FirstTileX + col * TileStep);
        int silver = -1;
        for (int t = 0; t < templates.Count; t++)
            if (templates[t].Id == SilverRune)
                silver = t;
        for (int dy = -shiftY; dy <= shiftY; dy++)
        {
            for (int dx = -2; dx <= 2; dx++)
            {
                if (ExtractPatch(image, w, h, cx + dx, cy + dy, brightOnly: false) is not { } patch)
                    continue;
                for (int t = 0; t < templates.Count; t++)
                    best[t] = Math.Max(best[t], Dot(patch, templates[t].Vector));

                if (silver >= 0 && ExtractPatch(image, w, h, cx + dx, cy + dy, brightOnly: true) is { } bright)
                    best[silver] = Math.Max(best[silver], Dot(bright, templates[silver].Vector));
            }
        }
        return best;
    }

    /// <summary>
    /// 바탕색과 얼마나 다른지를 잉크로 보고(검정·보라·노랑 모두 같게) 정규화한다.
    /// <paramref name="brightOnly"/>면 바탕보다 밝은 획만 잉크로 본다.
    /// </summary>
    private static float[]? ExtractPatch(float[] image, int w, int h, int cx, int cy, bool brightOnly)
    {
        int x0 = cx - PatchSize / 2, y0 = cy - PatchSize / 2;
        if (x0 < 0 || y0 < 0 || x0 + PatchSize > w || y0 + PatchSize > h)
            return null;

        Span<float> background = stackalloc float[3];
        Span<float> values = stackalloc float[PatchSize * PatchSize];
        for (int c = 0; c < 3; c++)
        {
            for (int y = 0; y < PatchSize; y++)
                for (int x = 0; x < PatchSize; x++)
                    values[y * PatchSize + x] = image[((y0 + y) * w + x0 + x) * 3 + c];
            values.Sort();
            background[c] = values[values.Length / 2];
        }

        var ink = new float[PatchSize * PatchSize];
        for (int y = 0; y < PatchSize; y++)
        {
            for (int x = 0; x < PatchSize; x++)
            {
                int i = ((y0 + y) * w + x0 + x) * 3;
                float diff = 0;
                for (int c = 0; c < 3; c++)
                    diff = Math.Max(diff, brightOnly ? image[i + c] - background[c] : Math.Abs(image[i + c] - background[c]));
                ink[y * PatchSize + x] = Math.Min(diff, 90);
            }
        }
        return Normalize(ink);
    }

    /// <summary>BGRA를 영역 평균으로 w×h(1080 기준) BGR 실수 배열로 바꾼다.</summary>
    private static float[] Resample(byte[] bgra, int width, int height, int w, int h, double toSource)
    {
        // 확대할 때(1080 미만)도 매끄럽도록 최소 1픽셀 폭으로 평균한다.
        double span = Math.Max(1, toSource);
        (int From, float[] Weights)[] Axis(int count, int limit) => Enumerable.Range(0, count).Select(i =>
        {
            double center = (i + 0.5) * toSource, lo = Math.Max(0, center - span / 2), hi = Math.Min(limit, center + span / 2);
            int from = Math.Min((int)lo, limit - 1), to = Math.Min((int)Math.Ceiling(hi), limit);
            var weights = Enumerable.Range(from, Math.Max(1, to - from))
                .Select(p => (float)Math.Max(1e-6, Math.Min(hi, p + 1) - Math.Max(lo, p))).ToArray();
            float sum = weights.Sum();
            return (from, weights.Select(v => v / sum).ToArray());
        }).ToArray();

        var xs = Axis(w, width);
        var ys = Axis(h, height);
        var result = new float[w * h * 3];
        Parallel.For(0, h, y =>
        {
            var (fromY, weightsY) = ys[y];
            for (int x = 0; x < w; x++)
            {
                var (fromX, weightsX) = xs[x];
                float b = 0, g = 0, r = 0;
                for (int j = 0; j < weightsY.Length; j++)
                {
                    int i = ((fromY + j) * width + fromX) * 4;
                    for (int k = 0; k < weightsX.Length; k++, i += 4)
                    {
                        float weight = weightsY[j] * weightsX[k];
                        b += weight * bgra[i];
                        g += weight * bgra[i + 1];
                        r += weight * bgra[i + 2];
                    }
                }
                int o = (y * w + x) * 3;
                result[o] = b;
                result[o + 1] = g;
                result[o + 2] = r;
            }
        });
        return result;
    }

    private static IReadOnlyList<Template> LoadTemplates()
    {
        var list = new List<Template>();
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

                if (BuildTemplate(bgra, w, h) is { } vector)
                    list.Add(new Template(rune.Id, vector));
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

    /// <summary>아이콘에서 파란 후광을 뺀 밝은 획만 남겨, 게임 칸에 그려지는 크기로 줄인다.</summary>
    private static float[]? BuildTemplate(byte[] bgra, int w, int h)
    {
        var stroke = new byte[w * h * 4];
        for (int i = 0; i < stroke.Length; i += 4)
        {
            double lum = (0.299 * bgra[i + 2] + 0.587 * bgra[i + 1] + 0.114 * bgra[i]) / 255.0;
            byte v = bgra[i + 3] > 127 && lum > 0.55 ? (byte)255 : (byte)0;
            stroke[i] = stroke[i + 1] = stroke[i + 2] = v;
        }
        var glyph = Resample(stroke, w, h, GlyphSize, GlyphSize, (double)Math.Max(w, h) / GlyphSize);
        var patch = new float[PatchSize * PatchSize];
        int offset = (GlyphSize - PatchSize) / 2;
        for (int y = 0; y < PatchSize; y++)
            for (int x = 0; x < PatchSize; x++)
                patch[y * PatchSize + x] = glyph[((y + offset) * GlyphSize + x + offset) * 3];
        return Normalize(patch);
    }

    /// <summary>모서리(장식 테두리가 들어오는 자리)를 빼고 평균 0, 길이 1로 맞춘다.</summary>
    private static float[]? Normalize(float[] v)
    {
        float sum = 0;
        int count = 0;
        for (int i = 0; i < v.Length; i++)
        {
            if (IsCorner(i)) continue;
            sum += v[i];
            count++;
        }
        float mean = sum / count, square = 0;
        for (int i = 0; i < v.Length; i++)
        {
            v[i] = IsCorner(i) ? 0 : v[i] - mean;
            square += v[i] * v[i];
        }
        if (square < 1)
            return null;
        float norm = MathF.Sqrt(square);
        for (int i = 0; i < v.Length; i++)
            v[i] /= norm;
        return v;
    }

    private static bool IsCorner(int i)
    {
        int x = i % PatchSize, y = i / PatchSize;
        return (x < CornerCut || x >= PatchSize - CornerCut) && (y < CornerCut || y >= PatchSize - CornerCut);
    }

    private static float Dot(float[] a, float[] b)
    {
        var sum = Vector<float>.Zero;
        int i = 0;
        for (; i <= a.Length - Vector<float>.Count; i += Vector<float>.Count)
            sum += new Vector<float>(a, i) * new Vector<float>(b, i);
        float total = System.Numerics.Vector.Sum(sum);
        for (; i < a.Length; i++)
            total += a[i] * b[i];
        return total;
    }
}
