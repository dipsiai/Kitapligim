namespace PdfCekirdek;

/// <summary>Benzerlik hesabına giren bir belge.</summary>
public sealed class SimInput
{
    public long Id;
    public Dictionary<string, int>? Terms;
    public byte[]? FileHash;
    public byte[]? TextHash;
}

public enum ClusterKind
{
    /// <summary>Hepsi bayt bayt aynı dosya.</summary>
    SameFile,
    /// <summary>Dosyalar farklı ama içlerindeki metin aynı.</summary>
    SameText,
    Similar,
}

/// <summary>Birbirine benzeyen belgeler. İlk üye kümenin "merkezi"dir; diğerlerinin benzerliği ona göredir.</summary>
public sealed class SimCluster
{
    public ClusterKind Kind;
    public List<(long Id, float Sim)> Members = new();
    public float MinSim = 1f;
}

/// <summary>
/// Belgeleri içlerindeki kelimelere göre karşılaştırır (TF-IDF ağırlıklı kosinüs benzerliği):
/// az belgede geçen kelimeler çok, her belgede geçenler az sayılır. 1,0 = aynı kelimeler, 0 = ortak kelime yok.
/// </summary>
public sealed class SimilarityModel
{
    /// <summary>Bunun altındaki benzerlikler hiç saklanmaz.</summary>
    public const float Floor = 0.25f;
    private const int MaxNeighbors = 100;

    private readonly long[] _ids;
    private readonly Dictionary<long, int> _index = new();
    private readonly (int Term, float Weight)[][] _vectors;
    private readonly List<(int Doc, float Sim)>[] _neighbors;
    private readonly string[] _termNames;
    private readonly byte[]?[] _fileHash;
    private readonly byte[]?[] _textHash;

    public int Count => _ids.Length;

    private SimilarityModel(int n, string[] termNames)
    {
        _ids = new long[n];
        _vectors = new (int, float)[n][];
        _neighbors = new List<(int, float)>[n];
        _fileHash = new byte[]?[n];
        _textHash = new byte[]?[n];
        _termNames = termNames;
    }

    public static SimilarityModel Build(IReadOnlyList<SimInput> docs, CancellationToken ct = default)
    {
        int n = docs.Count;

        // Kelimelere numara ver, her kelimenin kaç belgede geçtiğini say.
        var termIds = new Dictionary<string, int>(StringComparer.Ordinal);
        var df = new List<int>();
        int withTerms = 0;
        foreach (var d in docs)
        {
            if (d.Terms == null || d.Terms.Count == 0) continue;
            withTerms++;
            foreach (var term in d.Terms.Keys)
            {
                if (!termIds.TryGetValue(term, out int id))
                {
                    id = df.Count;
                    termIds[term] = id;
                    df.Add(0);
                }
                df[id]++;
            }
        }
        var names = new string[df.Count];
        foreach (var kv in termIds) names[kv.Value] = kv.Key;
        var model = new SimilarityModel(n, names);

        // Her belge için birim uzunlukta ağırlık vektörü.
        for (int i = 0; i < n; i++)
        {
            var d = docs[i];
            model._ids[i] = d.Id;
            model._index[d.Id] = i;
            model._fileHash[i] = d.FileHash;
            model._textHash[i] = d.TextHash;
            model._neighbors[i] = new List<(int, float)>();
            if (d.Terms == null || d.Terms.Count == 0)
            {
                model._vectors[i] = Array.Empty<(int, float)>();
                continue;
            }
            var vec = new (int Term, float Weight)[d.Terms.Count];
            int k = 0;
            double norm = 0;
            foreach (var (term, tf) in d.Terms)
            {
                int id = termIds[term];
                double w = (1 + Math.Log(tf)) * Math.Log(1 + (double)withTerms / df[id]);
                vec[k++] = (id, (float)w);
                norm += w * w;
            }
            float inv = norm > 0 ? (float)(1 / Math.Sqrt(norm)) : 0f;
            for (int j = 0; j < vec.Length; j++) vec[j].Weight *= inv;
            Array.Sort(vec, (a, b) => a.Term.CompareTo(b.Term));
            model._vectors[i] = vec;
        }

        // Kelime → o kelimeyi içeren belgeler. Çok yaygın kelimeler (ağırlıkları zaten küçük) hesabı
        // boş yere yavaşlattığı için büyük koleksiyonlarda dışarıda bırakılır.
        int maxDf = Math.Max(200, withTerms / 4);
        var postings = new List<(int Doc, float Weight)>?[df.Count];
        for (int i = 0; i < n; i++)
        {
            foreach (var (term, weight) in model._vectors[i])
            {
                if (df[term] > maxDf || df[term] < 2) continue;
                (postings[term] ??= new List<(int, float)>()).Add((i, weight));
            }
        }

        // Her belge için, kendisinden sonraki belgelerle ortak kelimelerin ağırlık çarpımlarını topla.
        var pairs = new List<(int A, int B, float Sim)>[n];
        Parallel.For(0, n, new ParallelOptions { CancellationToken = ct },
            () => (Acc: new float[n], Touched: new List<int>()),
            (i, _, local) =>
            {
                var (acc, touched) = local;
                foreach (var (term, weight) in model._vectors[i])
                {
                    var list = postings[term];
                    if (list == null) continue;
                    for (int p = list.Count - 1; p >= 0; p--)
                    {
                        var (doc, w) = list[p];
                        if (doc <= i) break;   // liste belge sırasına göre dizili
                        if (acc[doc] == 0f) touched.Add(doc);
                        acc[doc] += weight * w;
                    }
                }
                List<(int, int, float)>? found = null;
                foreach (int j in touched)
                {
                    if (acc[j] >= Floor) (found ??= new List<(int, int, float)>()).Add((i, j, Math.Min(1f, acc[j])));
                    acc[j] = 0f;
                }
                touched.Clear();
                if (found != null) pairs[i] = found;
                return local;
            },
            _ => { });

        foreach (var list in pairs)
        {
            if (list == null) continue;
            foreach (var (a, b, sim) in list)
            {
                model._neighbors[a].Add((b, sim));
                model._neighbors[b].Add((a, sim));
            }
        }

        // Aynı dosya / aynı metin olanlar, kelime vektörü olmasa bile (taranmış PDF) tam benzer sayılır.
        model.LinkEqual(model._fileHash);
        model.LinkEqual(model._textHash);

        foreach (var list in model._neighbors)
        {
            list.Sort((a, b) => b.Sim.CompareTo(a.Sim));
            if (list.Count > MaxNeighbors) list.RemoveRange(MaxNeighbors, list.Count - MaxNeighbors);
        }
        return model;
    }

    private void LinkEqual(byte[]?[] hashes)
    {
        var byHash = new Dictionary<string, List<int>>();
        for (int i = 0; i < hashes.Length; i++)
        {
            if (hashes[i] == null) continue;
            string key = Convert.ToHexString(hashes[i]!);
            if (!byHash.TryGetValue(key, out var list)) byHash[key] = list = new List<int>();
            list.Add(i);
        }
        foreach (var list in byHash.Values)
        {
            if (list.Count < 2) continue;
            foreach (int a in list)
            {
                foreach (int b in list)
                {
                    if (a == b) continue;
                    int at = _neighbors[a].FindIndex(x => x.Doc == b);
                    if (at >= 0) _neighbors[a][at] = (b, 1f);
                    else _neighbors[a].Add((b, 1f));
                }
            }
        }
    }

    /// <summary>Bir belgeye en çok benzeyenler, benzerlik sırasıyla.</summary>
    public List<(long Id, float Sim)> Neighbors(long id, float threshold = Floor)
    {
        var result = new List<(long, float)>();
        if (!_index.TryGetValue(id, out int i)) return result;
        foreach (var (doc, sim) in _neighbors[i])
            if (sim >= threshold) result.Add((_ids[doc], sim));
        return result;
    }

    /// <summary>
    /// Belgeleri kümelere ayırır: en çok benzeri olan belge merkez olur, eşiği geçen benzerleri yanına alınır.
    /// Zincirleme (A~B, B~C diye A ile C'yi birleştirme) yapılmaz; her üye merkeze benzer.
    /// </summary>
    public List<SimCluster> Clusters(float threshold)
    {
        int n = _ids.Length;
        var order = Enumerable.Range(0, n)
            .Select(i => (Doc: i, Count: _neighbors[i].Count(x => x.Sim >= threshold), Sum: _neighbors[i].Where(x => x.Sim >= threshold).Sum(x => x.Sim)))
            .Where(x => x.Count > 0)
            .OrderByDescending(x => x.Count).ThenByDescending(x => x.Sum).ThenBy(x => x.Doc)
            .ToList();

        var taken = new bool[n];
        var clusters = new List<SimCluster>();
        foreach (var (doc, _, _) in order)
        {
            if (taken[doc]) continue;
            var members = _neighbors[doc].Where(x => x.Sim >= threshold && !taken[x.Doc]).ToList();
            if (members.Count == 0) continue;
            taken[doc] = true;
            var cluster = new SimCluster();
            cluster.Members.Add((_ids[doc], 1f));
            foreach (var (m, sim) in members)
            {
                taken[m] = true;
                cluster.Members.Add((_ids[m], sim));
                cluster.MinSim = Math.Min(cluster.MinSim, sim);
            }
            var all = members.Select(m => m.Doc).Append(doc).ToList();
            cluster.Kind = AllEqual(all, _fileHash) ? ClusterKind.SameFile
                : AllEqual(all, _textHash) ? ClusterKind.SameText
                : ClusterKind.Similar;
            clusters.Add(cluster);
        }
        return clusters.OrderBy(c => c.Kind).ThenByDescending(c => c.MinSim).ThenByDescending(c => c.Members.Count).ToList();
    }

    /// <summary>İki belge arasındaki ilişki: aynı dosya mı, aynı metin mi, yalnızca benzer mi?</summary>
    public ClusterKind Relation(long a, long b)
    {
        if (!_index.TryGetValue(a, out int i) || !_index.TryGetValue(b, out int j)) return ClusterKind.Similar;
        if (Same(_fileHash[i], _fileHash[j])) return ClusterKind.SameFile;
        if (Same(_textHash[i], _textHash[j])) return ClusterKind.SameText;
        return ClusterKind.Similar;
    }

    /// <summary>İki belgeyi birbirine en çok benzeten ortak kelimeler.</summary>
    public List<string> SharedTerms(long a, long b, int top = 8)
    {
        var result = new List<string>();
        if (!_index.TryGetValue(a, out int i) || !_index.TryGetValue(b, out int j)) return result;
        var va = _vectors[i];
        var vb = _vectors[j];
        var shared = new List<(int Term, float Score)>();
        int x = 0, y = 0;
        while (x < va.Length && y < vb.Length)
        {
            if (va[x].Term == vb[y].Term)
            {
                shared.Add((va[x].Term, va[x].Weight * vb[y].Weight));
                x++;
                y++;
            }
            else if (va[x].Term < vb[y].Term) x++;
            else y++;
        }
        foreach (var (term, _) in shared.OrderByDescending(s => s.Score).Take(top)) result.Add(_termNames[term]);
        return result;
    }

    private static bool AllEqual(List<int> docs, byte[]?[] hashes)
    {
        var first = hashes[docs[0]];
        if (first == null) return false;
        return docs.All(d => Same(first, hashes[d]));
    }

    private static bool Same(byte[]? a, byte[]? b) => a != null && b != null && a.AsSpan().SequenceEqual(b);
}
