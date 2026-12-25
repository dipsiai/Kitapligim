using System.Text;

namespace PdfCekirdek;

/// <summary>
/// Aramada büyük/küçük harf ve Türkçe karakter farkını yok eden "sadeleştirme".
/// "IŞIK", "ışık" ve "isik" aynı şeye dönüşür; böylece klavyede Türkçe karakter olmadan da aranabilir.
/// Dönüşüm her zaman bire birdir (bir harf → bir harf): sadeleşmiş metindeki konum, asıl metindeki konumla aynıdır.
/// </summary>
public static class TextFold
{
    /// <summary>Kurallar değişirse artırılır; arama dizini baştan kurulur.</summary>
    public const int Version = 1;

    private static readonly char[] Map = BuildMap();

    private static char[] BuildMap()
    {
        var map = new char[char.MaxValue + 1];
        for (int i = 0; i < map.Length; i++)
        {
            char c = (char)i;
            map[i] = char.IsSurrogate(c) ? c : char.ToLowerInvariant(c);
        }
        // Latin harflerinde aksanı at: ç→c, ğ→g, ö→o, ş→s, ü→u, â→a, é→e ...
        for (int i = 0x00C0; i <= 0x024F; i++) StripAccent(map, i);
        for (int i = 0x1E00; i <= 0x1EFF; i++) StripAccent(map, i);
        map['\u0130'] = 'i';   // İ
        map['I'] = 'i';
        map['\u0131'] = 'i';   // ı
        return map;
    }

    private static void StripAccent(char[] map, int code)
    {
        string d = ((char)code).ToString().Normalize(NormalizationForm.FormD);
        if (d.Length > 1 && d[0] < 0x80 && char.IsLetter(d[0])) map[code] = char.ToLowerInvariant(d[0]);
    }

    public static string Fold(string s) =>
        string.Create(s.Length, s, static (span, src) =>
        {
            for (int i = 0; i < span.Length; i++) span[i] = Map[src[i]];
        });

    public static bool IsTokenChar(char c) => char.IsLetterOrDigit(c);

    /// <summary>
    /// PDF'ten çıkan ham metni saklanacak hâle getirir: bitişik harfleri (ﬁ gibi) açar,
    /// art arda boşlukları teke indirir, satır sonlarını korur.
    /// </summary>
    public static string Clean(string raw)
    {
        string s;
        try
        {
            s = raw.Normalize(NormalizationForm.FormKC);
        }
        catch (ArgumentException)
        {
            s = raw;   // geçersiz Unicode dizisi içeren metin: olduğu gibi kullan
        }

        var sb = new StringBuilder(s.Length);
        int gap = 0;   // 0: yok, 1: boşluk, 2: satır sonu
        foreach (char c in s)
        {
            if (c == '\u00AD') continue;   // görünmeyen heceleme çizgisi
            if (char.IsWhiteSpace(c) || char.IsControl(c))
            {
                if (c is '\n' or '\r') gap = 2;
                else if (gap == 0) gap = 1;
                continue;
            }
            if (gap != 0 && sb.Length > 0) sb.Append(gap == 2 ? '\n' : ' ');
            gap = 0;
            sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>Sadeleşmiş metinde kelime olmayan her şeyi boşluğa çevirir (dizine bu hâli girer).</summary>
    public static string ForIndex(string folded) =>
        string.Create(folded.Length, folded, static (span, src) =>
        {
            for (int i = 0; i < span.Length; i++) span[i] = IsTokenChar(src[i]) ? src[i] : ' ';
        });
}

/// <summary>Sadeleşmiş metindeki bir kelimenin yeri.</summary>
public readonly record struct Tok(int Start, int Length);

public static class Tokenizer
{
    public static List<Tok> Tokenize(string folded)
    {
        var list = new List<Tok>();
        int i = 0;
        while (i < folded.Length)
        {
            while (i < folded.Length && !TextFold.IsTokenChar(folded[i])) i++;
            int start = i;
            while (i < folded.Length && TextFold.IsTokenChar(folded[i])) i++;
            if (i > start) list.Add(new Tok(start, i - start));
        }
        return list;
    }
}

/// <summary>
/// Kullanıcının arama kutusuna yazdığı şey. Düz kelimeler "ile başlayan" olarak aranır
/// (fatura → faturası, faturalar); tırnak içindeki ifade aynen aranır. Hepsi birden geçmelidir.
/// </summary>
public sealed class SearchQuery
{
    public readonly List<string> Words = new();
    public readonly List<string[]> Phrases = new();

    public bool IsEmpty => Words.Count == 0 && Phrases.Count == 0;

    public static SearchQuery Parse(string input)
    {
        var q = new SearchQuery();
        var parts = input.Split('"');
        for (int i = 0; i < parts.Length; i++)
        {
            string folded = TextFold.Fold(parts[i]);
            var words = Tokenizer.Tokenize(folded).Select(t => folded.Substring(t.Start, t.Length)).ToArray();
            if (words.Length == 0) continue;
            bool quoted = i % 2 == 1;
            if (quoted) q.Phrases.Add(words);
            else q.Words.AddRange(words);
        }
        return q;
    }

    /// <summary>SQLite FTS5 sorgusu.</summary>
    public string ToFts()
    {
        var parts = new List<string>();
        foreach (var p in Phrases) parts.Add("\"" + string.Join(' ', p) + "\"");
        foreach (var w in Words) parts.Add(w.Length >= 2 ? "\"" + w + "\"*" : "\"" + w + "\"");
        return string.Join(" AND ", parts);
    }

    /// <summary>Sorgunun tamamı bu (sadeleşmiş) metinde geçiyor mu? Dosya adı ve başlık eşleşmesi için.</summary>
    public bool MatchesAll(string folded)
    {
        var toks = Tokenizer.Tokenize(folded);
        foreach (var w in Words)
            if (!toks.Any(t => StartsWith(folded, t, w))) return false;
        foreach (var p in Phrases)
            if (!Enumerable.Range(0, toks.Count).Any(i => PhraseAt(folded, toks, i, p))) return false;
        return true;
    }

    /// <summary>Metindeki eşleşmelerin yerleri (başlangıç, uzunluk), baştan sona sıralı.</summary>
    public List<(int Start, int Length)> FindMatches(string folded, int max = 200)
    {
        var found = new List<(int, int)>();
        var toks = Tokenizer.Tokenize(folded);
        for (int i = 0; i < toks.Count && found.Count < max; i++)
        {
            bool hit = false;
            foreach (var p in Phrases)
            {
                if (!PhraseAt(folded, toks, i, p)) continue;
                var last = toks[i + p.Length - 1];
                found.Add((toks[i].Start, last.Start + last.Length - toks[i].Start));
                hit = true;
                break;
            }
            if (hit) continue;
            foreach (var w in Words)
            {
                if (!StartsWith(folded, toks[i], w)) continue;
                found.Add((toks[i].Start, toks[i].Length));
                break;
            }
        }
        return found;
    }

    private static bool StartsWith(string text, Tok t, string word)
    {
        if (word.Length < 2) return t.Length == word.Length && text[t.Start] == word[0];
        return t.Length >= word.Length && string.CompareOrdinal(text, t.Start, word, 0, word.Length) == 0;
    }

    private static bool PhraseAt(string text, List<Tok> toks, int at, string[] phrase)
    {
        if (at + phrase.Length > toks.Count) return false;
        for (int k = 0; k < phrase.Length; k++)
        {
            var t = toks[at + k];
            if (t.Length != phrase[k].Length || string.CompareOrdinal(text, t.Start, phrase[k], 0, t.Length) != 0) return false;
        }
        return true;
    }
}

/// <summary>Eşleşmenin çevresinden kısa bir alıntı ve içindeki vurgulanacak yerler.</summary>
public sealed class Snippet
{
    public string Text = "";
    public List<(int Start, int Length)> Highlights = new();

    /// <param name="text">Asıl metin (sadeleşmemiş).</param>
    /// <param name="matches">Metindeki eşleşmeler.</param>
    /// <param name="first">Alıntının çevresine kurulacağı eşleşmenin sırası.</param>
    public static Snippet Around(string text, List<(int Start, int Length)> matches, int first, int before = 60, int after = 140)
    {
        var s = new Snippet();
        if (matches.Count == 0 || first >= matches.Count)
        {
            s.Text = Flatten(text.Length > before + after ? text[..(before + after)] + "…" : text);
            return s;
        }

        var (ms, ml) = matches[first];
        int from = Math.Max(0, ms - before);
        int to = Math.Min(text.Length, ms + ml + after);
        // Kelime ortasından kesme: en yakın boşluğa kadar daralt.
        if (from > 0)
        {
            int sp = text.IndexOf(' ', from, ms - from);
            if (sp >= 0) from = sp + 1;
        }
        if (to < text.Length)
        {
            int sp = text.LastIndexOf(' ', to - 1, to - (ms + ml));
            if (sp > ms + ml) to = sp;
        }

        string prefix = from > 0 ? "…" : "";
        s.Text = prefix + Flatten(text[from..to]) + (to < text.Length ? "…" : "");
        foreach (var (start, len) in matches)
        {
            if (start < from || start + len > to) continue;
            s.Highlights.Add((start - from + prefix.Length, len));
        }
        return s;
    }

    private static string Flatten(string s) => s.Replace('\n', ' ');
}

/// <summary>Benzerlik hesabı için bir belgenin ayırt edici kelimelerini sayar.</summary>
public static class Terms
{
    public const int MaxTermsPerDoc = 256;
    private const int MaxDistinct = 60000;

    // Hemen her belgede geçen, konu hakkında bir şey söylemeyen kelimeler (sadeleşmiş hâlleriyle).
    private static readonly HashSet<string> Stop = new(StringComparer.Ordinal)
    {
        "bir", "icin", "ile", "olarak", "daha", "cok", "gibi", "kadar", "olan", "ise", "veya", "ancak", "her",
        "sonra", "once", "uzere", "tarafindan", "diger", "ayni", "bazi", "tum", "hem", "ama", "fakat", "cunku",
        "eger", "nasil", "neden", "hangi", "oldugu", "olup", "olur", "olmak", "etmek", "eden", "edilen",
        "yapilan", "var", "yok", "degil", "gore", "karsi", "arasinda", "uzerinde", "icinde", "sekilde", "biri",
        "birlikte", "bunun", "buna", "bunlar", "bunu", "sey", "siz", "biz", "ben", "sen", "onlar", "onun", "ona",
        "ayrica", "yani", "iken", "hic", "bile", "sadece", "artik", "simdi", "zaman", "ilk", "son", "iki", "uc",
        "yer", "yil", "gun", "ait", "ilgili", "dair", "bulunan", "olmasi", "olarak", "edilir", "eder", "sayfa",
        "the", "and", "for", "that", "with", "this", "from", "are", "was", "were", "have", "has", "had", "not",
        "but", "you", "your", "all", "can", "will", "which", "their", "they", "been", "more", "one", "about",
        "into", "than", "other", "its", "also", "may", "such", "these", "there", "when", "who", "what", "any",
        "our", "out", "use", "used", "using", "each", "between", "page", "www", "http", "https", "com", "two",
        "would", "should", "could", "his", "her", "him", "she", "how", "where", "then", "them", "some", "only",
    };

    public static void Count(string folded, Dictionary<string, int> counts, int weight = 1)
    {
        var lookup = counts.GetAlternateLookup<ReadOnlySpan<char>>();
        var stop = Stop.GetAlternateLookup<ReadOnlySpan<char>>();
        int i = 0;
        while (i < folded.Length)
        {
            while (i < folded.Length && !TextFold.IsTokenChar(folded[i])) i++;
            int start = i;
            bool letter = false;
            while (i < folded.Length && TextFold.IsTokenChar(folded[i]))
            {
                letter |= char.IsLetter(folded[i]);
                i++;
            }
            int len = i - start;
            if (len < 3 || len > 30 || !letter) continue;   // çok kısa, çok uzun ya da salt sayı
            var term = folded.AsSpan(start, len);
            if (stop.Contains(term)) continue;
            if (lookup.TryGetValue(term, out int n)) lookup[term] = n + weight;
            else if (counts.Count < MaxDistinct) lookup[term] = weight;
        }
    }

    /// <summary>En sık geçen kelimeleri "kelime\tsayı" satırları olarak paketler.</summary>
    public static byte[] Pack(Dictionary<string, int> counts)
    {
        var sb = new StringBuilder();
        foreach (var kv in counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Take(MaxTermsPerDoc))
            sb.Append(kv.Key).Append('\t').Append(kv.Value).Append('\n');
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    public static Dictionary<string, int> Unpack(byte[]? blob)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        if (blob == null || blob.Length == 0) return counts;
        foreach (var line in Encoding.UTF8.GetString(blob).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            int tab = line.IndexOf('\t');
            if (tab > 0 && int.TryParse(line.AsSpan(tab + 1), out int n)) counts[line[..tab]] = n;
        }
        return counts;
    }
}
