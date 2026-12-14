using System.Text.Json;
using DeadlockScout.Ocr.Abstractions;

namespace DeadlockScout.Ocr;

/// <summary>
/// One character cut out of a HUD box, normalised so the same glyph matches at any size: its ink sampled onto a
/// <see cref="GlyphSegmenter.GridW"/>×<see cref="GlyphSegmenter.GridH"/> grid (the share of each cell that is ink), plus
/// where it sits on the line, which tells "," and "." apart from the digits and from each other.
/// </summary>
/// <param name="Grid">Ink coverage per cell, 0–1, row by row.</param>
/// <param name="Height">The glyph's height over the line's (the tallest glyph's): 1 for a digit, small for "." and ",".</param>
/// <param name="Middle">Where its vertical middle sits on the line, 0 at the top and 1 at the bottom.</param>
/// <param name="Aspect">Width over height.</param>
public sealed record GlyphShape(float[] Grid, float Height, float Middle, float Aspect);

/// <summary>
/// Cuts a HUD crop into glyphs: the ink (whichever of light and dark covers less of the box, the HUD drawing light
/// digits on dark), split at columns without ink. A digit pair that touches would come out as one glyph, which then
/// matches nothing, and the read falls back to Windows OCR. Specks of a few pixels are dropped. Pure.
/// </summary>
public static class GlyphSegmenter
{
    public const int GridW = 8, GridH = 12;
    /// <summary>Glyphs with fewer ink pixels than this are noise.</summary>
    public const int MinInk = 3;

    public static IReadOnlyList<GlyphShape> Segment(CapturedFrame crop) => SegmentWithBounds(crop).Select(g => g.Shape).ToList();

    /// <summary>The glyphs with the columns each one spans in the crop, left to right.</summary>
    public static IReadOnlyList<(GlyphShape Shape, int X0, int X1)> SegmentWithBounds(CapturedFrame crop)
    {
        int w = crop.Width, h = crop.Height;
        if (w <= 0 || h <= 0 || crop.Stride < w * 4 || crop.Bgra.Length < (long)crop.Stride * (h - 1) + w * 4)
            return Array.Empty<(GlyphShape, int, int)>();
        var ink = Ink(crop);

        // Columns with any ink, grouped into runs: one run per glyph.
        var runs = new List<(int X0, int X1)>();
        int start = -1;
        for (int x = 0; x <= w; x++)
        {
            bool any = false;
            if (x < w) for (int y = 0; y < h && !any; y++) any = ink[y * w + x];
            if (any && start < 0) start = x;
            else if (!any && start >= 0) { runs.Add((start, x - 1)); start = -1; }
        }

        var boxes = new List<(int X0, int X1, int Y0, int Y1)>();
        foreach (var (x0, x1) in runs)
            if (Bounds(ink, w, h, x0, x1) is { } b) boxes.Add(b);
        if (boxes.Count == 0) return Array.Empty<(GlyphShape, int, int)>();
        SplitTouching(ink, w, h, boxes);
        // Cutting a wide, faint shape can leave pieces too small to keep, and so nothing at all (2.0.1: it threw and the
        // OCR reader stopped for the rest of the match, 16 matches of 18 on Dec 13).
        if (boxes.Count == 0) return Array.Empty<(GlyphShape, int, int)>();

        int lineTop = boxes.Min(b => b.Y0), lineBottom = boxes.Max(b => b.Y1);
        double lineHeight = Math.Max(1, lineBottom - lineTop + 1);
        double tallest = boxes.Max(b => b.Y1 - b.Y0 + 1);
        return boxes.Select(b =>
        {
            int gw = b.X1 - b.X0 + 1, gh = b.Y1 - b.Y0 + 1;
            // Each pixel adds the share of itself that falls in each cell, so the grid does not jump with the glyph's size.
            var grid = new float[GridW * GridH];
            double cw = gw / (double)GridW, ch = gh / (double)GridH;
            for (int y = b.Y0; y <= b.Y1; y++)
                for (int x = b.X0; x <= b.X1; x++)
                {
                    if (!ink[y * w + x]) continue;
                    double px0 = (x - b.X0) / cw, px1 = (x - b.X0 + 1) / cw, py0 = (y - b.Y0) / ch, py1 = (y - b.Y0 + 1) / ch;
                    for (int cy = (int)py0; cy < Math.Min(GridH, (int)Math.Ceiling(py1)); cy++)
                    {
                        double oy = Math.Min(py1, cy + 1) - Math.Max(py0, cy);
                        if (oy <= 0) continue;
                        for (int cx = (int)px0; cx < Math.Min(GridW, (int)Math.Ceiling(px1)); cx++)
                        {
                            double ox = Math.Min(px1, cx + 1) - Math.Max(px0, cx);
                            if (ox > 0) grid[cy * GridW + cx] += (float)(ox * oy);
                        }
                    }
                }
            for (int i = 0; i < grid.Length; i++) grid[i] = Math.Min(1f, grid[i]); // a cell's coverage, 0–1
            float middle = (float)(((b.Y0 + b.Y1) / 2.0 - lineTop) / lineHeight);
            return (new GlyphShape(grid, (float)(gh / tallest), middle, (float)gw / gh), b.X0, b.X1);
        }).ToList();
    }

    /// <summary>A shape wider than this share of the line's height is two (or more) characters that touch.</summary>
    public const double SplitAspect = 1.15;
    /// <summary>A digit's width over the line's height, for cutting a touching run evenly when it has no thin column.</summary>
    public const double DigitAspect = 0.72;
    /// <summary>The column a touching pair is cut at holds at most this share of the shape's fullest column.</summary>
    public const double SplitThinness = 0.6;

    private static (int X0, int X1, int Y0, int Y1)? Bounds(bool[] ink, int w, int h, int x0, int x1)
    {
        int y0 = h, y1 = -1, count = 0;
        for (int y = 0; y < h; y++)
            for (int x = x0; x <= x1; x++)
                if (ink[y * w + x]) { count++; y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
        return count >= MinInk ? (x0, x1, y0, y1) : null;
    }

    /// <summary>
    /// Cuts shapes that are two characters touching (1.0.5): at a small HUD the clock's digits share a column of pixels
    /// ("8:53" cut into "8", ":" and "53" on a 17 px clock, Nov 25), so no box read and nothing was learned. A shape
    /// wider than <see cref="SplitAspect"/> of the line's height is cut at its thinnest column near its middle, when that
    /// column is thin (<see cref="SplitThinness"/>); the soul icon, about as wide as it is tall, is never that wide.
    /// </summary>
    private static void SplitTouching(bool[] ink, int w, int h, List<(int X0, int X1, int Y0, int Y1)> boxes)
    {
        double line = boxes.Max(b => b.Y1 - b.Y0 + 1);
        var whole = new HashSet<int>(); // left edges of wide shapes that turned out to be one (an icon)
        for (int pass = 0; pass < 12; pass++)
        {
            int i = boxes.FindIndex(b => b.X1 - b.X0 + 1 > SplitAspect * line && !whole.Contains(b.X0));
            if (i < 0) return;
            var b = boxes[i];
            int width = b.X1 - b.X0 + 1;
            var column = new int[width];
            for (int x = b.X0; x <= b.X1; x++)
                for (int y = b.Y0; y <= b.Y1; y++)
                    if (ink[y * w + x]) column[x - b.X0]++;
            int from = (int)Math.Ceiling(width * 0.3), to = (int)Math.Floor(width * 0.7);
            int cut = -1;
            for (int c = from; c <= to; c++)
                if (cut < 0 || column[c] < column[cut] || (column[c] == column[cut] && Math.Abs(c - width / 2.0) < Math.Abs(cut - width / 2.0))) cut = c;
            boxes.RemoveAt(i);
            if (cut > 0 && column[cut] <= SplitThinness * column.Max())
            {
                if (Bounds(ink, w, h, b.X0 + cut, b.X1) is { } right) boxes.Insert(i, right);
                if (Bounds(ink, w, h, b.X0, b.X0 + cut - 1) is { } left) boxes.Insert(i, left);
                continue;
            }
            // No thin column (two 8s touch along a whole edge): cut it evenly into as many digit widths as it holds.
            int parts = Math.Max(2, (int)Math.Round(width / (DigitAspect * line)));
            var pieces = new List<(int X0, int X1, int Y0, int Y1)>();
            for (int p = 0; p < parts; p++)
            {
                int x0 = b.X0 + width * p / parts, x1 = b.X0 + width * (p + 1) / parts - 1;
                if (Bounds(ink, w, h, x0, x1) is { } piece) pieces.Add(piece);
            }
            boxes.InsertRange(i, pieces);
            foreach (var piece in pieces) whole.Add(piece.X0); // cut by width: not cut again
        }
    }

    /// <summary>Which pixels are ink: Otsu's threshold on luminance, ink being the side with fewer pixels.</summary>
    internal static bool[] Ink(CapturedFrame crop)
    {
        int w = crop.Width, h = crop.Height;
        var src = crop.Bgra.Span;
        var lum = new byte[w * h];
        var histogram = new int[256];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * crop.Stride + x * 4;
                byte l = (byte)((src[i + 2] * 299 + src[i + 1] * 587 + src[i] * 114) / 1000);
                lum[y * w + x] = l;
                histogram[l]++;
            }
        int threshold = Otsu(histogram, w * h);
        int above = 0;
        for (int v = threshold + 1; v < 256; v++) above += histogram[v];
        bool lightInk = above <= w * h - above;
        var ink = new bool[w * h];
        for (int i = 0; i < ink.Length; i++) ink[i] = lightInk ? lum[i] > threshold : lum[i] <= threshold;
        return ink;
    }

    private static int Otsu(int[] histogram, int total)
    {
        double sum = 0;
        for (int v = 0; v < 256; v++) sum += v * (double)histogram[v];
        double sumB = 0, best = -1;
        int wB = 0, threshold = 127;
        for (int v = 0; v < 256; v++)
        {
            wB += histogram[v];
            if (wB == 0) continue;
            int wF = total - wB;
            if (wF == 0) break;
            sumB += v * (double)histogram[v];
            double mB = sumB / wB, mF = (sum - sumB) / wF;
            double between = (double)wB * wF * (mB - mF) * (mB - mF);
            if (between > best) { best = between; threshold = v; }
        }
        return threshold;
    }
}

/// <summary>
/// The glyph templates learned for the HUD's font, and reading with them. A box is read only when every glyph in it
/// matches a template clearly (close to one character and not about as close to another); otherwise <see cref="Read"/>
/// returns null and the caller asks Windows OCR. Templates are learned from boxes whose text is already known (a clean,
/// steady Windows OCR reading in the calibration tool): when the box cuts into exactly as many glyphs as the text has
/// characters, each glyph is kept under its character, a few samples each. Pure apart from its own state; saved and
/// loaded as JSON.
/// </summary>
public sealed class GlyphSet
{
    /// <summary>The characters the HUD's souls count and clock use.</summary>
    public const string Alphabet = "0123456789:.,k";
    /// <summary>Samples kept per character; the oldest goes when a new one comes.</summary>
    public const int SamplesPerChar = 6;
    /// <summary>
    /// The farthest a glyph may be from its best template and still be read. On the synthetic font a glyph is about
    /// 0.01 from its own template at any size and at least 0.14 from any other character (0 and 8 are the nearest pair).
    /// </summary>
    public const float MaxDistance = 0.12f;
    /// <summary>How much nearer the best character must be than the next best different one.</summary>
    public const float MinMargin = 0.04f;

    private readonly Dictionary<char, List<GlyphShape>> _templates = new();
    private readonly object _gate = new();
    private GlyphShape? _iconCandidate;
    private int _iconVotes;

    /// <summary>Readings in a row that must show the same extra glyph on the left before it is taken for an icon.</summary>
    public const int IconVotes = 3;

    /// <summary>
    /// The icon drawn left of the number (the souls count's soul icon), once learned: a glyph that sat left of the text
    /// in <see cref="IconVotes"/> readings whose text did not include it. It is cut off before every read, so the box no
    /// longer has to start exactly after it. Null until learned.
    /// </summary>
    public GlyphShape? Icon { get; private set; }

    /// <summary>The characters learned so far, in alphabet order.</summary>
    public string Known { get { lock (_gate) return new string(Alphabet.Where(_templates.ContainsKey).ToArray()); } }

    /// <summary>Whether all ten digits are known, so a souls count or a clock can be read without Windows OCR.</summary>
    public bool HasAllDigits { get { lock (_gate) return "0123456789".All(_templates.ContainsKey); } }

    /// <summary>
    /// Learns the glyphs in <paramref name="crop"/> as the characters of <paramref name="text"/> (spaces ignored).
    /// False, learning nothing, when the text has a character outside <see cref="Alphabet"/> or the box does not cut
    /// into one glyph per character (something besides the text is in it).
    /// </summary>
    public bool Learn(CapturedFrame crop, string text)
    {
        var chars = text.Where(c => !char.IsWhiteSpace(c)).ToArray();
        if (chars.Length == 0 || chars.Any(c => !Alphabet.Contains(c))) return false;
        var glyphs = GlyphSegmenter.Segment(crop);
        if (glyphs.Count != chars.Length) return false;
        lock (_gate)
        {
            for (int i = 0; i < chars.Length; i++)
            {
                var list = _templates.TryGetValue(chars[i], out var l) ? l : _templates[chars[i]] = new();
                list.Add(glyphs[i]);
                if (list.Count > SamplesPerChar) list.RemoveAt(0);
            }
        }
        return true;
    }

    /// <summary>
    /// Learns a box the way a reading gives it: notes an extra glyph left of the text as a possible icon
    /// (<see cref="ObserveLeading"/>), cuts the icon off once it is known, and learns the rest; characters outside the
    /// alphabet in <paramref name="text"/> (the icon read as "$") are left out. True when glyphs were learned.
    /// </summary>
    public bool LearnBox(CapturedFrame crop, string text)
    {
        var clean = new string(text.Where(c => Alphabet.Contains(c)).ToArray());
        if (clean.Length == 0) return false;
        ObserveLeading(crop, clean);
        return Learn(TrimIcon(crop), clean);
    }

    /// <summary>
    /// One reading's evidence for an icon: the box holds exactly one glyph more than <paramref name="text"/> has
    /// characters, so the leftmost one is not part of it. The same shape <see cref="IconVotes"/> times in a row makes it
    /// the <see cref="Icon"/>. True when this reading confirmed it.
    /// </summary>
    public bool ObserveLeading(CapturedFrame crop, string text)
    {
        var chars = text.Count(c => !char.IsWhiteSpace(c));
        var glyphs = GlyphSegmenter.Segment(crop);
        lock (_gate)
        {
            if (Icon is not null || chars == 0 || glyphs.Count != chars + 1) return false;
            var lead = glyphs[0];
            // A character the set already knows is a digit the reading left out, never the icon.
            if (_templates.Values.Any(samples => samples.Any(t => Distance(lead, t) <= MaxDistance))) { _iconCandidate = null; _iconVotes = 0; return false; }
            if (_iconCandidate is { } c && Distance(c, lead) <= MaxDistance) _iconVotes++;
            else { _iconCandidate = lead; _iconVotes = 1; }
            if (_iconVotes < IconVotes) return false;
            Icon = _iconCandidate;
            return true;
        }
    }

    /// <summary>The columns of the icon at the left of <paramref name="crop"/>, when it is there and known.</summary>
    public (int X0, int X1, int NextX0)? IconSpan(CapturedFrame crop)
    {
        var icon = Icon;
        if (icon is null) return null;
        var segs = GlyphSegmenter.SegmentWithBounds(crop);
        if (segs.Count < 2) return null;
        float toIcon = Distance(segs[0].Shape, icon);
        if (toIcon > MaxDistance) return null;
        lock (_gate)
            foreach (var samples in _templates.Values)
                if (samples.Any(t => Distance(segs[0].Shape, t) <= toIcon)) return null; // as near a character: a digit, not the icon
        return (segs[0].X0, segs[0].X1, segs[1].X0);
    }

    /// <summary><paramref name="crop"/> without the icon at its left, when it is there and known; else as it is.</summary>
    public CapturedFrame TrimIcon(CapturedFrame crop)
    {
        if (IconSpan(crop) is not { } span) return crop;
        int x0 = Math.Max(span.X1 + 1, span.NextX0 - SoulsLine.Pad);
        return SoulsLine.Cut(crop, x0, crop.Width - 1, 0, crop.Height - 1);
    }

    /// <summary>How many glyphs the last <see cref="Read"/> cut its box into (for saying why a read fell back).</summary>
    public int LastShapes { get; private set; }
    /// <summary>Whether the last <see cref="Read"/> failed on a glyph that matched no character clearly (rather than an empty box).</summary>
    public bool LastUnclear { get; private set; }

    /// <summary>The box's text, or null when any glyph is not clearly one learned character (or the box is empty).</summary>
    public string? Read(CapturedFrame crop)
    {
        var glyphs = GlyphSegmenter.Segment(TrimIcon(crop));
        LastShapes = glyphs.Count;
        LastUnclear = false;
        if (glyphs.Count == 0) return null;
        var text = new char[glyphs.Count];
        lock (_gate)
        {
            if (_templates.Count == 0) return null;
            for (int i = 0; i < glyphs.Count; i++)
            {
                char best = '\0';
                float bestD = float.MaxValue, secondD = float.MaxValue;
                foreach (var (c, samples) in _templates)
                {
                    float d = samples.Min(t => Distance(glyphs[i], t));
                    if (d < bestD) { if (best != c) secondD = bestD; bestD = d; best = c; }
                    else if (d < secondD) secondD = d;
                }
                if (bestD > MaxDistance || secondD - bestD < MinMargin) { LastUnclear = true; return null; }
                text[i] = best;
            }
        }
        return new string(text);
    }

    /// <summary>
    /// How unlike two glyphs are: the mean difference of their ink grids, plus their difference in height and place on
    /// the line (so "." and "," never pass for digits), and a little for shape.
    /// </summary>
    public static float Distance(GlyphShape a, GlyphShape b)
    {
        float grid = 0;
        for (int i = 0; i < a.Grid.Length; i++) grid += Math.Abs(a.Grid[i] - b.Grid[i]);
        grid /= a.Grid.Length;
        float aspect = Math.Abs(MathF.Log(Math.Max(0.05f, a.Aspect)) - MathF.Log(Math.Max(0.05f, b.Aspect)));
        return grid + 0.6f * Math.Abs(a.Height - b.Height) + 0.6f * Math.Abs(a.Middle - b.Middle) + 0.1f * aspect;
    }

    /// <summary>Forgets everything (the HUD font changed: recalibrate).</summary>
    public void Clear() { lock (_gate) { _templates.Clear(); Icon = null; _iconCandidate = null; _iconVotes = 0; } }

    /// <summary>Replaces this set's templates with <paramref name="other"/>'s.</summary>
    public void LoadFrom(GlyphSet other)
    {
        Dictionary<char, List<GlyphShape>> copy;
        GlyphShape? icon;
        lock (other._gate) { copy = other._templates.ToDictionary(kv => kv.Key, kv => kv.Value.ToList()); icon = other.Icon; }
        lock (_gate) { _templates.Clear(); foreach (var (k, v) in copy) _templates[k] = v; Icon = icon; }
    }

    private sealed record Saved(int Version, Dictionary<string, List<GlyphShape>> Templates, GlyphShape? Icon = null);

    public string ToJson()
    {
        lock (_gate)
            return JsonSerializer.Serialize(new Saved(1, _templates.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value), Icon));
    }

    /// <summary>A set from <see cref="ToJson"/>; empty when the text is missing, damaged or from another version.</summary>
    public static GlyphSet FromJson(string? json)
    {
        var set = new GlyphSet();
        if (string.IsNullOrWhiteSpace(json)) return set;
        try
        {
            var saved = JsonSerializer.Deserialize<Saved>(json);
            if (saved is not { Version: 1, Templates: not null }) return set;
            foreach (var (key, samples) in saved.Templates)
            {
                if (key.Length != 1 || !Alphabet.Contains(key[0]) || samples is null) continue;
                var valid = samples.Where(s => s?.Grid is { Length: GlyphSegmenter.GridW * GlyphSegmenter.GridH }).TakeLast(SamplesPerChar).ToList();
                if (valid.Count > 0) set._templates[key[0]] = valid;
            }
            if (saved.Icon?.Grid is { Length: GlyphSegmenter.GridW * GlyphSegmenter.GridH }) set.Icon = saved.Icon;
        }
        catch (JsonException) { }
        return set;
    }
}

/// <summary>
/// One <see cref="GlyphSet"/> per HUD box: the match clock and the souls count are drawn in different fonts, so each is
/// learned and read with its own templates. Saved as one JSON file (version 2). A version 1 file held both fonts mixed
/// in one set and is not carried over: each box learns again.
/// </summary>
public sealed class GlyphBook
{
    public GlyphSet Souls { get; } = new();
    public GlyphSet Clock { get; } = new();

    public GlyphSet For(OcrField field) => field == OcrField.Clock ? Clock : Souls;

    private sealed record Saved(int Version, JsonElement? Souls, JsonElement? Clock);

    public string ToJson() =>
        JsonSerializer.Serialize(new Saved(2, JsonDocument.Parse(Souls.ToJson()).RootElement, JsonDocument.Parse(Clock.ToJson()).RootElement));

    /// <summary>A book from <see cref="ToJson"/>; empty for a missing, damaged or version 1 file.</summary>
    public static GlyphBook FromJson(string? json) => FromJson(json, out _);

    /// <param name="mixed">True when the text was a version 1 file (both fonts in one set), which is dropped.</param>
    public static GlyphBook FromJson(string? json, out bool mixed)
    {
        mixed = false;
        var book = new GlyphBook();
        if (string.IsNullOrWhiteSpace(json)) return book;
        try
        {
            var saved = JsonSerializer.Deserialize<Saved>(json);
            if (saved?.Version == 1) { mixed = true; return book; }
            if (saved is not { Version: 2 }) return book;
            if (saved.Souls is { } souls) book.Souls.LoadFrom(GlyphSet.FromJson(souls.GetRawText()));
            if (saved.Clock is { } clock) book.Clock.LoadFrom(GlyphSet.FromJson(clock.GetRawText()));
        }
        catch (JsonException) { }
        return book;
    }
}

/// <summary>
/// The OCR engine the soul source uses: the glyph reader first, with the templates of the box being read, once they
/// know every digit, and Windows OCR (the <see cref="Fallback"/>) for any box they cannot read clearly. While the glyphs
/// keep reading, Windows OCR is never asked, so its engine never loads. Counts both per box, and says when most recent
/// reads of a box fell back, which means the HUD's font changed and that box should be taught again.
/// <para>
/// It also learns during a match (<see cref="LearnFromReading"/>): a box whose templates still miss a character it
/// read is taught from the soul source's checked readings, since the souls count shows its digits only as souls change.
/// </para>
/// </summary>
public sealed class GlyphOcrEngine : IOcrEngine
{
    /// <summary>How many recent reads of a box the fallback share is taken over.</summary>
    public const int RecentReads = 60;

    private readonly GlyphBook _book;
    private readonly Func<bool> _enabled;
    private readonly Dictionary<OcrField, Queue<bool>> _recent = new() { [OcrField.Souls] = new(), [OcrField.Clock] = new() };
    private readonly Dictionary<OcrField, (long Glyph, long Fallback)> _counts = new() { [OcrField.Souls] = (0, 0), [OcrField.Clock] = (0, 0) };
    private readonly Dictionary<OcrField, string> _lastMiss = new();
    private readonly object _gate = new();

    public GlyphOcrEngine(GlyphBook book, IOcrEngine fallback, Func<bool>? enabled = null)
    {
        _book = book;
        Fallback = fallback;
        _enabled = enabled ?? (() => true);
    }

    public IOcrEngine Fallback { get; }
    public GlyphBook Glyphs => _book;

    /// <summary>Raised after a reading taught a box something new, so the templates can be saved.</summary>
    public event Action<OcrField>? Learned;

    /// <summary>Whether a box's glyphs are tried at all: switched on and every digit of that box learned.</summary>
    public bool Active(OcrField field) => _enabled() && _book.For(field).HasAllDigits;
    public bool GlyphsActive => Active(OcrField.Souls) || Active(OcrField.Clock);

    public string Name => GlyphsActive ? $"glyph reader, {Fallback.Name} as fallback" : Fallback.Name;
    public bool IsAvailable => GlyphsActive || Fallback.IsAvailable;

    /// <summary>Reads the glyphs answered, and reads that went to <see cref="Fallback"/> while they were active, both boxes.</summary>
    public long GlyphReads { get { lock (_gate) return _counts.Values.Sum(c => c.Glyph); } }
    public long FallbackReads { get { lock (_gate) return _counts.Values.Sum(c => c.Fallback); } }

    /// <summary>Most of the last <see cref="RecentReads"/> reads of a box fell back: its glyphs no longer match the HUD.</summary>
    public bool NeedsRecalibration => Stale(OcrField.Souls) || Stale(OcrField.Clock);

    private bool Stale(OcrField field)
    {
        lock (_gate) { var q = _recent[field]; return q.Count >= RecentReads && q.Count(r => !r) > RecentReads / 2; }
    }

    /// <summary>Without a box named, nothing is known about its font: Windows OCR reads it.</summary>
    public Task<string?> RecognizeAsync(CapturedFrame region, CancellationToken ct)
        => Fallback.IsAvailable ? Fallback.RecognizeAsync(region, ct) : Task.FromResult<string?>(null);

    public async Task<string?> RecognizeAsync(CapturedFrame region, OcrField field, CancellationToken ct)
    {
        // The icon left of the number (once learned) is cut off before either engine reads the box.
        region = _book.For(field).TrimIcon(region);
        if (Active(field))
        {
            var text = _book.For(field).Read(region);
            lock (_gate)
            {
                var (g, f) = _counts[field];
                _counts[field] = text is not null ? (g + 1, f) : (g, f + 1);
                var q = _recent[field];
                q.Enqueue(text is not null);
                while (q.Count > RecentReads) q.Dequeue();
            }
            if (text is not null) return text;
            var set = _book.For(field);
            int shapes = set.LastShapes;
            bool unclear = set.LastUnclear;
            var fallback = Fallback.IsAvailable ? await Fallback.RecognizeAsync(region, ct).ConfigureAwait(false) : null;
            if (MissReason(field, shapes, unclear, fallback) is { } reason) lock (_gate) _lastMiss[field] = reason;
            return fallback;
        }
        return Fallback.IsAvailable ? await Fallback.RecognizeAsync(region, ct).ConfigureAwait(false) : null;
    }

    /// <summary>
    /// Why the glyphs could not read a box that Windows OCR then read (1.0.1, for Diagnostics): the box cut into more or
    /// fewer shapes than the reading has characters (something else is in the box, or digits touch), or a shape matched
    /// no learned character clearly (the font changed). Null when Windows OCR read nothing either (no HUD on screen).
    /// </summary>
    public static string? MissReason(OcrField field, int shapes, bool unclear, string? fallback)
    {
        var chars = new string((fallback ?? "").Where(c => GlyphSet.Alphabet.Contains(c)).ToArray());
        if (chars.Length == 0) return null;
        string what = field == OcrField.Clock ? "clock" : "count";
        if (shapes > chars.Length)
            return $"the box cuts into {shapes} shapes where Windows OCR reads {chars.Length} characters (“{chars}”): " +
                   $"something besides the {what} is in it, so draw it tighter (or press Find the boxes for me)";
        if (shapes < chars.Length)
            return $"the box cuts into {shapes} shape{(shapes == 1 ? "" : "s")} where Windows OCR reads {chars.Length} characters (“{chars}”): " +
                   $"characters touch at this size; a larger game window or HUD scale helps";
        return unclear ? $"a character of “{chars}” matched no learned glyph clearly: teach this box again" : null;
    }

    /// <summary>Words are never glyphs: straight to Windows OCR, kept out of the glyph statistics.</summary>
    public Task<string?> RecognizeWordsAsync(CapturedFrame region, CancellationToken ct)
        => Fallback.IsAvailable ? Fallback.RecognizeWordsAsync(region, ct) : Task.FromResult<string?>(null);

    /// <summary>
    /// Teaches a box from a reading the soul source checked (its clock followed the game clock, its souls moved
    /// plausibly), but only while that box's templates miss a character of it: once they know them all, they are left
    /// as learned, so a misread that passed the checks cannot slowly teach them wrong. True when something was learned.
    /// </summary>
    public bool LearnFromReading(OcrField field, CapturedFrame region, string? text)
    {
        if (!_enabled() || string.IsNullOrWhiteSpace(text)) return false;
        var set = _book.For(field);
        var clean = new string(text.Where(c => GlyphSet.Alphabet.Contains(c)).ToArray());
        if (clean.Length == 0) return false;
        // An icon left of the number is learned even once every character is known: it is what keeps them from reading.
        bool icon = set.ObserveLeading(region, clean);
        var known = set.Known;
        bool learned = !clean.All(c => known.Contains(c)) && set.Learn(set.TrimIcon(region), clean);
        if (icon || learned) Learned?.Invoke(field);
        return icon || learned;
    }

    /// <summary>"clock: ready · 96% of reads; souls: learning, knows 7 of 10 digits" for Diagnostics.</summary>
    public string Status
    {
        get
        {
            if (!_enabled()) return "off";
            return $"clock: {StatusOf(OcrField.Clock)}; souls: {StatusOf(OcrField.Souls)}";
        }
    }

    private string StatusOf(OcrField field)
    {
        int digits = _book.For(field).Known.Count(char.IsDigit);
        if (digits < 10)
            return field == OcrField.Clock
                ? $"learning, knows {digits} of 10 digits (calibration tool: keep the clock box selected while it ticks)"
                : $"learning, knows {digits} of 10 digits (it learns as your souls change in a match, or in the calibration tool)";
        long glyph, all;
        string? miss;
        int recent, recentGlyph;
        lock (_gate)
        {
            var c = _counts[field]; glyph = c.Glyph; all = c.Glyph + c.Fallback;
            miss = _lastMiss.GetValueOrDefault(field);
            recent = _recent[field].Count; recentGlyph = _recent[field].Count(r => r);
        }
        string share = all == 0 ? "no reads yet" : $"{(double)glyph / all:P0} of reads, Windows OCR for the rest";
        if (!Stale(field)) return $"ready · {share}" + (miss is not null && glyph < all ? $" (last miss: {miss})" : "");
        return $"{share}; only {recentGlyph} of the last {recent} were the glyphs'" +
               (miss is not null ? $": {miss}" : ", teach it again in the calibration tool");
    }
}
